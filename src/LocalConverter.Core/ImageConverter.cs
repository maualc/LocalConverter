using System.Globalization;
using ImageMagick;
using NetVips;

namespace LocalConverter.Core;

internal static class ImageConverter
{
    private const long MaxPixels = 100_000_000;
    private const int AvifEffort = 3;

    static ImageConverter()
    {
        try
        {
            NetVips.Cache.Max = 0;
            NetVips.Cache.MaxMem = 0;
        }
        catch { }
    }

    internal static string Convert(string source, ImageOutput output, ImageConversionOptions options,
        IProgress<double>? progress, CancellationToken cancellationToken,
        Func<string, string, string> temporarySibling,
        Func<string, string, string, string> moveToAvailableName,
        Action<string> tryDelete)
    {
        options.Validate();
        var extension = ExtensionFor(output);
        var sourceExt = Path.GetExtension(source).ToLowerInvariant();

        // NetVips handles JPG/PNG/WEBP/TIFF/AVIF/HEIC/JXL/GIF/SVG natively with streaming, multi-threading, and zero global lock.
        // Fall back to Magick.NET for BMP/ICO (input or output) or if libvips declines an exotic sub-format.
        var useVips = output is not (ImageOutput.Bmp or ImageOutput.Ico)
            && sourceExt is not (".bmp" or ".ico");

        if (useVips)
        {
            try
            {
                return ConvertWithVips(source, sourceExt, output, extension, options, progress, cancellationToken,
                    temporarySibling, moveToAvailableName, tryDelete);
            }
            catch (NotSupportedException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (VipsException)
            {
                // Fall back to Magick.NET for edge-case or legacy files libvips cannot decode/encode.
            }
        }

        return ConvertWithMagick(source, output, extension, options, progress, cancellationToken,
            temporarySibling, moveToAvailableName, tryDelete);
    }

    private static string ConvertWithVips(string source, string sourceExt, ImageOutput output, string extension,
        ImageConversionOptions options, IProgress<double>? progress, CancellationToken cancellationToken,
        Func<string, string, string> temporarySibling,
        Func<string, string, string, string> moveToAvailableName,
        Action<string> tryDelete)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var temp = temporarySibling(source, extension);
        try
        {
            using var loaded = sourceExt == ".svg"
                ? NetVips.Image.NewFromFile(source, access: Enums.Access.Sequential, kwargs: new VOption { ["dpi"] = 144.0 })
                : NetVips.Image.NewFromFile(source, access: Enums.Access.Sequential);

            if (loaded.Contains("n-pages") && loaded.Get("n-pages") is int pages && pages > 1)
                throw new NotSupportedException(AppText.MultiFrameImage);

            var pixels = checked((long)loaded.Width * loaded.Height);
            if (pixels > MaxPixels) throw new NotSupportedException(AppText.ImageTooLarge);

            var originalDepth = loaded.Format is Enums.BandFormat.Ushort or Enums.BandFormat.Short
                or Enums.BandFormat.Uint or Enums.BandFormat.Int or Enums.BandFormat.Float or Enums.BandFormat.Double
                ? 16u : 8u;
            if (originalDepth > 8 && (output is not (ImageOutput.Png or ImageOutput.Tiff) || !options.PreserveHighBitDepth))
                WarningScope.Add("IMAGE_PRECISION_REDUCED", AppText.ImagePrecisionReduced);

            progress?.Report(0.3);
            cancellationToken.ThrowIfCancellationRequested();

            NetVips.Image current = loaded;
            var owned = new List<NetVips.Image>();
            NetVips.Image Track(NetVips.Image next)
            {
                owned.Add(next);
                return next;
            }

            try
            {
                // Apply EXIF orientation once and clear orientation tag.
                if (current.Contains("orientation") && current.Get("orientation") is int orient && orient > 1)
                    current = Track(current.Autorot());

                var target16Bit = output is ImageOutput.Png or ImageOutput.Tiff
                    && options.PreserveHighBitDepth && originalDepth > 8;
                var keep = options.KeepMetadata ? Enums.ForeignKeep.All : Enums.ForeignKeep.Icc;

                if (output == ImageOutput.Jpg)
                {
                    if (current.HasAlpha())
                    {
                        var (r, g, b) = ParseHexColor(options.JpegBackground);
                        current = Track(current.Flatten(background: [r, g, b]));
                    }
                    if (current.Format != Enums.BandFormat.Uchar)
                        current = Track(DowncastTo8Bit(current));
                    current.Jpegsave(temp, q: options.Quality, keep: keep);
                }
                else if (output == ImageOutput.Png)
                {
                    if (!target16Bit && current.Format != Enums.BandFormat.Uchar)
                        current = Track(DowncastTo8Bit(current));
                    current.Pngsave(temp, compression: 6, bitdepth: target16Bit ? 16 : 8, keep: keep);
                }
                else if (output == ImageOutput.Webp)
                {
                    if (current.Format != Enums.BandFormat.Uchar)
                        current = Track(DowncastTo8Bit(current));
                    current.Webpsave(temp, q: options.Quality, lossless: options.Lossless, keep: keep);
                }
                else if (output == ImageOutput.Tiff)
                {
                    if (!target16Bit && current.Format != Enums.BandFormat.Uchar)
                        current = Track(DowncastTo8Bit(current));
                    current.Tiffsave(temp, compression: Enums.ForeignTiffCompression.Deflate, keep: keep);
                }
                else if (output == ImageOutput.Avif)
                {
                    if (current.Format != Enums.BandFormat.Uchar)
                        current = Track(DowncastTo8Bit(current));
                    // Effort 3 encodes about 3x faster than the libvips default (4) with practically the same size.
                    current.Heifsave(temp, q: options.Lossless ? 100 : options.Quality,
                        lossless: options.Lossless,
                        compression: Enums.ForeignHeifCompression.Av1,
                        effort: AvifEffort,
                        subsampleMode: options.Lossless ? Enums.ForeignSubsample.Off : Enums.ForeignSubsample.Auto,
                        keep: keep);
                }
                else if (output == ImageOutput.Jxl)
                {
                    if (current.Format != Enums.BandFormat.Uchar)
                        current = Track(DowncastTo8Bit(current));
                    current.Jxlsave(temp, q: options.Lossless ? 100 : options.Quality,
                        lossless: options.Lossless, keep: keep);
                }
                else
                {
                    throw new NotSupportedException(AppText.UnsupportedFormat);
                }
            }
            finally
            {
                for (var i = owned.Count - 1; i >= 0; i--) owned[i].Dispose();
            }

            progress?.Report(0.9);
            cancellationToken.ThrowIfCancellationRequested();
            var result = moveToAvailableName(temp, source, extension);
            progress?.Report(1);
            return result;
        }
        finally { tryDelete(temp); }
    }

    private static NetVips.Image DowncastTo8Bit(NetVips.Image image)
    {
        if (image.Format == Enums.BandFormat.Ushort)
        {
            using var scaled = image / 257.0;
            return scaled.Cast(Enums.BandFormat.Uchar);
        }
        return image.Cast(Enums.BandFormat.Uchar);
    }

    private static string ConvertWithMagick(string source, ImageOutput output, string extension,
        ImageConversionOptions options, IProgress<double>? progress, CancellationToken cancellationToken,
        Func<string, string, string> temporarySibling,
        Func<string, string, string, string> moveToAvailableName,
        Action<string> tryDelete)
    {
        var format = output switch
        {
            ImageOutput.Jpg => MagickFormat.Jpeg,
            ImageOutput.Png => MagickFormat.Png,
            ImageOutput.Webp => MagickFormat.WebP,
            ImageOutput.Bmp => MagickFormat.Bmp,
            ImageOutput.Tiff => MagickFormat.Tiff,
            ImageOutput.Jxl => MagickFormat.Jxl,
            ImageOutput.Ico => MagickFormat.Ico,
            _ => MagickFormat.Avif
        };
        var temp = temporarySibling(source, extension);
        var scratch = Path.Combine(Path.GetTempPath(), "LocalConverter", "magick", Guid.NewGuid().ToString("N"));
        using var resources = MagickResourceScope.Enter(scratch);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var frames = new MagickImageCollection())
            {
                frames.Ping(source);
                if (frames.Count != 1) throw new NotSupportedException(AppText.MultiFrameImage);
                var pixels = checked((long)frames[0].Width * frames[0].Height);
                if (pixels > MaxPixels) throw new NotSupportedException(AppText.ImageTooLarge);
            }
            cancellationToken.ThrowIfCancellationRequested();
            using var frame = new MagickImage(source);
            var originalDepth = frame.Depth;
            if (originalDepth > 8 && (output is not (ImageOutput.Png or ImageOutput.Tiff) || !options.PreserveHighBitDepth))
                WarningScope.Add("IMAGE_PRECISION_REDUCED", AppText.ImagePrecisionReduced);
            progress?.Report(0.3);
            frame.AutoOrient();
            if (!options.KeepMetadata)
            {
                foreach (var profile in new[] { "exif", "iptc", "xmp" }) frame.RemoveProfile(profile);
            }
            if (output is ImageOutput.Png or ImageOutput.Tiff)
                frame.Depth = options.PreserveHighBitDepth ? Math.Min(originalDepth, 16u) : 8u;
            else frame.Depth = 8;

            if (output == ImageOutput.Jpg)
            {
                frame.BackgroundColor = new MagickColor(options.JpegBackground);
                frame.Alpha(AlphaAction.Remove);
                frame.Quality = (uint)options.Quality;
            }
            else if (output == ImageOutput.Ico)
            {
                if (frame.Width > 256 || frame.Height > 256)
                    frame.Resize(new MagickGeometry(256, 256));
            }
            else
            {
                if (output is ImageOutput.Webp or ImageOutput.Avif or ImageOutput.Jxl)
                    frame.Quality = (uint)(output is (ImageOutput.Avif or ImageOutput.Jxl) && options.Lossless ? 100 : options.Quality);
                if (output == ImageOutput.Webp && options.Lossless)
                    frame.Settings.SetDefine(MagickFormat.WebP, "lossless", true);
                if (output == ImageOutput.Avif && options.Lossless)
                    frame.Settings.SetDefine("heic:chroma", "444");
                if (output == ImageOutput.Tiff) frame.SetCompression(CompressionMethod.Zip);
            }
            frame.Write(temp, format);
            progress?.Report(0.9);
            cancellationToken.ThrowIfCancellationRequested();
            var result = moveToAvailableName(temp, source, extension);
            progress?.Report(1);
            return result;
        }
        finally { tryDelete(temp); }
    }

    private static (double R, double G, double B) ParseHexColor(string hex) =>
        (byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
         byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
         byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    private static string ExtensionFor(ImageOutput output) => output switch
    {
        ImageOutput.Jpg => ".jpg",
        ImageOutput.Png => ".png",
        ImageOutput.Webp => ".webp",
        ImageOutput.Bmp => ".bmp",
        ImageOutput.Tiff => ".tiff",
        ImageOutput.Jxl => ".jxl",
        ImageOutput.Ico => ".ico",
        _ => ".avif"
    };
}
