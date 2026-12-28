// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Storage.Streams;
using Wpf.Ui.Appearance;

namespace FluentFlyout.Classes.Utils;

internal static class BitmapHelper
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    // LRU cache implementation for caching thumbnails and their dominant colors
    private sealed class LruCache<TKey, TValue> where TKey : notnull
    {
        private readonly int _capacity;
        private readonly Dictionary<TKey, LinkedListNode<CacheEntry>> _map;
        private readonly LinkedList<CacheEntry> _lruList = [];
        private readonly object _sync = new();

        private sealed class CacheEntry(TKey key, TValue value)
        {
            public TKey Key { get; } = key;
            public TValue Value { get; set; } = value;
        }

        public LruCache(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

            _capacity = capacity;
            _map = new Dictionary<TKey, LinkedListNode<CacheEntry>>(capacity);
        }

        public bool TryGetValue(TKey key, out TValue? value)
        {
            lock (_sync)
            {
                if (_map.TryGetValue(key, out var node))
                {
                    _lruList.Remove(node);
                    _lruList.AddFirst(node);
                    value = node.Value.Value;
                    return true;
                }
            }

            value = default;
            return false;
        }

        public void Set(TKey key, TValue value)
        {
            lock (_sync)
            {
                if (_map.TryGetValue(key, out var existing))
                {
                    existing.Value.Value = value;
                    _lruList.Remove(existing);
                    _lruList.AddFirst(existing);
                    return;
                }

                var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, value));
                _lruList.AddFirst(node);
                _map[key] = node;

                if (_map.Count <= _capacity)
                    return;

                var leastRecent = _lruList.Last;
                if (leastRecent == null)
                    return;

                _lruList.RemoveLast();
                _map.Remove(leastRecent.Value.Key);
            }
        }
    }

    private const int _maxThumbnailSize = 256; // previously 512, reduced for application memory
    private const int _cacheEntryLimit = 5;

    // cached thumbnails to prevent reprocessing
    private static readonly LruCache<int, BitmapImage> _thumbnailCache = new(_cacheEntryLimit);

    // cached bitmapImage hashes and their dominant colors
    private static readonly LruCache<int, List<SolidColorBrush>> _dominantColorsCache = new(_cacheEntryLimit);

    // cached pre-blurred background bitmaps keyed by (sourceImage hash, targetSize, blurRadius)
    private static readonly LruCache<(int ImageKey, int Size, int Radius), BitmapSource> _blurredBackgroundCache = new(12);

    private static int _currentHashCode = 0;
    private static readonly AsyncLocal<int> _currentHashCodeContext = new();

    // current or latest dominant colors
    private static List<SolidColorBrush>? _currentDominantColors;

    public static List<SolidColorBrush> SavedDominantColors
    {
        get => _currentDominantColors ??= [];
    }

    public static int GetStableThumbnailHash(IRandomAccessStreamReference thumbnail)
    {
        if (thumbnail == null)
            return 0;

        try
        {
            using Stream stream = thumbnail.OpenReadAsync().GetAwaiter().GetResult().AsStreamForRead();
            using SHA256 sha256 = SHA256.Create();
            byte[] hashBytes = sha256.ComputeHash(stream);
            return BitConverter.ToInt32(hashBytes, 0);
        }
        catch (Exception ex)
        {
            Logger.Info(ex, "Failed to compute thumbnail hash; falling back to object hash");
            return thumbnail.GetHashCode();
        }
    }

    internal static void SetCurrentThumbnailHash(int hashCode)
    {
        if (hashCode == 0)
            return;

        _currentHashCode = hashCode;
        _currentHashCodeContext.Value = hashCode;
    }

    internal static (BitmapImage? Image, int Hash) GetThumbnailWithHash(
        IRandomAccessStreamReference? thumbnail,
        int maxThumbnailSize = _maxThumbnailSize)
    {
        if (thumbnail == null)
            return (null, 0);

        byte[] bytes;
        try
        {
            using var imageStream = thumbnail.OpenReadAsync().GetAwaiter().GetResult().AsStreamForRead();
            using var copy = new MemoryStream();
            imageStream.CopyTo(copy);
            bytes = copy.ToArray();
        }
        catch (Exception ex)
        {
            Logger.Info(ex, "Failed to read thumbnail stream");
            return (null, 0);
        }

        if (bytes.Length == 0)
            return (null, 0);

        byte[] hashBytes = SHA256.HashData(bytes);
        int hashCode = BitConverter.ToInt32(hashBytes, 0);
        if (hashCode == 0)
            hashCode = 1;

        if (_thumbnailCache.TryGetValue(hashCode, out var cachedImage) && cachedImage != null)
        {
            SetCurrentThumbnailHash(hashCode);
            return (cachedImage, hashCode);
        }

        BitmapImage image = new();

        try
        {
            using (var imageStream = new MemoryStream(bytes))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = maxThumbnailSize;
                image.StreamSource = imageStream;
                image.EndInit();
            }
            image.Freeze();

            // keep the original file so covers can be shrunk from it to the exact size they're drawn at
            _coverSources.AddOrUpdate(image, new CoverSource(bytes));
        }
        catch (Exception ex)
        {
            Logger.Info(ex, "Failed to load thumbnail image");
            return (null, 0);
        }

        _thumbnailCache.Set(hashCode, image);
        SetCurrentThumbnailHash(hashCode);
        return (image, hashCode);
    }

    internal static BitmapImage? GetThumbnail(IRandomAccessStreamReference? thumbnail, int maxThumbnailSize = _maxThumbnailSize)
    {
        return GetThumbnailWithHash(thumbnail, maxThumbnailSize).Image;
    }

    // the original thumbnail file behind each BitmapImage from GetThumbnail, and the sizes made from it
    private sealed class CoverSource(byte[] bytes)
    {
        public byte[] Bytes { get; } = bytes;
        public Dictionary<(int Width, int Height), BitmapSource> Sizes { get; } = [];
    }

    private static readonly ConditionalWeakTable<BitmapImage, CoverSource> _coverSources = new();

    /// <summary>
    /// Shrinks a thumbnail from <see cref="GetThumbnail"/> once, from its original file, to exactly
    /// <paramref name="pixelWidth"/> x <paramref name="pixelHeight"/> pixels with WIC's Fant filter,
    /// cropped to fill like Stretch.UniformToFill. Drawn at that size, WPF doesn't scale it again.
    /// Windows' own media controls (Quick Settings) shrink covers the same way.
    /// </summary>
    /// <returns>The sized cover, or null if it can't be made (the caller then shows the thumbnail as is)</returns>
    internal static BitmapSource? GetCoverForSize(BitmapImage? thumbnail, int pixelWidth, int pixelHeight)
    {
        if (thumbnail == null || pixelWidth <= 0 || pixelHeight <= 0)
            return null;

        if (!_coverSources.TryGetValue(thumbnail, out var source))
            return null;

        lock (source)
        {
            if (source.Sizes.TryGetValue((pixelWidth, pixelHeight), out var cached))
                return cached;
        }

        try
        {
            using var stream = new MemoryStream(source.Bytes).AsRandomAccessStream();
            var decoder = global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream).GetAwaiter().GetResult();
            uint width = decoder.OrientedPixelWidth;
            uint height = decoder.OrientedPixelHeight;

            // scale so the image covers the target, then crop the middle (Stretch.UniformToFill)
            double scale = Math.Max((double)pixelWidth / width, (double)pixelHeight / height);
            uint scaledWidth = (uint)Math.Max(pixelWidth, Math.Round(width * scale));
            uint scaledHeight = (uint)Math.Max(pixelHeight, Math.Round(height * scale));

            // BitmapTransform scales the image as stored, before any EXIF quarter turn, and crops it after
            bool quarterTurned = decoder.OrientedPixelWidth != decoder.PixelWidth;

            var transform = new global::Windows.Graphics.Imaging.BitmapTransform
            {
                ScaledWidth = quarterTurned ? scaledHeight : scaledWidth,
                ScaledHeight = quarterTurned ? scaledWidth : scaledHeight,
                InterpolationMode = global::Windows.Graphics.Imaging.BitmapInterpolationMode.Fant,
                Bounds = new global::Windows.Graphics.Imaging.BitmapBounds
                {
                    X = (scaledWidth - (uint)pixelWidth) / 2,
                    Y = (scaledHeight - (uint)pixelHeight) / 2,
                    Width = (uint)pixelWidth,
                    Height = (uint)pixelHeight
                }
            };

            var pixelData = decoder.GetPixelDataAsync(
                global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                transform,
                global::Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation,
                global::Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage).GetAwaiter().GetResult();

            var cover = BitmapSource.Create(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32, null,
                pixelData.DetachPixelData(), pixelWidth * 4);
            cover.Freeze();

            lock (source)
            {
                source.Sizes[(pixelWidth, pixelHeight)] = cover;
            }

            Logger.Debug($"Cover shrunk with Fant from {width}x{height} to {pixelWidth}x{pixelHeight}");
            return cover;
        }
        catch (Exception ex)
        {
            Logger.Info(ex, $"Failed to shrink cover to {pixelWidth}x{pixelHeight}");
            return null;
        }
    }

    internal static CroppedBitmap? CropToSquare(BitmapImage? sourceImage)
    {
        if (sourceImage == null)
            return null;

        int size = (int)Math.Min(sourceImage.PixelWidth, sourceImage.PixelHeight);
        int x = (sourceImage.PixelWidth - size) / 2;
        int y = (sourceImage.PixelHeight - size) / 2;

        var rect = new Int32Rect(x, y, size, size);

        // create a CroppedBitmap (this is a lightweight object)
        var croppedBitmap = new CroppedBitmap(sourceImage, rect);

        croppedBitmap.Freeze();
        return croppedBitmap;
    }

    /// <summary>
    /// Produces and caches a pre-blurred frozen square BitmapSource once per cover change so
    /// flyouts and the taskbar widget never pay WPF's live software BlurEffect cost on every frame.
    /// </summary>
    internal static BitmapSource? GetBlurredBackground(BitmapImage? sourceImage, int targetSize = 64, int blurRadius = 6)
    {
        if (sourceImage == null || sourceImage.PixelWidth <= 0 || sourceImage.PixelHeight <= 0)
            return null;

        targetSize = Math.Clamp(targetSize, 16, 128);
        blurRadius = Math.Clamp(blurRadius, 1, targetSize / 2);

        int imageKey = RuntimeHelpers.GetHashCode(sourceImage);
        var cacheKey = (imageKey, targetSize, blurRadius);
        if (_blurredBackgroundCache.TryGetValue(cacheKey, out var cached) && cached != null)
            return cached;

        try
        {
            BitmapSource? cropped = CropToSquare(sourceImage);
            if (cropped == null)
                return null;

            double scale = (double)targetSize / cropped.PixelWidth;
            BitmapSource scaled = scale < 0.99
                ? new TransformedBitmap(cropped, new ScaleTransform(scale, scale))
                : cropped;

            var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth;
            int h = bgra.PixelHeight;
            int stride = w * 4;
            byte[] src = new byte[stride * h];
            bgra.CopyPixels(src, stride, 0);

            byte[] temp = new byte[src.Length];
            // 3 passes of separable box blur closely approximate a smooth Gaussian blur in <0.5 ms.
            for (int pass = 0; pass < 3; pass++)
            {
                BoxBlurHorizontal(src, temp, w, h, blurRadius);
                BoxBlurVertical(temp, src, w, h, blurRadius);
            }

            var blurred = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, src, stride);
            blurred.Freeze();
            _blurredBackgroundCache.Set(cacheKey, blurred);
            return blurred;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to build cached blurred cover background");
            return CropToSquare(sourceImage);
        }
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int radius)
    {
        int window = radius * 2 + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            int bSum = 0, gSum = 0, rSum = 0, aSum = 0;
            for (int i = -radius; i <= radius; i++)
            {
                int cx = Math.Clamp(i, 0, w - 1);
                int idx = (row + cx) * 4;
                bSum += src[idx];
                gSum += src[idx + 1];
                rSum += src[idx + 2];
                aSum += src[idx + 3];
            }

            for (int x = 0; x < w; x++)
            {
                int outIdx = (row + x) * 4;
                dst[outIdx] = (byte)(bSum / window);
                dst[outIdx + 1] = (byte)(gSum / window);
                dst[outIdx + 2] = (byte)(rSum / window);
                dst[outIdx + 3] = (byte)(aSum / window);

                int removeIdx = (row + Math.Clamp(x - radius, 0, w - 1)) * 4;
                int addIdx = (row + Math.Clamp(x + radius + 1, 0, w - 1)) * 4;
                bSum += src[addIdx] - src[removeIdx];
                gSum += src[addIdx + 1] - src[removeIdx + 1];
                rSum += src[addIdx + 2] - src[removeIdx + 2];
                aSum += src[addIdx + 3] - src[removeIdx + 3];
            }
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int radius)
    {
        int window = radius * 2 + 1;
        for (int x = 0; x < w; x++)
        {
            int bSum = 0, gSum = 0, rSum = 0, aSum = 0;
            for (int i = -radius; i <= radius; i++)
            {
                int cy = Math.Clamp(i, 0, h - 1);
                int idx = (cy * w + x) * 4;
                bSum += src[idx];
                gSum += src[idx + 1];
                rSum += src[idx + 2];
                aSum += src[idx + 3];
            }

            for (int y = 0; y < h; y++)
            {
                int outIdx = (y * w + x) * 4;
                dst[outIdx] = (byte)(bSum / window);
                dst[outIdx + 1] = (byte)(gSum / window);
                dst[outIdx + 2] = (byte)(rSum / window);
                dst[outIdx + 3] = (byte)(aSum / window);

                int removeIdx = (Math.Clamp(y - radius, 0, h - 1) * w + x) * 4;
                int addIdx = (Math.Clamp(y + radius + 1, 0, h - 1) * w + x) * 4;
                bSum += src[addIdx] - src[removeIdx];
                gSum += src[addIdx + 1] - src[removeIdx + 1];
                rSum += src[addIdx + 2] - src[removeIdx + 2];
                aSum += src[addIdx + 3] - src[removeIdx + 3];
            }
        }
    }

    /// <summary>
    /// Gets dominant colors from last cached Bitmap from GetThumbnail method.
    /// K-means clustering for multiple colors, histogram peak for single color.
    /// </summary>
    /// <param name="colorCount">Amount of colors needed</param>
    /// <param name="maxIterations">Amount of k-means iterations (more = higher accuracy)</param>
    /// <returns>List of dominant colors from cached Bitmap as SolidColorBrush</returns>
    public static List<SolidColorBrush> GetDominantColors(int colorCount, int maxIterations = 15)
    {
        int hashCode = _currentHashCodeContext.Value != 0 ? _currentHashCodeContext.Value : _currentHashCode;

        if (!SettingsManager.Current.UseAlbumArtAsAccentColor || hashCode == 0)
        {
            // control color (buttons, etc.) — AccentFillColorDefaultBrush pairs with TextOnAccentFillColorPrimaryBrush in both Light and Dark themes
            var accent = Application.Current?.TryFindResource("AccentFillColorDefaultBrush") as SolidColorBrush
                ?? new SolidColorBrush(Color.FromRgb(0x60, 0xCD, 0xFF));
            if (!accent.IsFrozen)
                accent = accent.Clone();
            accent.Freeze();

            // accent color (for non-control elements)
            var accent2 = Application.Current?.TryFindResource("AccentFillColorDefaultBrush") as SolidColorBrush
                ?? accent;
            if (!accent2.IsFrozen)
                accent2 = accent2.Clone();
            accent2.Freeze();

            _currentDominantColors = [accent, accent2];
            return _currentDominantColors;
        }

        // start timing
#if DEBUG
        Stopwatch stopwatch = Stopwatch.StartNew();
#endif

        try
        {
            // check if we've already calculated colors for this thumbnail by checking
            // the current hash with cache (dumb method because we're assuming it's always the latest)
            if (_dominantColorsCache.TryGetValue(hashCode, out var cachedColors) && cachedColors != null)
            {
                _currentDominantColors = cachedColors;
                return _currentDominantColors;
            }

            // convert BitmapImage to BGRA byte array
            if (!_thumbnailCache.TryGetValue(hashCode, out var sourceBitmap) || sourceBitmap == null)
            {
                Logger.Warn($"Thumbnail cache miss while extracting dominant colors");
                return _currentDominantColors ?? [];
            }

            var formattedBitmap = new FormatConvertedBitmap();
            formattedBitmap.BeginInit();
            formattedBitmap.Source = sourceBitmap;
            formattedBitmap.DestinationFormat = PixelFormats.Bgra32;
            formattedBitmap.EndInit();

            int width = formattedBitmap.PixelWidth;
            int height = formattedBitmap.PixelHeight;
            int stride = width * 4;

            byte[] pixels = new byte[height * stride];
            formattedBitmap.CopyPixels(pixels, stride, 0);

            // downsample pixels
            var rng = new Random();
            var samples = new List<int[]>();

            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte b = pixels[i];
                byte g = pixels[i + 1];
                byte r = pixels[i + 2];
                byte a = pixels[i + 3];

                if (a < 128) continue;
                if (rng.Next(10) != 0) continue; // sample ~10%

                samples.Add([r, g, b]);
            }

            List<Color> result;

            if (colorCount == 1)
            {
                // histogram peak for single dominant color for single color extraction (~2x faster than k-means)
                const int quantBits = 4;
                const int bins = 1 << quantBits;
                var histogram = new int[bins * bins * bins];

                foreach (var pixel in samples)
                {
                    float r = pixel[0] / 255f;
                    float g = pixel[1] / 255f;
                    float b = pixel[2] / 255f;

                    float max = MathF.Max(r, MathF.Max(g, b));
                    float min = MathF.Min(r, MathF.Min(g, b));
                    float chroma = max - min;
                    float lightness = (max + min) / 2f;

                    // skip blacks, whites, and neutrals
                    if (chroma < 0.15f) continue;
                    if (lightness < 0.15f || lightness > 0.85f) continue;

                    // weight by chroma so vivid colors dominate
                    float weight = chroma * chroma;

                    int ri = pixel[0] >> (8 - quantBits);
                    int gi = pixel[1] >> (8 - quantBits);
                    int bi = pixel[2] >> (8 - quantBits);
                    histogram[ri * bins * bins + gi * bins + bi] += (int)(weight * 100);
                }

                int peakIdx = 0;
                for (int i = 1; i < histogram.Length; i++)
                    if (histogram[i] > histogram[peakIdx]) peakIdx = i;

                int pr = peakIdx / (bins * bins);
                int pg = (peakIdx / bins) % bins;
                int pb = peakIdx % bins;

                // map each bin index back to the center of its value range
                byte peakR = (byte)((pr << (8 - quantBits)) + (1 << (8 - quantBits - 1)));
                byte peakG = (byte)((pg << (8 - quantBits)) + (1 << (8 - quantBits - 1)));
                byte peakB = (byte)((pb << (8 - quantBits)) + (1 << (8 - quantBits - 1)));

                result = [Color.FromArgb(255, peakR, peakG, peakB)];
            }
            else
            {
                // get random initial centroids
                var centroids = samples
                    .OrderBy(_ => rng.Next())
                    .Take(colorCount)
                    .Select(p => new double[] { p[0], p[1], p[2] })
                    .ToList();

                // k-means iterations
                for (int iter = 0; iter < maxIterations; iter++)
                {
                    var clusters = Enumerable.Range(0, colorCount)
                        .Select(_ => new List<int[]>())
                        .ToList();

                    // assign pixels to nearest centroid
                    foreach (var pixel in samples)
                    {
                        int best = 0;
                        double bestDist = double.MaxValue;

                        for (int i = 0; i < colorCount; i++)
                        {
                            double dr = pixel[0] - centroids[i][0];
                            double dg = pixel[1] - centroids[i][1];
                            double db = pixel[2] - centroids[i][2];
                            double dist = dr * dr + dg * dg + db * db;

                            if (dist < bestDist) { bestDist = dist; best = i; }
                        }

                        clusters[best].Add(pixel);
                    }

                    // recalculate centroids + check convergence
                    bool converged = true;
                    for (int i = 0; i < colorCount; i++)
                    {
                        if (clusters[i].Count == 0) continue;

                        double newR = clusters[i].Average(p => p[0]);
                        double newG = clusters[i].Average(p => p[1]);
                        double newB = clusters[i].Average(p => p[2]);

                        double dr = newR - centroids[i][0];
                        double dg = newG - centroids[i][1];
                        double db = newB - centroids[i][2];

                        if (dr * dr + dg * dg + db * db > 1.0) converged = false;

                        centroids[i][0] = newR;
                        centroids[i][1] = newG;
                        centroids[i][2] = newB;
                    }

                    if (converged) break;
                }

                result = [.. centroids.Select(c => Color.FromArgb(255, (byte)c[0], (byte)c[1], (byte)c[2]))];
            }

            if (ApplicationThemeManager.GetSystemTheme() == SystemTheme.Dark)
            {
                // lighten colors and add contrast when in dark mode
                result = [.. result
                .Select(c =>
                {
                    double r = ToLinear(c.R);
                    double g = ToLinear(c.G);
                    double b = ToLinear(c.B);

                    double luminance = 0.2126 * r + 0.7152 * g + 0.0722 * b;

                    // lift colors that are too dark for black backgrounds
                    double targetL = Math.Max(luminance, 0.75);
                    double scale = targetL / Math.Max(0.0001, luminance);
                    r *= scale; g *= scale; b *= scale;

                    // desaturate
                    double desaturation = 0.35;
                    double newL = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    r += (newL - r) * desaturation;
                    g += (newL - g) * desaturation;
                    b += (newL - b) * desaturation;

                    return Color.FromArgb(c.A, ToGamma(r), ToGamma(g), ToGamma(b));
                })];
            }
            else
            {
                // just desaturate when in light mode
                result = [.. result
            .Select(c =>
            {
                double r = ToLinear(c.R);
                double g = ToLinear(c.G);
                double b = ToLinear(c.B);

                double desaturation = 0.35;
                double newL = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                r += (newL - r) * desaturation;
                g += (newL - g) * desaturation;
                b += (newL - b) * desaturation;

                return Color.FromArgb(c.A, ToGamma(r), ToGamma(g), ToGamma(b));
            })];
            }

            // convert to brushes
            var brushes = result.Select(c =>
            {
                var brush = new SolidColorBrush(c);
                brush.Freeze(); // makes it immutable & thread-safe
                return brush;
            }).ToList();

            _currentDominantColors = brushes;

            // save brushes to cache with current hash as key
            _dominantColorsCache.Set(hashCode, _currentDominantColors);

#if DEBUG
            stopwatch.Stop();
            Logger.Debug($"Dominant color extraction took {stopwatch.Elapsed.TotalMilliseconds} ms");
#endif
            return _currentDominantColors;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Error extracting dominant colors");
            return [];
        }
    }

    private static double ToLinear(byte v)
        => Math.Pow(v / 255.0, 2.2);

    private static byte ToGamma(double v)
        => (byte)Math.Clamp(Math.Pow(v, 1.0 / 2.2) * 255.0, 0, 255);
}