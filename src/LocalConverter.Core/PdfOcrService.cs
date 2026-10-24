using System.Diagnostics;
using PDFtoImage;
using UglyToad.PdfPig;

namespace LocalConverter.Core;

public static class PdfOcrService
{
    public static bool NeedsOcr(string source)
    {
        using var pdf = PdfDocument.Open(source);
        // A truly blank or vector-only page has nothing for OCR to read.
        return pdf.GetPages().Any(page => page.Letters.Count == 0 && page.GetImages().Any());
    }

    public static async Task CreateSearchableAsync(string source, string destination,
        CancellationToken cancellationToken = default, IProgress<double>? progress = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("OCR is supported on Windows.");
        if (File.Exists(destination)) throw new IOException(AppText.NoAvailableName);
        var tesseract = Environment.GetEnvironmentVariable("LOCALCONVERTER_TESSERACT");
        if (string.IsNullOrWhiteSpace(tesseract))
            tesseract = Path.Combine(AppContext.BaseDirectory, "engine", "tesseract", "tesseract.exe");
        var tessdata = Environment.GetEnvironmentVariable("LOCALCONVERTER_TESSDATA");
        if (string.IsNullOrWhiteSpace(tessdata))
            tessdata = Path.Combine(Path.GetDirectoryName(tesseract)!, "tessdata");
        if (!File.Exists(tesseract) || !File.Exists(Path.Combine(tessdata, "eng.traineddata"))
            || !File.Exists(Path.Combine(tessdata, "spa.traineddata")))
            throw new FileNotFoundException(AppText.OcrEngineMissing);
        var qpdf = Environment.GetEnvironmentVariable("LOCALCONVERTER_QPDF");
        if (string.IsNullOrWhiteSpace(qpdf))
            qpdf = Path.Combine(AppContext.BaseDirectory, "engine", "qpdf", "bin", "qpdf.exe");
        if (!File.Exists(qpdf)) throw new FileNotFoundException(AppText.EngineMissing, qpdf);

        var workspace = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,
            ".localconverter-ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        try
        {
            using var pdf = PdfDocument.Open(source);
            var pieces = new List<(string Path, int Page)>();
            for (var index = 0; index < pdf.NumberOfPages; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = pdf.GetPage(index + 1);
                if (page.Letters.Count > 0)
                    pieces.Add((source, index + 1));
                else
                {
                    var image = Path.Combine(workspace, $"page-{index + 1}.png");
                    using (var input = File.OpenRead(source))
                        Conversion.SavePng(image, input, page: index, options: new RenderOptions(Dpi: 300));
                    var baseName = Path.Combine(workspace, $"ocr-{index + 1}");
                    await RunAsync(tesseract, [image, baseName, "-l", "spa+eng", "--tessdata-dir", tessdata,
                        "-c", "tessedit_create_pdf=1"], cancellationToken);
                    var searchablePage = baseName + ".pdf";
                    if (!File.Exists(searchablePage)) throw new InvalidDataException(AppText.OcrFailed);
                    pieces.Add((searchablePage, 1));
                }
                progress?.Report((index + 1.0) / pdf.NumberOfPages * 0.85);
            }
            var staged = Path.Combine(workspace, "result.pdf");
            var args = new List<string> { "--empty", "--pages" };
            foreach (var piece in pieces)
            {
                args.Add(piece.Path);
                args.Add(piece.Page.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            args.Add("--");
            args.Add(staged);
            await RunAsync(qpdf, args, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(staged)) throw new InvalidDataException(AppText.OcrFailed);
            File.Move(staged, destination);
            progress?.Report(1);
        }
        finally { try { Directory.Delete(workspace, true); } catch { } }
    }

    private static async Task RunAsync(string executable, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException(AppText.OcrFailed);
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        try { await process.WaitForExitAsync(cancellationToken); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }
        await stdout;
        var error = await stderr;
        if (process.ExitCode != 0)
            throw new InvalidDataException(string.IsNullOrWhiteSpace(error) ? AppText.OcrFailed : error.Trim());
    }
}
