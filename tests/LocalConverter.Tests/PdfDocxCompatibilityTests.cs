using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using LocalConverter.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace LocalConverter.Tests;

public sealed class PdfDocxCompatibilityTests
{
    [EngineTheory("LOCALCONVERTER_SOFFICE")]
    [InlineData(1, false, PdfDocxMode.Visual)]
    [InlineData(2, false, PdfDocxMode.Visual)]
    [InlineData(7, false, PdfDocxMode.Visual)]
    [InlineData(7, true, PdfDocxMode.Visual)]
    [InlineData(7, false, PdfDocxMode.Editable)]
    [InlineData(7, true, PdfDocxMode.Editable)]
    [Trait("Category", "Integration")]
    public async Task PageBoundariesSurviveOfficeRoundTrip(int pages, bool mixedSizes, PdfDocxMode mode)
    {
        var folder = Path.Combine(Path.GetTempPath(), "lc-pages-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var builder = new PdfDocumentBuilder();
            var font = builder.AddStandard14Font(Standard14Font.Helvetica);
            for (var index = 0; index < pages; index++)
            {
                var page = builder.AddPage(mixedSizes && index % 2 == 1 ? PageSize.A5 : PageSize.A4);
                if (index != 1) page.AddText("Page " + (index + 1), 12, new PdfPoint(50, 350), font);
            }
            var source = Path.Combine(folder, "pages.pdf");
            File.WriteAllBytes(source, builder.Build());
            var converted = await ConversionService.ConvertAsync(source, "docx", pdfDocxMode: mode);
            var reopened = await ConversionService.ConvertAsync(converted, "pdf");
            using var rendered = UglyToad.PdfPig.PdfDocument.Open(reopened);
            Assert.Equal(pages, rendered.NumberOfPages);
            for (var index = 0; index < pages; index++)
            {
                var page = rendered.GetPage(index + 1);
                Assert.InRange(page.Width, mixedSizes && index % 2 == 1 ? 418 : 594,
                    mixedSizes && index % 2 == 1 ? 421 : 597);
                if (mode == PdfDocxMode.Editable)
                    Assert.Equal(index == 1 ? "" : "Page" + (index + 1),
                        string.Concat(page.Letters.Select(letter => letter.Value)).Replace(" ", ""));
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task LegacyVisualDoesNotPutFullPageImagesInTheTextFlow()
    {
        var folder = Path.Combine(Path.GetTempPath(), "lc-pagination-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var builder = new PdfDocumentBuilder();
            var font = builder.AddStandard14Font(Standard14Font.Helvetica);
            builder.AddPage(PageSize.A4).AddText("First", 12, new PdfPoint(50, 700), font);
            builder.AddPage(PageSize.A4).AddText("Second", 12, new PdfPoint(50, 700), font);
            var source = Path.Combine(folder, "two.pdf");
            File.WriteAllBytes(source, builder.Build());
            var result = await ConversionService.ConvertAsync(source, "docx", pdfDocxMode: PdfDocxMode.Visual);
            using var docx = WordprocessingDocument.Open(result, false);
            Assert.Empty(docx.MainDocumentPart!.Document!.Descendants<DW.Inline>());
            Assert.Equal(2, docx.MainDocumentPart.Document.Descendants<DW.Anchor>().Count());
            Assert.Single(docx.MainDocumentPart.Document.Descendants<W.SectionProperties>());
            Assert.Single(docx.MainDocumentPart.Document.Descendants<W.PageBreakBefore>());
            Assert.Empty(new OpenXmlValidator().Validate(docx));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void DrawingMlProbeHasDistinctPageOffsetsAndEditableText()
    {
        using var stream = new MemoryStream();
        using var docx = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document);
        var main = docx.AddMainDocumentPart();
        var paragraph = new W.Paragraph();
        main.Document = new W.Document(new W.Body(paragraph));
        for (uint index = 1; index <= 3; index++)
            paragraph.Append(new W.Run(DocxDrawing.PositionedText(
                new W.TextBoxContent(new W.Paragraph(new W.Run(new W.Text("Editable " + index)))),
                40 * index, 150 * index, 200, 60, index)));
        var anchors = main.Document.Descendants<DW.Anchor>().ToArray();
        Assert.Equal(3, anchors.Select(anchor => anchor.VerticalPosition!.PositionOffset!.Text).Distinct().Count());
        Assert.All(anchors, anchor => Assert.False(anchor.Locked!.Value));
        Assert.Equal(3, main.Document.Descendants<W.TextBoxContent>().Count());
        Assert.DoesNotContain(main.Document.Descendants(), element => element.NamespaceUri == "urn:schemas-microsoft-com:vml");
        Assert.Empty(new OpenXmlValidator(FileFormatVersions.Office2010).Validate(docx));
    }
}
