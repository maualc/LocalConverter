using System.Diagnostics;
using System.Globalization;
using ImageMagick;
using System.Text;
using System.Text.Json;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace LocalConverter.Core;

public enum InputKind { Unsupported, Image, Document, Pdf, Media }
public enum ImageOutput { Jpg, Png, Webp, Bmp, Tiff, Avif }

public static class ConversionService
{
    public static async Task<ConversionResult> ConvertDetailedAsync(string source, string target,
        CancellationToken cancellationToken = default, IProgress<double>? progress = null,
        PdfDocxMode pdfDocxMode = PdfDocxMode.Editable, ImageConversionOptions? imageOptions = null)
    {
        using var warnings = new WarningScope();
        var path = await ConvertAsync(source, target, cancellationToken, progress, pdfDocxMode, imageOptions);
        return new ConversionResult(path, warnings.Warnings.ToArray());
    }

    public static InputKind Classify(string path) => ConversionCatalog.Classify(path);

    public static bool IsSameImageFormat(string source, ImageOutput output)
    {
        var extension = Path.GetExtension(source).ToLowerInvariant();
        return output switch
        {
            ImageOutput.Jpg => extension is ".jpg" or ".jpeg",
            ImageOutput.Png => extension == ".png",
            ImageOutput.Webp => extension == ".webp",
            ImageOutput.Bmp => extension == ".bmp",
            ImageOutput.Tiff => extension is ".tif" or ".tiff",
            _ => extension == ".avif"
        };
    }

    public static Task<string> ConvertAsync(string source, ImageOutput output, CancellationToken cancellationToken = default) =>
        ConvertAsync(source, output.ToString().ToLowerInvariant(), cancellationToken);

    public static async Task<string> ConvertAsync(string source, string target, CancellationToken cancellationToken = default,
        IProgress<double>? progress = null, PdfDocxMode pdfDocxMode = PdfDocxMode.Editable,
        ImageConversionOptions? imageOptions = null)
    {
        if (!File.Exists(source)) throw new FileNotFoundException(AppText.FileNotFound, source);
        if (Classify(source) == InputKind.Image &&
            Enum.TryParse<ImageOutput>(target, true, out var selected) && IsSameImageFormat(source, selected))
            throw new InvalidOperationException(AppText.AlreadySameFormat);
        if (!ConversionCatalog.CanConvert(source, target)) throw new NotSupportedException(AppText.UnsupportedFormat);
        progress?.Report(0);
        return Classify(source) switch
        {
            InputKind.Image => await Task.Run(() => ConvertImage(source, Enum.Parse<ImageOutput>(target, true),
                imageOptions ?? new ImageConversionOptions(), progress, cancellationToken), cancellationToken),
            InputKind.Document => await ConvertDocumentAsync(source, target.ToLowerInvariant(), cancellationToken, progress),
            InputKind.Pdf => await ConvertPdfAsync(source, target.ToLowerInvariant(), cancellationToken, progress, pdfDocxMode),
            InputKind.Media => await ConvertMediaAsync(source, cancellationToken, progress),
            _ => throw new NotSupportedException(AppText.UnsupportedFormat)
        };
    }

    private static async Task<string> ConvertPdfAsync(string source, string target, CancellationToken cancellationToken,
        IProgress<double>? progress, PdfDocxMode pdfDocxMode)
    {
        if (target is "docx" or "odt" or "rtf")
        {
            var temporary = TemporarySibling(source, ".docx");
            var ocrPdf = TemporarySibling(source, ".pdf");
            string? converted = null;
            try
            {
                var input = source;
                if (target != "docx" || pdfDocxMode == PdfDocxMode.Editable)
                {
                    if (await PdfOcrService.NeedsOcrAsync(source, cancellationToken))
                    {
                        await PdfOcrService.CreateSearchableAsync(source, ocrPdf, cancellationToken);
                        input = ocrPdf;
                    }
                }
                var mode = target == "docx" ? pdfDocxMode : PdfDocxMode.Editable;
                var layoutProgress = progress is null ? null : new InlineProgress(value => progress.Report(value * (target == "docx" ? 0.95 : 0.7)));
                await PdfDocxConverter.ConvertAsync(input, temporary, mode, cancellationToken, layoutProgress);
                converted = target == "docx" ? temporary : await ConvertDocumentAsync(temporary, target, cancellationToken,
                    progress is null ? null : new InlineProgress(value => progress.Report(0.7 + value * 0.25)));
                cancellationToken.ThrowIfCancellationRequested();
                var result = MoveToAvailableName(converted, source, "." + target);
                progress?.Report(1);
                return result;
            }
            finally { TryDelete(temporary); TryDelete(ocrPdf); if (converted is not null) TryDelete(converted); }
        }
        var jobDir = Path.Combine(Path.GetTempPath(), "LocalConverter", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(jobDir);
        try
        {
            var textPath = Path.Combine(jobDir, Path.GetFileNameWithoutExtension(source) + ".txt");
            var ocrPdf = Path.Combine(jobDir, "searchable.pdf");
            var input = source;
            if (await PdfOcrService.NeedsOcrAsync(source, cancellationToken))
            {
                await PdfOcrService.CreateSearchableAsync(source, ocrPdf, cancellationToken);
                input = ocrPdf;
            }
            var text = new StringBuilder();
            await Task.Run(() =>
            {
                using var pdf = PdfDocument.Open(input);
                var pageCount = pdf.NumberOfPages;
                foreach (var page in pdf.GetPages())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var pageText = ContentOrderTextExtractor.GetText(page).Trim();
                    if (pageText.Length > 0) text.AppendLine(pageText).AppendLine();
                    progress?.Report(0.05 + page.Number * 0.55 / pageCount);
                }
            }, cancellationToken);
            if (text.Length == 0) throw new InvalidOperationException(AppText.PdfHasNoText);
            await File.WriteAllTextAsync(textPath, text.ToString().TrimEnd() + Environment.NewLine, new UTF8Encoding(false), cancellationToken);
            if (target == "txt")
            {
                cancellationToken.ThrowIfCancellationRequested();
                var output = MoveToAvailableName(textPath, source, ".txt");
                progress?.Report(1);
                return output;
            }
            var documentProgress = progress is null ? null : new InlineProgress(value => progress.Report(0.6 + value * 0.35));
            var converted = await ConvertDocumentAsync(textPath, target, cancellationToken, documentProgress);
            progress?.Report(0.98);
            cancellationToken.ThrowIfCancellationRequested();
            var finalOutput = MoveToAvailableName(converted, source, "." + target);
            progress?.Report(1);
            return finalOutput;
        }
        finally
        {
            try { Directory.Delete(jobDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<string> ConvertMediaAsync(string source, CancellationToken cancellationToken, IProgress<double>? progress)
    {
        var ffmpeg = Environment.GetEnvironmentVariable("LOCALCONVERTER_FFMPEG");
        if (string.IsNullOrWhiteSpace(ffmpeg))
            ffmpeg = Path.Combine(AppContext.BaseDirectory, "engine", "ffmpeg", "bin", "ffmpeg.exe");
        var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");
        if (!File.Exists(ffmpeg)) throw new FileNotFoundException(AppText.MediaEngineMissing, ffmpeg);
        if (!File.Exists(ffprobe)) throw new FileNotFoundException(AppText.MediaEngineMissing, ffprobe);

        var probe = await RunMediaToolAsync(ffprobe,
            ["-v", "error", "-select_streams", "a:0", "-show_entries", "stream=index:format=duration", "-of", "json", source],
            cancellationToken, timeout: TimeSpan.FromSeconds(30));
        if (probe.ExitCode != 0) throw new InvalidOperationException(AppText.MediaFailed);
        using var probeJson = JsonDocument.Parse(probe.StandardOutput);
        if (!probeJson.RootElement.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0)
            throw new InvalidOperationException(AppText.MediaNoAudio);
        double duration = 0;
        if (probeJson.RootElement.TryGetProperty("format", out var format)
            && format.TryGetProperty("duration", out var durationText))
            double.TryParse(durationText.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration);
        progress?.Report(0.05);

        var temp = TemporarySibling(source, ".mp3");
        try
        {
            var result = await RunMediaToolAsync(ffmpeg,
                ["-hide_banner", "-nostdin", "-loglevel", "error", "-i", source,
                 "-map", "0:a:0", "-vn", "-c:a", "libmp3lame", "-q:a", "2", "-progress", "pipe:1", "-nostats", "-y", temp],
                cancellationToken,
                line =>
                {
                    if (duration > 0 && line.StartsWith("out_time_us=", StringComparison.Ordinal)
                        && long.TryParse(line.AsSpan("out_time_us=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds))
                        progress?.Report(Math.Clamp(0.05 + microseconds / (duration * 1_000_000) * 0.9, 0.05, 0.95));
                }, inactivityTimeout: TimeSpan.FromMinutes(2));
            if (result.ExitCode != 0 || !File.Exists(temp) || new FileInfo(temp).Length == 0)
                throw new InvalidOperationException(AppText.MediaFailed);
            progress?.Report(0.98);
            cancellationToken.ThrowIfCancellationRequested();
            var output = MoveToAvailableName(temp, source, ".mp3");
            progress?.Report(1);
            return output;
        }
        finally { TryDelete(temp); }
    }

    private static Task<ProcessResult> RunMediaToolAsync(string executable, string[] arguments,
        CancellationToken cancellationToken, Action<string>? onOutputLine = null,
        TimeSpan? timeout = null, TimeSpan? inactivityTimeout = null) =>
        ExternalProcess.RunAsync(executable, arguments, cancellationToken, timeout, inactivityTimeout, onOutputLine);

    private static string ConvertImage(string source, ImageOutput output, ImageConversionOptions options,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        options.Validate();
        var extension = output switch
        {
            ImageOutput.Jpg => ".jpg", ImageOutput.Png => ".png", ImageOutput.Webp => ".webp",
            ImageOutput.Bmp => ".bmp", ImageOutput.Tiff => ".tiff", _ => ".avif"
        };

        var format = output switch
        {
            ImageOutput.Jpg => MagickFormat.Jpeg, ImageOutput.Png => MagickFormat.Png, ImageOutput.Webp => MagickFormat.WebP,
            ImageOutput.Bmp => MagickFormat.Bmp, ImageOutput.Tiff => MagickFormat.Tiff, _ => MagickFormat.Avif
        };
        var temp = TemporarySibling(source, extension);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConfigureImageResources();
            using (var frames = new MagickImageCollection())
            {
                frames.Ping(source);
                if (frames.Count != 1) throw new NotSupportedException(AppText.MultiFrameImage);
                var pixels = checked((long)frames[0].Width * frames[0].Height);
                if (pixels > 100_000_000) throw new NotSupportedException(AppText.ImageTooLarge);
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
            else
            {
                if (output is ImageOutput.Webp or ImageOutput.Avif)
                    frame.Quality = (uint)(output == ImageOutput.Avif && options.Lossless ? 100 : options.Quality);
                if (output == ImageOutput.Webp && options.Lossless)
                    frame.Settings.SetDefine(MagickFormat.WebP, "lossless", true);
                if (output == ImageOutput.Avif && options.Lossless)
                    frame.Settings.SetDefine("heic:chroma", "444");
                if (output == ImageOutput.Tiff) frame.SetCompression(CompressionMethod.Zip);
            }
            frame.Write(temp, format);
            progress?.Report(0.9);
            cancellationToken.ThrowIfCancellationRequested();
            var result = MoveToAvailableName(temp, source, extension);
            progress?.Report(1);
            return result;
        }
        finally { TryDelete(temp); }
    }

    private static readonly object ImageResourceLock = new();
    private static bool _imageResourcesConfigured;

    private static void ConfigureImageResources()
    {
        lock (ImageResourceLock)
        {
            if (_imageResourcesConfigured) return;
            var tempDirectory = Path.Combine(Path.GetTempPath(), "LocalConverter", "magick");
            Directory.CreateDirectory(tempDirectory);
            MagickNET.SetTempDirectory(tempDirectory);
            var limits = new ImageMagick.Factories.MagickFactory().ResourceLimits;
            limits.Memory = 512UL * 1024 * 1024;
            limits.Disk = 2UL * 1024 * 1024 * 1024;
            _imageResourcesConfigured = true;
        }
    }

    private static async Task<string> ConvertDocumentAsync(string source, string target, CancellationToken cancellationToken, IProgress<double>? progress)
    {
        var engineRoot = Environment.GetEnvironmentVariable("LOCALCONVERTER_SOFFICE");
        var exe = !string.IsNullOrWhiteSpace(engineRoot)
            ? engineRoot
            : Path.Combine(AppContext.BaseDirectory, "engine", "libreoffice", "program", "soffice.com");
        if (!File.Exists(exe))
        {
            var fallback = Path.ChangeExtension(exe, ".exe");
            if (File.Exists(fallback)) exe = fallback;
            else throw new FileNotFoundException(AppText.EngineMissing, exe);
        }

        var jobDir = Path.Combine(Path.GetTempPath(), "LocalConverter", Guid.NewGuid().ToString("N"));
        var profileDir = Path.Combine(jobDir, "profile");
        var outputDir = Path.Combine(jobDir, "output");
        Directory.CreateDirectory(profileDir);
        Directory.CreateDirectory(outputDir);
        try
        {
            var arguments = new List<string> { "-env:UserInstallation=" + new Uri(profileDir + Path.DirectorySeparatorChar).AbsoluteUri };
            var pdfFilter = Path.GetExtension(source).ToLowerInvariant() switch
            {
                ".pptx" or ".odp" => "impress_pdf_Export",
                ".xlsx" or ".ods" => "calc_pdf_Export",
                _ => "writer_pdf_Export"
            };
            var export = target switch
            {
                "pdf" => "pdf:" + pdfFilter,
                "docx" => "docx:Office Open XML Text",
                "odt" => "odt:writer8",
                "rtf" => "rtf:Rich Text Format",
                "txt" => "txt:Text (encoded):UTF8",
                _ => throw new NotSupportedException(AppText.UnsupportedFormat)
            };
            arguments.AddRange(["--headless", "--nologo", "--nodefault", "--norestore", "--convert-to", export, "--outdir", outputDir, source]);
            progress?.Report(0.1);
            ProcessResult result;
            try { result = await ExternalProcess.RunAsync(exe, arguments, cancellationToken, TimeSpan.FromMinutes(2)); }
            catch (TimeoutException) { throw new TimeoutException(AppText.ConversionTimedOut); }
            var extension = "." + target;
            var expected = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(source) + extension);
            if (result.ExitCode != 0 || !File.Exists(expected))
                throw new InvalidOperationException(AppText.DocumentFailed);
            progress?.Report(0.9);
            cancellationToken.ThrowIfCancellationRequested();
            var output = MoveToAvailableName(expected, source, extension);
            progress?.Report(1);
            return output;
        }
        finally
        {
            try { Directory.Delete(jobDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string TemporarySibling(string source, string extension) =>
        Path.Combine(Path.GetDirectoryName(source)!, $".localconverter-{Guid.NewGuid():N}{extension}");

    private static string MoveToAvailableName(string temp, string source, string extension)
    {
        var folder = Path.GetDirectoryName(source)!;
        var stem = Path.GetFileNameWithoutExtension(source);
        for (var index = 0; index < 10000; index++)
        {
            var suffix = index == 0 ? "" : $" ({index})";
            var path = Path.Combine(folder, stem + suffix + extension);
            if (File.Exists(path)) continue;
            try { File.Move(temp, path); return path; }
            catch (IOException) when (File.Exists(path)) { }
        }
        throw new IOException(AppText.NoAvailableName);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private sealed class InlineProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
