using System.Collections.Concurrent;
using PDFtoImage;
using PdfSharp.Drawing;
using PdfSharp.Pdf.IO;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace LocalConverter.Core;

public enum OcrMode { Automatic, Force }
public sealed record OcrOptions(OcrMode Mode = OcrMode.Automatic);

public static class PdfOcrService
{
    private static readonly Dictionary<string, string> SingleThreadEnv = new() { ["OMP_THREAD_LIMIT"] = "1" };

    public static bool NeedsOcr(string source)
    {
        using var pdf = PdfDocument.Open(source);
        return pdf.GetPages().Any(page => page.GetImages().Any() && page.Letters.Count == 0);
    }

    public static async Task<bool> NeedsOcrAsync(string source, CancellationToken cancellationToken = default) =>
        await Task.Run(() =>
        {
            using var pdf = PdfDocument.Open(source);
            foreach (var page in pdf.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var imageArea = page.GetImages().Sum(image => image.BoundingBox.Width * image.BoundingBox.Height);
                if (imageArea > 0 && (page.Letters.Count == 0 || imageArea >= page.Width * page.Height * 0.05))
                    return true;
            }
            return false;
        }, cancellationToken);

    public static Task CreateSearchableAsync(string source, string destination,
        CancellationToken cancellationToken = default, IProgress<double>? progress = null) =>
        CreateSearchableAsync(source, destination, new OcrOptions(), cancellationToken, progress);

    public static async Task CreateSearchableAsync(string source, string destination, OcrOptions options,
        CancellationToken cancellationToken = default, IProgress<double>? progress = null)
    {
        await CreateSearchableCoreAsync(source, destination, options, false, cancellationToken, progress);
    }

    internal static Task<bool> CreateSearchableIfNeededAsync(string source, string destination,
        CancellationToken cancellationToken = default, IProgress<double>? progress = null) =>
        CreateSearchableCoreAsync(source, destination, new OcrOptions(), true, cancellationToken, progress);

    private static async Task<bool> CreateSearchableCoreAsync(string source, string destination, OcrOptions options,
        bool onlyWhenNeeded, CancellationToken cancellationToken, IProgress<double>? progress)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("OCR is supported on Windows.");
        if (File.Exists(destination)) throw new IOException(AppText.NoAvailableName);
        cancellationToken.ThrowIfCancellationRequested();
        using var sourcePdf = PdfDocument.Open(source);
        var pages = sourcePdf.GetPages().ToArray();
        if (onlyWhenNeeded && !pages.Any(page =>
            {
                var imageArea = page.GetImages().Sum(image => image.BoundingBox.Width * image.BoundingBox.Height);
                return imageArea > 0 && (page.Letters.Count == 0 || imageArea >= page.Width * page.Height * 0.05);
            }))
            return false;
        var tesseract = Environment.GetEnvironmentVariable("LOCALCONVERTER_TESSERACT");
        if (string.IsNullOrWhiteSpace(tesseract))
            tesseract = Path.Combine(AppContext.BaseDirectory, "engine", "tesseract", "tesseract.exe");
        var tessdata = Environment.GetEnvironmentVariable("LOCALCONVERTER_TESSDATA");
        if (string.IsNullOrWhiteSpace(tessdata)) tessdata = Path.Combine(Path.GetDirectoryName(tesseract)!, "tessdata");
        if (!File.Exists(tesseract) || !File.Exists(Path.Combine(tessdata, "eng.traineddata"))
            || !File.Exists(Path.Combine(tessdata, "spa.traineddata")))
            throw new FileNotFoundException(AppText.OcrEngineMissing);

        var workspace = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,
            ".localconverter-ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        using var responseWorkspace = QpdfTool.UseWorkspace(workspace);
        try
        {
            var renderIndexes = Enumerable.Range(0, pages.Length)
                .Where(index => options.Mode == OcrMode.Force || pages[index].GetImages().Any()).ToArray();
            progress?.Report(0.05);

            var pageOutputs = new string?[pages.Length];
            var noTextPages = new ConcurrentBag<int>();
            var maxWorkers = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
            var completedCount = 0;

            // Pipeline: render and mask pages on one thread (PDFium single-threaded) and run Tesseract workers in parallel.
            if (renderIndexes.Length > 0)
            {
                using var workQueue = new BlockingCollection<(int PageIndex, string ImagePath)>(maxWorkers * 2);
                Exception? producerError = null;

                var producer = Task.Run(() =>
                {
                    try
                    {
                        using var renderedPages = PdfPageRenderer.Render(source, renderIndexes, 300).GetEnumerator();
                        foreach (var pageIndex in renderIndexes)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (!renderedPages.MoveNext()) throw new InvalidDataException(AppText.OcrFailed);
                            var imagePath = Path.Combine(workspace, $"page-{pageIndex + 1}.png");
                            using (var bitmap = renderedPages.Current)
                            using (var masked = MaskNativeTextAndNonImageAreas(bitmap, pages[pageIndex], options.Mode))
                                PdfPageRenderer.Save(masked, imagePath, false);
                            workQueue.Add((pageIndex, imagePath), cancellationToken);
                        }
                    }
                    catch (Exception ex) { producerError = ex; }
                    finally { workQueue.CompleteAdding(); }
                }, cancellationToken);

                var workerTasks = Enumerable.Range(0, Math.Min(maxWorkers, renderIndexes.Length)).Select(_ => Task.Run(async () =>
                {
                    foreach (var (pageIndex, imagePath) in workQueue.GetConsumingEnumerable(cancellationToken))
                    {
                        try
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var baseName = Path.Combine(workspace, $"ocr-{pageIndex + 1}");
                            var env = renderIndexes.Length > 1 ? SingleThreadEnv : null;
                            var result = await ExternalProcess.RunAsync(tesseract,
                                [imagePath, baseName, "-l", "spa+eng", "--tessdata-dir", tessdata, "--dpi", "300",
                                    "-c", "tessedit_create_pdf=1", "-c", "textonly_pdf=1"],
                                cancellationToken, TimeSpan.FromMinutes(2), environmentVariables: env);
                            var textPage = baseName + ".pdf";
                            if (result.ExitCode != 0 || !File.Exists(textPage)) throw new InvalidDataException(AppText.OcrFailed);
                            using (var recognized = PdfDocument.Open(textPage))
                            {
                                if (recognized.GetPage(1).Letters.Count == 0)
                                    noTextPages.Add(pageIndex);
                                else
                                    pageOutputs[pageIndex] = textPage;
                            }
                            var done = Interlocked.Increment(ref completedCount);
                            progress?.Report(0.05 + (double)done / renderIndexes.Length * 0.8);
                        }
                        finally { try { File.Delete(imagePath); } catch (IOException) { } }
                    }
                }, cancellationToken)).ToArray();

                await Task.WhenAll(workerTasks.Append(producer));
                if (producerError is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(producerError).Throw();
            }

            foreach (var _ in noTextPages)
                WarningScope.Add("OCR_NO_TEXT", PdfText.T("No se reconoció texto en una página.",
                    "No text was recognized on one page."));

            using var overlay = new PdfSharp.Pdf.PdfDocument();
            var imported = new List<PdfSharp.Pdf.PdfDocument>();
            var recognizedPages = 0;
            try
            {
                for (var index = 0; index < pages.Length; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var textPage = pageOutputs[index];
                    if (textPage is null)
                    {
                        AddBlankPage(overlay, pages[index]);
                        continue;
                    }
                    var importedPage = PdfReader.Open(textPage, PdfDocumentOpenMode.Import);
                    imported.Add(importedPage);
                    overlay.AddPage(importedPage.Pages[0]);
                    recognizedPages++;
                }

                progress?.Report(0.9);
                var staged = Path.Combine(workspace, "result.pdf");
                if (recognizedPages == 0) File.Copy(source, staged);
                else
                {
                    var overlayPath = Path.Combine(workspace, "overlay.pdf");
                    overlay.Save(overlayPath);
                    await QpdfTool.RunAsync([source, "--overlay", overlayPath, "--", staged], cancellationToken);
                    if (!File.Exists(staged) || new FileInfo(staged).Length == 0)
                        throw new InvalidDataException(AppText.OcrFailed);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(staged, destination);
                progress?.Report(1);
            }
            finally { foreach (var pdf in imported) pdf.Dispose(); }
            return true;
        }
        finally { try { Directory.Delete(workspace, true); } catch { } }
    }

    private static void AddBlankPage(PdfSharp.Pdf.PdfDocument overlay, Page source)
    {
        var page = overlay.AddPage();
        page.Width = XUnit.FromPoint(source.Width);
        page.Height = XUnit.FromPoint(source.Height);
    }

    private static SKBitmap MaskNativeTextAndNonImageAreas(SKBitmap bitmap, Page page, OcrMode mode)
    {
        var output = new SKBitmap(bitmap.Width, bitmap.Height);
        using var canvas = new SKCanvas(output);
        canvas.Clear(SKColors.White);
        var scaleX = bitmap.Width / page.Width;
        var scaleY = bitmap.Height / page.Height;
        if (mode == OcrMode.Force)
            canvas.DrawBitmap(bitmap, 0, 0, new SKSamplingOptions());
        else
        {
            foreach (var image in page.GetImages())
            {
                var rect = ToPixels(image.BoundingBox.Left, image.BoundingBox.Top,
                    image.BoundingBox.Right, image.BoundingBox.Bottom, page.Height, scaleX, scaleY);
                canvas.DrawBitmap(bitmap, rect, rect, new SKSamplingOptions());
            }
        }
        using var white = new SKPaint { Color = SKColors.White };
        foreach (var letter in page.Letters)
        {
            var box = letter.BoundingBox;
            var rect = ToPixels(box.Left, box.Top, box.Right, box.Bottom, page.Height, scaleX, scaleY);
            rect.Inflate(3, 3);
            canvas.DrawRect(rect, white);
        }
        canvas.Flush();
        return output;
    }

    private static SKRect ToPixels(double left, double top, double right, double bottom,
        double pageHeight, double scaleX, double scaleY) =>
        new((float)(left * scaleX), (float)((pageHeight - top) * scaleY),
            (float)(right * scaleX), (float)((pageHeight - bottom) * scaleY));
}
