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
    private readonly ConcurrentDictionary<string, Lazy<Task<IImage?>>> _images =
        new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _downloadSlots = new(4);

    public Task<IImage?> GetAsync(
        ItemCatalogEntry item,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        return _images.GetOrAdd(
                item.UniqueName,
                _ => new Lazy<Task<IImage?>>(
                    () => LoadAsync(item, cancellationToken),
                    LazyThreadSafetyMode.ExecutionAndPublication))
            .Value;
    }

    public int GetCachedImageCount()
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
        var cached = TryLoad(cachePath);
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
            var image = new Bitmap(imageStream);
            Persist(cachePath, bytes);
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
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or NotSupportedException
                                       or ArgumentException)
        {
            return null;
        }
    }

    private static void Persist(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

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
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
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
