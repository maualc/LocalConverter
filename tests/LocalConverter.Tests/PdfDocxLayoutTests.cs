using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using ImageMagick;
using LocalConverter.Core;
using PDFtoImage;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace LocalConverter.Tests;

public sealed class PdfDocxLayoutTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LocalConverterLayoutTests",
        Guid.NewGuid().ToString("N"));

    public PdfDocxLayoutTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public async Task NumberedAndNestedBulletsBecomeEditableLists()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("1. Prepare", 12, new PdfPoint(54, 770), font);
        page.AddText("2. Review", 12, new PdfPoint(54, 745), font);
        page.AddText("- Outer item", 12, new PdfPoint(54, 700), font);
        page.AddText("- Nested item", 12, new PdfPoint(79, 675), font);
        page.AddText("- Another outer item", 12, new PdfPoint(54, 650), font);
        var source = SavePdf("lists.pdf", builder);

        var result = await ConversionService.ConvertAsync(source, "docx");
        SaveQa(source, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        var paragraphs = docx.MainDocumentPart!.Document!.Descendants<W.Paragraph>()
            .Where(paragraph => paragraph.ParagraphProperties?.NumberingProperties is not null).ToArray();
        Assert.Equal(5, paragraphs.Length);
        Assert.Equal(["Prepare", "Review", "Outer item", "Nested item", "Another outer item"],
            paragraphs.Select(paragraph => paragraph.InnerText).ToArray());
        Assert.Equal([2, 2, 1, 1, 1], paragraphs.Select(paragraph =>
            paragraph.ParagraphProperties!.NumberingProperties!.NumberingId!.Val!.Value).ToArray());
        Assert.Equal(1, paragraphs[3].ParagraphProperties!.NumberingProperties!.NumberingLevelReference!.Val!.Value);
        Assert.NotNull(docx.MainDocumentPart.NumberingDefinitionsPart?.Numbering);
    }

    [Fact]
    public async Task NumberedListsKeepInitialValueAndRestartAfterOrdinaryText()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("5. Fifth", 12, new PdfPoint(54, 770), font);
        page.AddText("6. Sixth", 12, new PdfPoint(54, 745), font);
        page.AddText("A paragraph", 12, new PdfPoint(54, 705), font);
        page.AddText("1. Restarted", 12, new PdfPoint(54, 665), font);
        var result = await ConversionService.ConvertAsync(SavePdf("restarts.pdf", builder), "docx");
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        var paragraphs = docx.MainDocumentPart!.Document!.Descendants<W.Paragraph>()
            .Where(p => p.ParagraphProperties?.NumberingProperties is not null).ToArray();
        Assert.Equal(3, paragraphs.Length);
        var ids = paragraphs.Select(p => p.ParagraphProperties!.NumberingProperties!.NumberingId!.Val!.Value).ToArray();
        Assert.Equal(ids[0], ids[1]);
        Assert.NotEqual(ids[1], ids[2]);
        var instances = docx.MainDocumentPart.NumberingDefinitionsPart!.Numbering!
            .Elements<W.NumberingInstance>().ToDictionary(item => item.NumberID!.Value);
        Assert.Equal(5, instances[ids[0]].Descendants<W.StartOverrideNumberingValue>().Single().Val!.Value);
        Assert.Equal(1, instances[ids[2]].Descendants<W.StartOverrideNumberingValue>().Single().Val!.Value);
    }

    [Fact]
    public async Task MixedColorBoldAndItalicRemainSeparateRuns()
    {
        var builder = new PdfDocumentBuilder();
        var normal = builder.AddStandard14Font(Standard14Font.Helvetica);
        var bold = builder.AddStandard14Font(Standard14Font.HelveticaBold);
        var italic = builder.AddStandard14Font(Standard14Font.HelveticaOblique);
        var page = builder.AddPage(PageSize.A4);
        page.SetTextAndFillColor(180, 20, 30);
        page.AddText("Red", 12, new PdfPoint(54, 760), normal);
        page.SetTextAndFillColor(0, 70, 160);
        page.AddText("Blue", 12, new PdfPoint(86, 760), bold);
        page.SetTextAndFillColor(0, 0, 0);
        page.AddText("Italic", 12, new PdfPoint(125, 760), italic);
        var source = SavePdf("mixed-runs.pdf", builder);

        var result = await ConversionService.ConvertAsync(source, "docx");
        SaveQa(source, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        var runs = docx.MainDocumentPart!.Document!.Descendants<W.Run>().ToArray();
        Assert.Contains(runs, run => run.InnerText == "Red" && run.RunProperties?.Color?.Val?.Value == "B4141E");
        Assert.Contains(runs, run => run.InnerText == "Red" && run.RunProperties?.RunFonts?.Ascii?.Value == "Arial"
            && run.RunProperties.FontSize?.Val?.Value == "24");
        Assert.Contains(runs, run => run.InnerText == "Blue" && run.RunProperties?.Bold is not null &&
                                     run.RunProperties.Color?.Val?.Value == "0046A0");
        Assert.Contains(runs, run => run.InnerText == "Italic" && run.RunProperties?.Italic is not null);
        Assert.Contains("Red Blue Italic", docx.MainDocumentPart.Document.InnerText);
    }

    [Fact]
    public async Task IllustrationBetweenTextAndSecondPageStaysInOrder()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var first = builder.AddPage(PageSize.A4);
        first.AddText("Before picture", 12, new PdfPoint(54, 770), font);
        using (var bitmap = new MagickImage(MagickColors.Red, 80, 50))
            first.AddPng(bitmap.ToByteArray(MagickFormat.Png), new PdfRectangle(54, 620, 174, 695));
        first.AddText("After picture", 12, new PdfPoint(54, 580), font);
        builder.AddPage(PageSize.A4).AddText("Second page", 12, new PdfPoint(54, 770), font);
        var source = SavePdf("image-and-pages.pdf", builder);

        var result = await ConversionService.ConvertAsync(source, "docx");
        SaveQa(source, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        var main = docx.MainDocumentPart!;
        Assert.Single(main.ImageParts);
        Assert.Single(main.Document!.Descendants<W.SectionProperties>());
        var elements = main.Document.Body!.ChildElements.ToArray();
        var before = Array.FindIndex(elements, element => element.InnerText.Contains("Before picture"));
        var image = Array.FindIndex(elements, element => element.Descendants<W.Drawing>().Any());
        var after = Array.FindIndex(elements, element => element.InnerText.Contains("After picture"));
        var second = Array.FindIndex(elements, element => element.InnerText.Contains("Second page"));
        Assert.True(before >= 0 && before < image && image < after && after < second);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LOCALCONVERTER_SOFFICE")))
        {
            var roundTrip = await ConversionService.ConvertAsync(result, "pdf");
            using var rendered = PdfDocument.Open(roundTrip);
            Assert.Equal(2, rendered.NumberOfPages);
            var picture = Assert.Single(rendered.GetPage(1).GetImages());
            Assert.InRange(picture.BoundingBox.Left, 45, 65);
            Assert.InRange(picture.BoundingBox.Top, 680, 710);
            Assert.InRange(picture.BoundingBox.Bottom, 600, 640);
        }
    }

    [Fact]
    public async Task ThreeByThreeColoredGridKeepsEveryCellExactlyOnce()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.SetStrokeColor(30, 60, 90);
        for (var row = 0; row < 3; row++)
        for (var column = 0; column < 3; column++)
        {
            var left = 54 + column * 120;
            var bottom = 690 - row * 36;
            page.SetTextAndFillColor((byte)(220 + row * 5), (byte)(230 + column * 5), 245);
            page.DrawRectangle(new PdfPoint(left, bottom), 120, 36, 1, true);
            page.SetTextAndFillColor(0, 0, 0);
            page.AddText($"R{row + 1}C{column + 1}", 11, new PdfPoint(left + 9, bottom + 13), font);
        }
        var source = SavePdf("grid.pdf", builder);

        var result = await ConversionService.ConvertAsync(source, "docx");
        SaveQa(source, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        var table = Assert.Single(docx.MainDocumentPart!.Document!.Descendants<W.Table>());
        var rows = table.Elements<W.TableRow>().ToArray();
        Assert.Equal(3, rows.Length);
        foreach (var row in rows) Assert.Equal(3, row.Elements<W.TableCell>().Count());
        for (var row = 0; row < 3; row++)
        for (var column = 0; column < 3; column++)
            Assert.Equal($"R{row + 1}C{column + 1}", rows[row].Elements<W.TableCell>().ElementAt(column).InnerText);
        Assert.Equal(9, table.Descendants<W.Shading>().Count());
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_TESSERACT", "LOCALCONVERTER_QPDF")]
    public async Task ScannedPageProducesEditableTextWithoutDuplicatingBackground()
    {
        if (!OperatingSystem.IsWindows()) throw Xunit.Sdk.SkipException.ForSkip("OCR requires Windows.");
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LOCALCONVERTER_TESSERACT")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LOCALCONVERTER_QPDF")))
            throw Xunit.Sdk.SkipException.ForSkip("Set the Tesseract and qpdf engine paths.");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Scanned heading", 22, new PdfPoint(54, 755), font);
        page.AddText("- Scanned item", 18, new PdfPoint(54, 700), font);
        var digital = SavePdf("before-scan.pdf", builder);
        var png = Path.Combine(_folder, "scan.png");
        using (var input = File.OpenRead(digital))
            Conversion.SavePng(png, input, page: 0, options: new RenderOptions(Dpi: 300));
        var scan = Path.Combine(_folder, "scan.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.ImagesToPdf, [png], scan));

        var result = await ConversionService.ConvertAsync(scan, "docx");
        SaveQa(scan, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        Assert.Contains("Scanned heading", docx.MainDocumentPart!.Document!.InnerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Scanned item", docx.MainDocumentPart.Document.InnerText, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(docx.MainDocumentPart.ImageParts);
    }

    [Fact]
    public async Task BlankPageBetweenTextPagesKeepsExplicitPageBoundaries()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(PageSize.A4).AddText("Before blank page", 12, new PdfPoint(54, 770), font);
        builder.AddPage(PageSize.A4);
        builder.AddPage(PageSize.A4).AddText("After blank page", 12, new PdfPoint(54, 770), font);
        var source = SavePdf("blank-middle-page.pdf", builder);

        var result = await ConversionService.ConvertAsync(source, "docx");
        SaveQa(source, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        var body = docx.MainDocumentPart!.Document!.Body!;
        Assert.Single(body.Descendants<W.SectionProperties>());
        Assert.Equal(2, body.Descendants<W.PageBreakBefore>().Count());
        Assert.Equal(1, body.InnerText.Split("Before blank page", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, body.InnerText.Split("After blank page", StringSplitOptions.None).Length - 1);
        Assert.True(body.ChildElements.ToList().FindIndex(element => element.InnerText.Contains("Before blank page")) <
                    body.ChildElements.ToList().FindIndex(element => element.InnerText.Contains("After blank page")));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task RotatedPagePreservesTextAndPageDimensions(int rotation)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.SetRotation(new PageRotationDegrees(rotation));
        page.AddText("Rotated page content", 14, new PdfPoint(54, 700), font);
        var source = SavePdf($"rotated-{rotation}-page.pdf", builder);
        using var pdf = PdfDocument.Open(source);
        var expected = pdf.GetPage(1);

        var result = await ConversionService.ConvertAsync(source, "docx");
        SaveQa(source, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        Assert.Contains("Rotated page content", docx.MainDocumentPart!.Document!.InnerText);
        var size = Assert.Single(docx.MainDocumentPart.Document.Descendants<W.PageSize>());
        Assert.InRange(Math.Abs((long)size.Width!.Value - (long)Math.Round(expected.Width * 20)), 0, 1);
        Assert.InRange(Math.Abs((long)size.Height!.Value - (long)Math.Round(expected.Height * 20)), 0, 1);
    }

    [Fact]
    public async Task SparseTableKeepsEmptyCellAndMultilineCell()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        for (var row = 0; row < 2; row++)
        for (var column = 0; column < 2; column++)
            page.DrawRectangle(new PdfPoint(54 + column * 150, 650 - row * 70), 150, 70, 1, false);
        page.AddText("Header A", 11, new PdfPoint(64, 695), font);
        page.AddText("Header B", 11, new PdfPoint(214, 695), font);
        page.AddText("Line one", 11, new PdfPoint(64, 625), font);
        page.AddText("Line two", 11, new PdfPoint(64, 600), font);
        var source = SavePdf("sparse-table.pdf", builder);

        var result = await ConversionService.ConvertAsync(source, "docx");
        SaveQa(source, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        var table = Assert.Single(docx.MainDocumentPart!.Document!.Descendants<W.Table>());
        var rows = table.Elements<W.TableRow>().ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal(["Header A", "Header B"], rows[0].Elements<W.TableCell>().Select(cell => cell.InnerText));
        var bottom = rows[1].Elements<W.TableCell>().ToArray();
        Assert.Equal(2, bottom.Length);
        Assert.Equal(["Line one", "Line two"], bottom[0].Elements<W.Paragraph>().Select(p => p.InnerText));
        Assert.Equal(string.Empty, bottom[1].InnerText);
    }

    [Fact]
    public async Task OversizedPageScalesToWordLimitWithoutLosingText()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(2000, 1000).AddText("Large format drawing", 24, new PdfPoint(100, 900), font);
        var source = SavePdf("oversized-page.pdf", builder);

        var result = await ConversionService.ConvertAsync(source, "docx");
        SaveQa(source, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        Assert.Contains("Large format drawing", docx.MainDocumentPart!.Document!.InnerText);
        var size = Assert.Single(docx.MainDocumentPart.Document.Descendants<W.PageSize>());
        Assert.Equal((uint)31680, size.Width!.Value);
        Assert.Equal((uint)15840, size.Height!.Value);
    }

    [Fact]
    public async Task DecorativeShapesDoNotDuplicateTextOrCreateTables()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.SetStrokeColor(20, 80, 160);
        page.DrawLine(new PdfPoint(54, 720), new PdfPoint(450, 720), 2);
        page.DrawCircle(new PdfPoint(80, 650), 18, 2, false);
        page.AddText("Caption beside decoration", 12, new PdfPoint(120, 645), font);
        var source = SavePdf("decorative-shapes.pdf", builder);

        var result = await ConversionService.ConvertAsync(source, "docx");
        SaveQa(source, result);
        using var docx = WordprocessingDocument.Open(result, false);
        AssertValid(docx);
        var body = docx.MainDocumentPart!.Document!.Body!;
        Assert.Equal("Caption beside decoration", body.InnerText);
        Assert.Empty(body.Descendants<W.Table>());
    }

    private string SavePdf(string name, PdfDocumentBuilder builder)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, builder.Build());
        return path;
    }

    private static void AssertValid(WordprocessingDocument docx)
    {
        var errors = new OpenXmlValidator().Validate(docx).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine,
            errors.Select(error => $"{error.Path?.XPath}: {error.Description}")));
    }

    private static void SaveQa(string source, string result)
    {
        var folder = Environment.GetEnvironmentVariable("LOCALCONVERTER_LAYOUT_QA_DIR");
        if (string.IsNullOrWhiteSpace(folder)) return;
        Directory.CreateDirectory(folder);
        File.Copy(source, Path.Combine(folder, "source-" + Path.GetFileName(source)), true);
        File.Copy(result, Path.Combine(folder, Path.GetFileNameWithoutExtension(source) + ".docx"), true);
    }
}
