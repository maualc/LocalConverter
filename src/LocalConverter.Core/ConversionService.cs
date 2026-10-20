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

    public static async Task<string> ConvertAsync(string source, string target, CancellationToken cancellationToken = default, IProgress<double>? progress = null)
    {
        if (!File.Exists(source)) throw new FileNotFoundException(AppText.FileNotFound, source);
        if (Classify(source) == InputKind.Image &&
            Enum.TryParse<ImageOutput>(target, true, out var selected) && IsSameImageFormat(source, selected))
            throw new InvalidOperationException(AppText.AlreadySameFormat);
        if (!ConversionCatalog.CanConvert(source, target)) throw new NotSupportedException(AppText.UnsupportedFormat);
        return Classify(source) switch
        {
            InputKind.Image => await Task.Run(() => ConvertImage(source, Enum.Parse<ImageOutput>(target, true)), cancellationToken),
            InputKind.Document => await ConvertDocumentAsync(source, target.ToLowerInvariant(), cancellationToken),
            InputKind.Pdf => await ConvertPdfAsync(source, target.ToLowerInvariant(), cancellationToken),
            InputKind.Media => await ConvertMediaAsync(source, cancellationToken, progress),
            _ => throw new NotSupportedException(AppText.UnsupportedFormat)
        };
    }

    private static async Task<string> ConvertPdfAsync(string source, string target, CancellationToken cancellationToken)
    {
        var jobDir = Path.Combine(Path.GetTempPath(), "LocalConverter", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(jobDir);
        try
        {
            var textPath = Path.Combine(jobDir, Path.GetFileNameWithoutExtension(source) + ".txt");
            var text = new StringBuilder();
            await Task.Run(() =>
            {
                using var pdf = PdfDocument.Open(source);
                foreach (var page in pdf.GetPages())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var pageText = ContentOrderTextExtractor.GetText(page).Trim();
                    if (pageText.Length > 0) text.AppendLine(pageText).AppendLine();
                }
            }, cancellationToken);
            if (text.Length == 0) throw new InvalidOperationException(AppText.PdfHasNoText);
            await File.WriteAllTextAsync(textPath, text.ToString().TrimEnd() + Environment.NewLine, new UTF8Encoding(false), cancellationToken);
            if (target == "txt") return MoveToAvailableName(textPath, source, ".txt");
            var converted = await ConvertDocumentAsync(textPath, target, cancellationToken);
            return MoveToAvailableName(converted, source, "." + target);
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
            cancellationToken);
        if (probe.ExitCode != 0) throw new InvalidOperationException(AppText.MediaFailed);
        using var probeJson = JsonDocument.Parse(probe.StandardOutput);
        if (!probeJson.RootElement.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0)
            throw new InvalidOperationException(AppText.MediaNoAudio);
        double duration = 0;
        if (probeJson.RootElement.TryGetProperty("format", out var format)
            && format.TryGetProperty("duration", out var durationText))
            double.TryParse(durationText.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration);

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
                        progress?.Report(Math.Clamp(microseconds / (duration * 1_000_000), 0, 0.99));
                });
            if (result.ExitCode != 0 || !File.Exists(temp) || new FileInfo(temp).Length == 0)
                throw new InvalidOperationException(AppText.MediaFailed);
            return MoveToAvailableName(temp, source, ".mp3");
        }
        finally { TryDelete(temp); }
    }

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunMediaToolAsync(
        string executable, string[] arguments, CancellationToken cancellationToken, Action<string>? onOutputLine = null)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException(AppText.MediaFailed);
        var standardOutput = onOutputLine is null
            ? process.StandardOutput.ReadToEndAsync()
            : ReadMediaProgressAsync(process.StandardOutput, onOutputLine);
        var standardError = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(cancellationToken); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }
        return (process.ExitCode, await standardOutput, await standardError);
    }

    private static async Task<string> ReadMediaProgressAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync() is { } line) onLine(line);
        return string.Empty;
    }

    private static string ConvertImage(string source, ImageOutput output)
    {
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
            using var frames = new MagickImageCollection(source);
            if (frames.Count != 1) throw new NotSupportedException(AppText.MultiFrameImage);
            var frame = frames[0];
            frame.AutoOrient();
            if (output == ImageOutput.Jpg)
            {
                using var white = new MagickImage(MagickColors.White, frame.Width, frame.Height);
                white.Composite(frame, CompositeOperator.Over);
                white.Quality = 90;
                white.Write(temp, format);
            }
            else
            {
                if (output is ImageOutput.Webp or ImageOutput.Avif) frame.Quality = 90;
                frame.Write(temp, format);
            }
            return MoveToAvailableName(temp, source, extension);
        }
        finally { TryDelete(temp); }
    }

    private static async Task<string> ConvertDocumentAsync(string source, string target, CancellationToken cancellationToken)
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
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                WorkingDirectory = Path.GetDirectoryName(exe)!
            };
            info.ArgumentList.Add("-env:UserInstallation=" + new Uri(profileDir + Path.DirectorySeparatorChar).AbsoluteUri);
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
            foreach (var arg in new[] { "--headless", "--nologo", "--nodefault", "--norestore", "--convert-to", export, "--outdir", outputDir, source })
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new InvalidOperationException(AppText.EngineStartFailed);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                throw new TimeoutException(AppText.ConversionTimedOut);
            }
            var extension = "." + target;
            var expected = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(source) + extension);
            if (process.ExitCode != 0 || !File.Exists(expected))
                throw new InvalidOperationException(AppText.DocumentFailed);
            return MoveToAvailableName(expected, source, extension);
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
}
