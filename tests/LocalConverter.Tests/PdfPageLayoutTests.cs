using LocalConverter.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace LocalConverter.Tests;

public sealed class PdfPageLayoutTests
{
    [Fact]
    public async Task OversizedDesignedPageBoundsBackgroundPixelsAndWordPageSize()
    {
        var folder = Path.Combine(Path.GetTempPath(), "lc-large-design-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var builder = new PdfDocumentBuilder();
            var page = builder.AddPage(2000, 1000);
            for (var index = 0; index < 12; index++)
                page.DrawRectangle(new PdfPoint(50 + index * 140, 100), 100, 150, 0, true);
            var font = builder.AddStandard14Font(Standard14Font.Helvetica);
            page.AddText("Large designed page", 24, new PdfPoint(50, 900), font);
            var source = Path.Combine(folder, "large.pdf");
            File.WriteAllBytes(source, builder.Build());
            var result = await ConversionService.ConvertAsync(source, "docx");
            using var docx = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(result, false);
            var size = Assert.Single(docx.MainDocumentPart!.Document!.Descendants<DocumentFormat.OpenXml.Wordprocessing.PageSize>());
            Assert.Equal(31680U, size.Width!.Value);
            Assert.Equal(15840U, size.Height!.Value);
            using var image = Assert.Single(docx.MainDocumentPart.ImageParts).GetStream();
            using var bitmap = SkiaSharp.SKBitmap.Decode(image);
            Assert.InRange(bitmap.Width, 1, 4096);
            Assert.InRange(bitmap.Height, 1, 4096);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AlignedRowsBecomeOneTableButCardPairsDoNot()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        for (var row = 0; row < 4; row++)
        for (var column = 0; column < 4; column++)
            page.AddText($"R{row} C{column}", 9, new PdfPoint(50 + column * 120, 600 - row * 35), font);
        page.AddText("Left card", 14, new PdfPoint(50, 750), font);
        page.AddText("Right card", 14, new PdfPoint(330, 750), font);
        using var pdf = PdfDocument.Open(builder.Build());
        var tables = PdfPageLayout.Analyze(pdf.GetPage(1), CancellationToken.None).FindAlignedTables();
        var table = Assert.Single(tables);
        Assert.Equal(4, table.Rows.Count);
        Assert.All(table.Rows, row => Assert.Equal(4, row.Count));
        Assert.Equal("R3 C3", table.Rows[3][3].Text);
    }

    [Fact]
    public async Task DesignedPagesKeepEditableTextGraphicsAndAlignedTables()
    {
        var folder = Path.Combine(Path.GetTempPath(), "lc-design-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var builder = new PdfDocumentBuilder();
            var font = builder.AddStandard14Font(Standard14Font.Helvetica);
            for (var index = 0; index < 2; index++)
            {
                var page = builder.AddPage(PageSize.A4);
                page.SetTextAndFillColor(20, 100, 150);
                for (var shape = 0; shape < 12; shape++)
                    page.DrawRectangle(new PdfPoint(40 + shape % 3 * 170, 100 + shape / 3 * 150), 150, 120, 0, true);
                page.AddText("Designed page " + (index + 1), 24, new PdfPoint(50, 770), font);
                page.AddText("Second title line", 24, new PdfPoint(50, 740), font);
                for (var row = 0; row < 4; row++)
                for (var column = 0; column < 3; column++)
                    page.AddText($"Row{row} Col{column}", 9, new PdfPoint(50 + column * 170, 720 - row * 35), font);
            }
            var source = Path.Combine(folder, "design.pdf");
            File.WriteAllBytes(source, builder.Build());
            var result = await ConversionService.ConvertAsync(source, "docx");
            using var docx = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(result, false);
            var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(docx).ToArray();
            Assert.True(errors.Length == 0, string.Join("\n", errors.Select(error => error.Description)));
            var body = docx.MainDocumentPart!.Document!.Body!;
            Assert.Contains("Designed page 1", body.InnerText);
            Assert.Contains("Designed page 2", body.InnerText);
            Assert.Equal(4, body.Descendants<DocumentFormat.OpenXml.Wordprocessing.TextBoxContent>().Count());
            Assert.Equal(2, body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Break>().Count());
            Assert.Equal(2, docx.MainDocumentPart.ImageParts.Count());
            Assert.Equal(2, body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Table>().Count());
            foreach (var image in docx.MainDocumentPart.ImageParts)
            {
                using var stream = image.GetStream();
                using var bitmap = SkiaSharp.SKBitmap.Decode(stream);
                Assert.Contains(bitmap.Pixels, pixel => pixel.Alpha > 0 && pixel.Blue > pixel.Red);
                // The title sits above every colored shape: its original glyphs must not remain in the background.
                var ratio = bitmap.Width / 595.0;
                for (var y = (int)(55 * ratio); y < (int)(75 * ratio); y++)
                for (var x = (int)(50 * ratio); x < (int)(250 * ratio); x++)
                    Assert.Equal(SkiaSharp.SKColors.White, bitmap.GetPixel(x, y));
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void GraphicsLayerHidesTextInsideImportedFormsAndCleansItsWorkspace()
    {
        var folder = Path.Combine(Path.GetTempPath(), "lc-form-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var builder = new PdfDocumentBuilder();
            var font = builder.AddStandard14Font(Standard14Font.Helvetica);
            var originalPage = builder.AddPage(PageSize.A4);
            originalPage.AddText("Nested text", 24, new PdfPoint(50, 750), font);
            originalPage.SetTextAndFillColor(20, 100, 150);
            originalPage.DrawRectangle(new PdfPoint(50, 600), 100, 100, 0, true);
            var original = Path.Combine(folder, "original.pdf");
            File.WriteAllBytes(original, builder.Build());
            var source = Path.Combine(folder, "form.pdf");
            using (var pdf = new PdfSharp.Pdf.PdfDocument())
            {
                var page = pdf.AddPage();
                using var form = PdfSharp.Drawing.XPdfForm.FromFile(original);
                using (var graphics = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
                    graphics.DrawImage(form, 0, 0);
                pdf.Save(source);
            }
            using (var pdf = PdfDocument.Open(source)) Assert.Contains("Nested", pdf.GetPage(1).Text);
            string graphicsPath;
            using (var graphics = PdfGraphicsDocument.Create(source, CancellationToken.None))
            {
                graphicsPath = graphics.Path;
                using (var hidden = PdfDocument.Open(graphicsPath))
                    Assert.False(PdfPageLayout.CanPosition(hidden.GetPage(1)));
                using var pages = PdfPageRenderer.Render(graphicsPath, [0], 72).GetEnumerator();
                Assert.True(pages.MoveNext());
                using var bitmap = pages.Current;
                Assert.Contains(bitmap.Pixels, pixel => pixel.Blue > pixel.Red + 50);
                Assert.DoesNotContain(bitmap.Pixels.Skip(bitmap.Width * 65).Take(bitmap.Width * 45),
                    pixel => pixel.Red < 50 && pixel.Green < 50 && pixel.Blue < 50);
            }
            Assert.False(File.Exists(graphicsPath));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void ReadingOrderCompletesEachCardBeforeMovingToTheNext()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.DrawRectangle(new PdfPoint(40, 600), 220, 160, 0, true);
        page.DrawRectangle(new PdfPoint(300, 600), 220, 160, 0, true);
        page.AddText("Left heading", 14, new PdfPoint(50, 730), font);
        page.AddText("Right heading", 14, new PdfPoint(310, 730), font);
        page.AddText("Left body", 10, new PdfPoint(50, 700), font);
        page.AddText("Right body", 10, new PdfPoint(310, 700), font);
        using var pdf = PdfDocument.Open(builder.Build());
        var layout = PdfPageLayout.Analyze(pdf.GetPage(1), CancellationToken.None);
        Assert.Equal(["Left heading", "Left body", "Right heading", "Right body"],
            layout.ReadingLines().Select(line => line.Text));
    }

    [Fact]
    public void GeometricSpacesAndSeparateColumnsSurviveAnalysis()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Hello", 12, new PdfPoint(50, 700), font);
        page.AddText("world", 12, new PdfPoint(82, 700), font);
        page.AddText("Right column", 12, new PdfPoint(330, 700), font);
        using var pdf = PdfDocument.Open(builder.Build());
        var layout = PdfPageLayout.Analyze(pdf.GetPage(1), CancellationToken.None);

        Assert.Equal(["Hello world", "Right column"], layout.Lines.Select(line => line.Text));
        Assert.True(layout.Lines[1].Left > 300);
        Assert.False(PdfPageLayout.NeedsPositionedLayout(pdf.GetPage(1)));
    }
}

