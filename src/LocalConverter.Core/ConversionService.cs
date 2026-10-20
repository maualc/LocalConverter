using System.Diagnostics;
using ImageMagick;

namespace LocalConverter.Core;

public enum InputKind { Unsupported, Image, Document }
public enum ImageOutput { Jpg, Png, Webp }

public static class ConversionService
{
    public static InputKind Classify(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".png" or ".webp" => InputKind.Image,
        ".docx" => InputKind.Document,
        _ => InputKind.Unsupported
    };

    public static bool IsSameImageFormat(string source, ImageOutput output)
    {
        var extension = Path.GetExtension(source).ToLowerInvariant();
        return output switch
        {
            ImageOutput.Jpg => extension is ".jpg" or ".jpeg",
            ImageOutput.Png => extension == ".png",
            _ => extension == ".webp"
        };
    }

    public static async Task<string> ConvertAsync(string source, ImageOutput output, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("No se encuentra el archivo.", source);
        return Classify(source) switch
        {
            InputKind.Image => await Task.Run(() => ConvertImage(source, output), cancellationToken),
            InputKind.Document => await ConvertDocumentAsync(source, cancellationToken),
            _ => throw new NotSupportedException("Formato no compatible.")
        };
    }

    private static string ConvertImage(string source, ImageOutput output)
    {
        var extension = output switch { ImageOutput.Jpg => ".jpg", ImageOutput.Png => ".png", _ => ".webp" };
        if (IsSameImageFormat(source, output))
            throw new InvalidOperationException("El archivo ya tiene ese formato. Elige otro.");

        var format = output switch { ImageOutput.Jpg => MagickFormat.Jpeg, ImageOutput.Png => MagickFormat.Png, _ => MagickFormat.WebP };
        var temp = TemporarySibling(source, extension);
        try
        {
            using var frames = new MagickImageCollection(source);
            if (frames.Count != 1) throw new NotSupportedException("Las imágenes animadas no se convierten en esta versión.");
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
                if (output == ImageOutput.Webp) frame.Quality = 90;
                frame.Write(temp, format);
            }
            return MoveToAvailableName(temp, source, extension);
        }
        finally { TryDelete(temp); }
    }

    private static async Task<string> ConvertDocumentAsync(string source, CancellationToken cancellationToken)
    {
        var engineRoot = Environment.GetEnvironmentVariable("LOCALCONVERTER_SOFFICE");
        var exe = !string.IsNullOrWhiteSpace(engineRoot)
            ? engineRoot
            : Path.Combine(AppContext.BaseDirectory, "engine", "libreoffice", "program", "soffice.com");
        if (!File.Exists(exe))
        {
            var fallback = Path.ChangeExtension(exe, ".exe");
            if (File.Exists(fallback)) exe = fallback;
            else throw new FileNotFoundException("No se encuentra el motor local de documentos. Reinstala LocalConverter.", exe);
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
            foreach (var arg in new[] { "--headless", "--nologo", "--nodefault", "--norestore", "--convert-to", "pdf:writer_pdf_Export", "--outdir", outputDir, source })
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("No se pudo iniciar LibreOffice.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                throw new TimeoutException("La conversión tardó más de dos minutos o fue cancelada.");
            }
            var expected = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(source) + ".pdf");
            if (process.ExitCode != 0 || !File.Exists(expected))
                throw new InvalidOperationException("LibreOffice no pudo convertir el documento. Comprueba que el DOCX no esté dañado o protegido.");
            return MoveToAvailableName(expected, source, ".pdf");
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
        throw new IOException("No se encontró un nombre libre para el resultado.");
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
