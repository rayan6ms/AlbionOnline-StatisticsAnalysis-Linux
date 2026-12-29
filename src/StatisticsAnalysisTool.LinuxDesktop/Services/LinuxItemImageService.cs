using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal sealed class LinuxItemImageService(
    HttpClient httpClient,
    string cacheDirectory,
    bool allowDownloads)
{
    private const int MaximumImageBytes = 8 * 1024 * 1024;
    private const int DecodeTargetWidth = 96;
    private const int MaximumCachedBitmaps = 256;

    private readonly Lock _cacheLock = new();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _lruMap =
        new(StringComparer.Ordinal);
    private readonly LinkedList<CacheEntry> _lruList = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<IImage?>>> _inFlight =
        new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _downloadSlots = new(4);
    private readonly SemaphoreSlim _diskDecodeSlots = new(8);
    private int _cachedDiskImageCount = -1;

    private sealed record CacheEntry(string Key, IImage Image);

    public int InMemoryCacheCount
    {
        get
        {
            lock (_cacheLock)
            {
                return _lruMap.Count;
            }
        }
    }

    public void TrimInMemoryCache(int maxRetained)
    {
        var limit = Math.Max(0, maxRetained);
        lock (_cacheLock)
        {
            while (_lruMap.Count > limit && _lruList.Last is { } oldest)
            {
                _lruList.RemoveLast();
                _lruMap.Remove(oldest.Value.Key);
            }
        }
    }

    public Task<IImage?> GetAsync(
        ItemCatalogEntry item,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (TryGetCached(item.UniqueName, out var cached))
        {
            return Task.FromResult<IImage?>(cached);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IImage?>(cancellationToken);
        }

        var lazy = _inFlight.GetOrAdd(
            item.UniqueName,
            _ => new Lazy<Task<IImage?>>(
                () => Task.Run(() => LoadAndCacheAsync(item, CancellationToken.None)),
                LazyThreadSafetyMode.ExecutionAndPublication));
        return cancellationToken.CanBeCanceled
            ? lazy.Value.WaitAsync(cancellationToken)
            : lazy.Value;
    }

    public Task<IImage?> GetSpellAsync(
        string spellUniqueName,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(spellUniqueName))
        {
            return Task.FromResult<IImage?>(null);
        }

        var cacheKey = $"spell:{spellUniqueName}";
        if (TryGetCached(cacheKey, out var cached))
        {
            return Task.FromResult<IImage?>(cached);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IImage?>(cancellationToken);
        }

        var lazy = _inFlight.GetOrAdd(
            cacheKey,
            _ => new Lazy<Task<IImage?>>(
                () => Task.Run(() => LoadAndCacheSpellAsync(cacheKey, spellUniqueName, CancellationToken.None)),
                LazyThreadSafetyMode.ExecutionAndPublication));
        return cancellationToken.CanBeCanceled
            ? lazy.Value.WaitAsync(cancellationToken)
            : lazy.Value;
    }

    public int GetCachedImageCount()
    {
        var current = Volatile.Read(ref _cachedDiskImageCount);
        if (current >= 0)
        {
            return current;
        }

        var scanned = ScanCachedImageCount();
        var previous = Interlocked.CompareExchange(ref _cachedDiskImageCount, scanned, -1);
        return previous < 0 ? scanned : previous;
    }

    private int ScanCachedImageCount()
    {
        try
        {
            return Directory.Exists(cacheDirectory)
                ? Directory.EnumerateFiles(
                        cacheDirectory,
                        "*.png",
                        SearchOption.TopDirectoryOnly)
                    .Count()
                : 0;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    internal bool TryGetCached(string key, out IImage? image)
    {
        lock (_cacheLock)
        {
            if (_lruMap.TryGetValue(key, out var node))
            {
                _lruList.Remove(node);
                _lruList.AddFirst(node);
                image = node.Value.Image;
                return true;
            }
        }

        image = null;
        return false;
    }

    private void PutCached(string key, IImage image)
    {
        lock (_cacheLock)
        {
            if (_lruMap.TryGetValue(key, out var existing))
            {
                _lruList.Remove(existing);
                existing.Value = new CacheEntry(key, image);
                _lruList.AddFirst(existing);
                return;
            }

            var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, image));
            _lruList.AddFirst(node);
            _lruMap[key] = node;

            while (_lruMap.Count > MaximumCachedBitmaps && _lruList.Last is { } oldest)
            {
                _lruList.RemoveLast();
                _lruMap.Remove(oldest.Value.Key);
            }
        }
    }

    private async Task<IImage?> LoadAndCacheAsync(
        ItemCatalogEntry item,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var image = await LoadAsync(item, cancellationToken).ConfigureAwait(false);
            if (image is not null)
            {
                PutCached(item.UniqueName, image);
            }

            return image;
        }
        finally
        {
            _inFlight.TryRemove(item.UniqueName, out _);
        }
    }

    private async Task<IImage?> LoadAndCacheSpellAsync(
        string cacheKey,
        string spellUniqueName,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var image = await LoadSpellAsync(spellUniqueName, cancellationToken).ConfigureAwait(false);
            if (image is not null)
            {
                PutCached(cacheKey, image);
            }

            return image;
        }
        finally
        {
            _inFlight.TryRemove(cacheKey, out _);
        }
    }

    private async Task<IImage?> LoadSpellAsync(
        string spellUniqueName,
        CancellationToken cancellationToken)
    {
        var fileName = GetSafeFileName(spellUniqueName);
        if (fileName is null)
        {
            return null;
        }

        var cachePath = Path.Combine(cacheDirectory, "spells", $"{fileName}.png");
        Bitmap? cached;
        await _diskDecodeSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cached = TryLoad(cachePath);
        }
        finally
        {
            _diskDecodeSlots.Release();
        }

        if (cached is not null || !allowDownloads)
        {
            return cached;
        }

        await _downloadSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cached = TryLoad(cachePath);
            if (cached is not null)
            {
                return cached;
            }

            var renderUri = new Uri(
                $"https://render.albiononline.com/v1/spell/{Uri.EscapeDataString(spellUniqueName)}");
            using var response = await httpClient.GetAsync(
                    renderUri,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > MaximumImageBytes)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken)
                .ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > MaximumImageBytes)
            {
                return null;
            }

            using var imageStream = new MemoryStream(bytes, writable: false);
            var image = DecodeScaledBitmap(imageStream);
            Persist(cachePath, bytes);
            return image;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException
                                       or IOException
                                       or UnauthorizedAccessException
                                       or NotSupportedException
                                       or ArgumentException)
        {
            return null;
        }
        finally
        {
            _downloadSlots.Release();
        }
    }

    private async Task<IImage?> LoadAsync(
        ItemCatalogEntry item,
        CancellationToken cancellationToken)
    {
        var fileName = GetSafeFileName(item.UniqueName);
        if (fileName is null)
        {
            return null;
        }

        var cachePath = Path.Combine(cacheDirectory, $"{fileName}.png");
        Bitmap? cached;
        await _diskDecodeSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cached = TryLoad(cachePath);
        }
        finally
        {
            _diskDecodeSlots.Release();
        }

        if (cached is not null || !allowDownloads)
        {
            return cached;
        }

        await _downloadSlots.WaitAsync(cancellationToken)
            .ConfigureAwait(false);
        try
        {
            cached = TryLoad(cachePath);
            if (cached is not null)
            {
                return cached;
            }

            using var response = await httpClient.GetAsync(
                    item.RenderUri,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength
                is > MaximumImageBytes)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(
                    cancellationToken)
                .ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > MaximumImageBytes)
            {
                return null;
            }

            using var imageStream = new MemoryStream(bytes, writable: false);
            var image = DecodeScaledBitmap(imageStream);
            var createdNew = Persist(cachePath, bytes);
            if (createdNew && Volatile.Read(ref _cachedDiskImageCount) >= 0)
            {
                Interlocked.Increment(ref _cachedDiskImageCount);
            }

            return image;
        }
        catch (OperationCanceledException) when (
            !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException
                                       or IOException
                                       or UnauthorizedAccessException
                                       or NotSupportedException
                                       or ArgumentException)
        {
            return null;
        }
        finally
        {
            _downloadSlots.Release();
        }
    }

    private static Bitmap? TryLoad(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
            return DecodeScaledBitmap(stream);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or NotSupportedException
                                       or ArgumentException)
        {
            return null;
        }
    }

    private static Bitmap DecodeScaledBitmap(Stream stream)
    {
        return Bitmap.DecodeToWidth(stream, DecodeTargetWidth, BitmapInterpolationMode.MediumQuality);
    }

    private static bool Persist(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        var existedBefore = File.Exists(path);
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(tempPath, bytes);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    tempPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tempPath, path, overwrite: true);
            return !existedBefore;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException
                                           or UnauthorizedAccessException)
            {
            }
        }
    }

    private static string? GetSafeFileName(string uniqueName)
    {
        return !string.IsNullOrWhiteSpace(uniqueName)
               && uniqueName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
               && string.Equals(
                   Path.GetFileName(uniqueName),
                   uniqueName,
                   StringComparison.Ordinal)
            ? uniqueName
            : null;
    }
}
