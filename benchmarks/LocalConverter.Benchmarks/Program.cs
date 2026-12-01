using System.Diagnostics;
using System.Text.Json;
using ImageMagick;
using LocalConverter.Core;
using PDFtoImage;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Benchmarks require Windows.");
var full = args.Contains("--full", StringComparer.OrdinalIgnoreCase);
var digitalOnly = args.Contains("--digital-only", StringComparer.OrdinalIgnoreCase);
var sizes = full || digitalOnly ? new[] { 10, 100, 500 } : new[] { 10 };
var root = Path.Combine(Path.GetTempPath(), "LocalConverterBenchmark-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var results = new List<Measurement>();
try
{
    foreach (var count in sizes)
    {
        var digital = Path.Combine(root, $"digital-{count}.pdf");
        CreateDigital(digital, count);
        await Measure($"pdf-editable-docx-{count}", async () =>
        {
            var output = await ConversionService.ConvertAsync(digital, "docx");
            File.Delete(output);
        });
        await Measure($"pdf-visual-docx-{count}", async () =>
        {
            var output = await ConversionService.ConvertAsync(digital, "docx", pdfDocxMode: PdfDocxMode.Visual);
            File.Delete(output);
        });
        if (full)
        {
            var scanned = Path.Combine(root, $"scanned-{count}.pdf");
            CreateScanned(digital, scanned, count, root);
            await Measure($"ocr-{count}", async () =>
            {
                var output = Path.Combine(root, "ocr-" + Guid.NewGuid().ToString("N") + ".pdf");
                try { await PdfOcrService.CreateSearchableAsync(scanned, output); }
                finally { if (File.Exists(output)) File.Delete(output); }
            });
        }
    }
    foreach (var width in full ? new[] { 1024, 4096, 8192 } : new[] { 1024 })
    {
        var image = Path.Combine(root, $"image-{width}.png");
        using (var bitmap = new MagickImage(MagickColors.SkyBlue, (uint)width, (uint)width)) bitmap.Write(image);
        await Measure($"image-webp-{width}", async () =>
        {
            var output = await ConversionService.ConvertAsync(image, "webp");
            File.Delete(output);
        });
    }
    await Measure("select-10000", () =>
    {
        var pages = PdfPageSelection.Parse("1-10000", 10000);
        if (pages.Count != 10000) throw new InvalidDataException("Page selection lost items.");
        return Task.CompletedTask;
    });

    var project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var report = Path.Combine(project, "artifacts", "benchmark-results.json");
    Directory.CreateDirectory(Path.GetDirectoryName(report)!);
    await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new
    {
        generatedUtc = DateTimeOffset.UtcNow,
        full,
        digitalOnly,
        machine = Environment.MachineName,
        runtime = Environment.Version.ToString(),
        results
    }, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine(report);
}
finally { try { Directory.Delete(root, true); } catch (IOException) { } }

async Task Measure(string name, Func<Task> operation)
{
    await operation(); // Warmup is intentionally excluded from the measurements.
    for (var run = 1; run <= 3; run++)
    {
        var timer = Stopwatch.StartNew();
        var peakMain = Process.GetCurrentProcess().WorkingSet64;
        var peakEngines = 0L;
        var peakTemporary = 0L;
        using var sampling = new CancellationTokenSource();
        var monitor = Task.Run(async () =>
        {
            while (!sampling.IsCancellationRequested)
            {
                using var process = Process.GetCurrentProcess();
                peakMain = Math.Max(peakMain, process.WorkingSet64);
                long engines = 0;
                foreach (var engine in new[] { "soffice.bin", "ffmpeg", "qpdf", "tesseract" })
                    foreach (var child in Process.GetProcessesByName(engine))
                    {
                        using (child) { try { engines += child.WorkingSet64; } catch (InvalidOperationException) { } }
                    }
                peakEngines = Math.Max(peakEngines, engines);
                peakTemporary = Math.Max(peakTemporary, Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                    .Sum(path => { try { return new FileInfo(path).Length; } catch (IOException) { return 0; } }));
                try { await Task.Delay(200, sampling.Token); } catch (OperationCanceledException) { }
            }
        });
        try { await operation(); }
        finally
        {
            timer.Stop();
            await sampling.CancelAsync();
            await monitor;
        }
        results.Add(new Measurement(name, run, timer.Elapsed.TotalMilliseconds, peakMain, peakEngines, peakTemporary));
        Console.WriteLine($"{name} run {run}: {timer.Elapsed.TotalMilliseconds:F0} ms");
    }
}

static void CreateDigital(string path, int count)
{
    var builder = new PdfDocumentBuilder();
    var font = builder.AddStandard14Font(Standard14Font.Helvetica);
    for (var index = 0; index < count; index++)
    {
        var page = builder.AddPage(PageSize.A4);
        page.AddText($"Benchmark page {index + 1}", 12, new PdfPoint(54, 770), font);
    }
    File.WriteAllBytes(path, builder.Build());
}

static void CreateScanned(string digital, string scanned, int count, string root)
{
    var image = Path.Combine(root, "scan-source.png");
    using (var input = File.OpenRead(digital))
        Conversion.SavePng(image, input, page: 0, options: new RenderOptions(Dpi: 150));
    var bytes = File.ReadAllBytes(image);
    var builder = new PdfDocumentBuilder();
    for (var index = 0; index < count; index++)
        builder.AddPage(PageSize.A4).AddPng(bytes, new PdfRectangle(0, 0, 595, 842));
    File.WriteAllBytes(scanned, builder.Build());
    File.Delete(image);
}

internal sealed record Measurement(string Scenario, int Run, double Milliseconds,
    long MainWorkingSetBytes, long EngineWorkingSetBytes, long WorkspacePeakBytes);
