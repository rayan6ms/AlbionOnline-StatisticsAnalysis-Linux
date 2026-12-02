using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

/// <summary>
/// Thread-safe cache for embedded <c>avares://</c> bitmaps decoded at display-appropriate sizes,
/// preventing repeated full-resolution Skia bitmap allocations in virtualized lists and tab reloads.
/// </summary>
internal static class LinuxAssetBitmapCache
{
    private static readonly ConcurrentDictionary<(string Uri, int DecodeWidth), IImage> Cache = new();
    private static readonly ConcurrentDictionary<(string Uri, string Color, int Size), IImage> TintedCache = new();

    public static IImage GetOrLoad(string uri, int decodeWidth = 0)
    {
        return Cache.GetOrAdd((uri, decodeWidth), static key =>
        {
            using var stream = AssetLoader.Open(new Uri(key.Uri));
            return key.DecodeWidth > 0
                ? Bitmap.DecodeToWidth(stream, key.DecodeWidth, BitmapInterpolationMode.MediumQuality)
                : new Bitmap(stream);
        });
    }

    public static IImage? TryGetOrLoad(string? uri, int decodeWidth = 0)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return null;
        }

        try
        {
            return GetOrLoad(uri, decodeWidth);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Decodes an embedded asset downscaled to <paramref name="targetSize"/> and tints it via
    /// Skia blend-mode color filter (avoiding per-pixel P/Invoke loops and full-resolution bitmaps).
    /// </summary>
    public static IImage GetOrLoadTinted(string uri, string hexColor, int targetSize = 44)
    {
        return TintedCache.GetOrAdd((uri, hexColor, targetSize), static key =>
        {
            using var source = AssetLoader.Open(new Uri(key.Uri));
            using var decoded = SKBitmap.Decode(source);
            if (decoded is null)
            {
                return GetOrLoad(key.Uri, key.Size);
            }

            var width = key.Size > 0 ? Math.Min(key.Size, decoded.Width) : decoded.Width;
            var height = key.Size > 0 ? Math.Min(key.Size, decoded.Height) : decoded.Height;
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            using var paint = new SKPaint
            {
                IsAntialias = true,
                ColorFilter = SKColorFilter.CreateBlendMode(SKColor.Parse(key.Color), SKBlendMode.SrcIn)
            };
            var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            using var srcImage = SKImage.FromBitmap(decoded);
            canvas.DrawImage(srcImage, new SKRect(0, 0, width, height), sampling, paint);

            using var snapshot = surface.Snapshot();
            using var png = snapshot.Encode(SKEncodedImageFormat.Png, 90);
            using var stream = new MemoryStream();
            png.SaveTo(stream);
            stream.Position = 0;
            return new Bitmap(stream);
        });
    }
}
