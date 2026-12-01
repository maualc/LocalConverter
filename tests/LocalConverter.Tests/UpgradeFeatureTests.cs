using System.Diagnostics;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using ImageMagick;
using LocalConverter.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace LocalConverter.Tests;

public sealed class UpgradeFeatureTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LocalConverterUpgradeTests", Guid.NewGuid().ToString("N"));
    public UpgradeFeatureTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch { } }

    [Theory]
    [InlineData(PdfDocxMode.Editable)]
    [InlineData(PdfDocxMode.Visual)]
    public async Task GeneratedDocxIncludesWordWebRequiredParts(PdfDocxMode mode)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(PageSize.A4).AddText("Word web compatibility check", 12, new PdfPoint(50, 750), font);
        var source = Path.Combine(_folder, $"compat-{mode}.pdf");
        File.WriteAllBytes(source, builder.Build());

        var output = await ConversionService.ConvertAsync(source, "docx", pdfDocxMode: mode);
        using var docx = WordprocessingDocument.Open(output, false);
        Assert.NotNull(docx.MainDocumentPart!.StyleDefinitionsPart?.Styles);
        Assert.NotNull(docx.MainDocumentPart.DocumentSettingsPart?.Settings);
        Assert.NotNull(docx.MainDocumentPart.FontTablePart?.Fonts);
        Assert.Equal("LocalConverter", docx.PackageProperties.Creator);
        var errors = new OpenXmlValidator().Validate(docx).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(e => e.Description)));
    }

    [Fact]
    public async Task NewImageFormatsJxlSvgIcoAndCustomOutputDirectoryWork()
    {
        var outDir = Path.Combine(_folder, "custom-out");
        var png = Path.Combine(_folder, "sample.png");
        using (var img = new MagickImage(MagickColors.Teal, 64, 64)) img.Write(png, MagickFormat.Png);

        var jxl = await ConversionService.ConvertAsync(png, "jxl", outputDirectory: outDir);
        Assert.Equal(outDir, Path.GetDirectoryName(jxl));
        Assert.True(new FileInfo(jxl).Length > 0);
        Assert.False(File.Exists(Path.Combine(_folder, "sample.jxl")));

        var roundTrip = await ConversionService.ConvertAsync(jxl, "png", outputDirectory: outDir);
        using (var decoded = new MagickImage(roundTrip))
            Assert.Equal((64u, 64u), (decoded.Width, decoded.Height));

        var ico = await ConversionService.ConvertAsync(png, "ico", outputDirectory: outDir);
        Assert.True(new FileInfo(ico).Length > 0);

        var svg = Path.Combine(_folder, "vector.svg");
        File.WriteAllText(svg, """<svg xmlns="http://www.w3.org/2000/svg" width="48" height="48"><rect width="48" height="48" fill="#067D72"/></svg>""");
        var svgPng = await ConversionService.ConvertAsync(svg, "png", outputDirectory: outDir);
        Assert.True(new FileInfo(svgPng).Length > 0);
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_FFMPEG")]
    public async Task ExtendedMediaTargetsConvertAudioAndVideo()
    {
        var ffmpeg = Environment.GetEnvironmentVariable("LOCALCONVERTER_FFMPEG")!;
        var source = Path.Combine(_folder, "clip.mp4");
        RunTool(ffmpeg, "-hide_banner", "-loglevel", "error",
            "-f", "lavfi", "-i", "color=c=teal:s=64x64:d=1",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=1",
            "-c:v", "mpeg4", "-c:a", "aac", "-shortest", "-y", source);

        foreach (var target in new[] { "wav", "flac", "m4a", "ogg", "gif", "webm" })
        {
            var output = await ConversionService.ConvertAsync(source, target);
            Assert.EndsWith("." + target, output, StringComparison.OrdinalIgnoreCase);
            Assert.True(new FileInfo(output).Length > 0, $"Empty output for {target}");
        }
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_SOFFICE")]
    public async Task LibreOfficeDocumentBatchConvertsMultipleFilesInOneRun()
    {
        var sources = Enumerable.Range(1, 3).Select(i =>
        {
            var path = Path.Combine(_folder, $"batch-{i}.rtf");
            File.WriteAllText(path, $@"{{\rtf1\ansi Batch document {i}}}");
            return path;
        }).ToArray();

        var results = await ConversionService.ConvertDocumentBatchAsync(sources, "pdf");
        Assert.Equal(3, results.Count);
        foreach (var source in sources)
        {
            var pdfPath = results[source].Path;
            Assert.True(File.Exists(pdfPath));
            using var pdf = PdfDocument.Open(pdfPath);
            Assert.Equal(1, pdf.NumberOfPages);
        }
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_QPDF")]
    public async Task ImagesToPdfPreservesJpegSizeAcceptsWebpAndDownsamplesOnCompress()
    {
        var jpg = Path.Combine(_folder, "photo.jpg");
        var webp = Path.Combine(_folder, "graphic.webp");
        using (var large = new MagickImage(MagickColors.SteelBlue, 2400, 1800))
        {
            large.AddNoise(NoiseType.Gaussian);
            large.Quality = 90;
            large.Write(jpg, MagickFormat.Jpeg);
        }
        using (var small = new MagickImage(MagickColors.Coral, 120, 90))
            small.Write(webp, MagickFormat.WebP);

        var jpgPdf = Path.Combine(_folder, "from-jpg.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.ImagesToPdf, [jpg], jpgPdf));
        // Direct JPEG embedding should stay close to the source JPEG size (nowhere near 10x PNG32 inflation).
        Assert.True(new FileInfo(jpgPdf).Length < new FileInfo(jpg).Length * 1.5,
            $"JPEG PDF bloated: {new FileInfo(jpgPdf).Length} vs source {new FileInfo(jpg).Length}");

        var webpPdf = Path.Combine(_folder, "from-webp.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.ImagesToPdf, [webp], webpPdf));
        Assert.Equal(1, await PdfOperationService.GetPageCountAsync(webpPdf));

        var compressed = Path.Combine(_folder, "compressed.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.CompressImages, [jpgPdf], compressed));
        Assert.True(new FileInfo(compressed).Length < new FileInfo(jpgPdf).Length * 0.6,
            $"Expected strong downsampling reduction: {new FileInfo(compressed).Length} vs {new FileInfo(jpgPdf).Length}");
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_QPDF")]
    public async Task SplitPagesAndCustomNumberFormatWorkWithProgress()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        for (var i = 1; i <= 5; i++)
            builder.AddPage(PageSize.A4).AddText($"Page body {i}", 12, new PdfPoint(50, 750), font);
        var source = Path.Combine(_folder, "five.pdf");
        File.WriteAllBytes(source, builder.Build());

        var progressValues = new List<double>();
        var progress = new Progress<double>(v => progressValues.Add(v));
        var splitDir = Path.Combine(_folder, "split5");
        var parts = await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.SplitPages, [source], splitDir), progress: progress);
        Assert.Equal(5, parts.Count);

        var numbered = Path.Combine(_folder, "numbered-of.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Number, [source], numbered, NumberFormat: "{0} / {1}"));
        using var pdf = PdfDocument.Open(numbered);
        Assert.Contains("1 / 5", pdf.GetPage(1).Text);
        Assert.Contains("5 / 5", pdf.GetPage(5).Text);
    }

    private static void RunTool(string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        using var p = Process.Start(info)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, err);
    }
}
