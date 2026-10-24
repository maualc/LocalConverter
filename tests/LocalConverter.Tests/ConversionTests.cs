using ImageMagick;
using LocalConverter.Core;
using System.IO.Compression;
using System.Diagnostics;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Paragraph = DocumentFormat.OpenXml.Wordprocessing.Paragraph;
using Table = DocumentFormat.OpenXml.Wordprocessing.Table;
using TableCell = DocumentFormat.OpenXml.Wordprocessing.TableCell;
using Color = DocumentFormat.OpenXml.Wordprocessing.Color;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig;
using PDFtoImage;

namespace LocalConverter.Tests;

public sealed class ConversionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LocalConverterTests", Guid.NewGuid().ToString("N"));
    public ConversionTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task WebpToJpgPreservesOriginalAndUsesWhiteForTransparency()
    {
        var source = Path.Combine(_folder, "photo.webp");
        using (var image = new MagickImage(MagickColors.Transparent, 3, 3)) image.Write(source, MagickFormat.WebP);
        var original = File.ReadAllBytes(source);
        var progress = new ProgressRecorder();

        var result = await ConversionService.ConvertAsync(source, "jpg", progress: progress);

        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.EndsWith(".jpg", result);
        using var output = new MagickImage(result);
        var pixel = output.GetPixels().GetPixel(1, 1).ToColor();
        Assert.NotNull(pixel);
        Assert.True(pixel.R > 240 && pixel.G > 240 && pixel.B > 240);
        Assert.Contains(progress.Values, value => value > 0 && value < 1);
        Assert.Contains(1, progress.Values);
    }

    [Fact]
    public async Task ExistingDestinationGetsNumberedName()
    {
        var source = Path.Combine(_folder, "image.png");
        using (var image = new MagickImage(MagickColors.Red, 2, 2)) image.Write(source, MagickFormat.Png);
        File.WriteAllText(Path.Combine(_folder, "image.jpg"), "keep");

        var result = await ConversionService.ConvertAsync(source, ImageOutput.Jpg);

        Assert.Equal("image (1).jpg", Path.GetFileName(result));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(_folder, "image.jpg")));
    }

    [Fact]
    public async Task ConcurrentConversionsPublishDistinctOutputs()
    {
        var source = Path.Combine(_folder, "concurrent.png");
        using (var image = new MagickImage(MagickColors.Blue, 32, 32)) image.Write(source, MagickFormat.Png);
        var sourceBytes = File.ReadAllBytes(source);
        var outputs = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => ConversionService.ConvertAsync(source, "jpg")));
        Assert.Equal(8, outputs.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(outputs, output => Assert.True(new FileInfo(output).Length > 0));
        Assert.Equal(sourceBytes, File.ReadAllBytes(source));
    }

    [Fact]
    public async Task AnimatedWebpIsRejectedWithoutOutput()
    {
        var source = Path.Combine(_folder, "anim.webp");
        using (var frames = new MagickImageCollection())
        {
            frames.Add(new MagickImage(MagickColors.Red, 2, 2));
            frames.Add(new MagickImage(MagickColors.Blue, 2, 2));
            frames.Write(source, MagickFormat.WebP);
        }

        await Assert.ThrowsAsync<NotSupportedException>(() => ConversionService.ConvertAsync(source, ImageOutput.Png));
        Assert.False(File.Exists(Path.Combine(_folder, "anim.png")));
    }

    [Fact]
    public async Task BmpAndStaticGifUseCatalogRoutes()
    {
        var bmp = Path.Combine(_folder, "bitmap.bmp");
        var gif = Path.Combine(_folder, "still.gif");
        using (var image = new MagickImage(MagickColors.Blue, 3, 3))
        {
            image.Write(bmp, MagickFormat.Bmp);
            image.Write(gif, MagickFormat.Gif);
        }

        Assert.True(ConversionCatalog.CanConvert(bmp, "png"));
        Assert.False(ConversionCatalog.CanConvert(bmp, "bmp"));
        Assert.True(ConversionCatalog.CanConvert(gif, "bmp"));
        var png = await ConversionService.ConvertAsync(bmp, "png");
        var result = await ConversionService.ConvertAsync(gif, "bmp");
        using var pngImage = new MagickImage(png);
        using var bmpImage = new MagickImage(result);
        Assert.Equal(MagickFormat.Png, pngImage.Format);
        Assert.Equal(MagickFormat.Bmp, bmpImage.Format);
    }

    [Fact]
    public async Task AnimatedGifIsRejectedWithoutOutput()
    {
        var source = Path.Combine(_folder, "animated.gif");
        using (var frames = new MagickImageCollection())
        {
            frames.Add(new MagickImage(MagickColors.Red, 2, 2));
            frames.Add(new MagickImage(MagickColors.Blue, 2, 2));
            frames.Write(source, MagickFormat.Gif);
        }
        await Assert.ThrowsAsync<NotSupportedException>(() => ConversionService.ConvertAsync(source, "png"));
        Assert.False(File.Exists(Path.Combine(_folder, "animated.png")));
    }

    [Fact]
    public async Task AvifAndTiffRoundTripThroughConverter()
    {
        foreach (var format in new[] { MagickFormat.Avif, MagickFormat.Tiff })
        {
            var path = Path.Combine(_folder, "probe." + format.ToString().ToLowerInvariant());
            using (var source = new MagickImage(MagickColors.Red, 4, 4)) source.Write(path, format);
            var outputPath = await ConversionService.ConvertAsync(path, "png");
            using var output = new MagickImage(outputPath);
            Assert.Equal(MagickFormat.Png, output.Format);
        }
        var png = Path.Combine(_folder, "plain.png");
        using (var source = new MagickImage(MagickColors.Red, 4, 4)) source.Write(png, MagickFormat.Png);
        foreach (var target in new[] { "avif", "tiff" })
        {
            var outputPath = await ConversionService.ConvertAsync(png, target);
            using var output = new MagickImage(outputPath);
            Assert.Equal(target == "avif" ? MagickFormat.Avif : MagickFormat.Tiff, output.Format);
        }
    }

    [Fact]
    public async Task HighDepthPngAndTiffRemainHighDepthUnlessRequestedOtherwise()
    {
        var source = Path.Combine(_folder, "high-depth.png");
        using (var image = new MagickImage(new MagickColor(5001, 20003, 40007), 3, 3))
        {
            image.Depth = 16;
            image.Write(source, MagickFormat.Png);
        }
        var tiff = await ConversionService.ConvertAsync(source, "tiff");
        using (var output = new MagickImage(tiff)) Assert.Equal(16u, output.Depth);
        var lowDepth = await ConversionService.ConvertAsync(source, "tiff",
            imageOptions: new ImageConversionOptions(PreserveHighBitDepth: false));
        using (var output = new MagickImage(lowDepth)) Assert.Equal(8u, output.Depth);
        var reduced = await ConversionService.ConvertDetailedAsync(source, "jpg");
        Assert.Contains(reduced.Warnings, warning => warning.Code == "IMAGE_PRECISION_REDUCED");
    }

    [Fact]
    public async Task ImageResolutionSurvivesConversionAndMetadataRemoval()
    {
        var source = Path.Combine(_folder, "resolution.png");
        using (var image = new MagickImage(MagickColors.Red, 32, 24))
        {
            image.Density = new Density(300, 300);
            image.Write(source, MagickFormat.Png);
        }
        var tiff = await ConversionService.ConvertAsync(source, "tiff",
            imageOptions: new ImageConversionOptions(KeepMetadata: false));
        using var original = new MagickImage(source);
        using var result = new MagickImage(tiff);
        Assert.InRange(result.Density!.X, original.Density!.X - 0.1, original.Density.X + 0.1);
        Assert.InRange(result.Density.Y, original.Density.Y - 0.1, original.Density.Y + 0.1);
    }

    [Fact]
    public async Task ImageOrientationIsAppliedOnce()
    {
        var source = Path.Combine(_folder, "oriented.tiff");
        using (var image = new MagickImage(MagickColors.Red, 2, 3))
        {
            image.Orientation = ImageMagick.Orientation.RightTop;
            image.Write(source, MagickFormat.Tiff);
        }
        var output = await ConversionService.ConvertAsync(source, "png");
        using var result = new MagickImage(output);
        Assert.Equal((3u, 2u), (result.Width, result.Height));
        Assert.Equal(ImageMagick.Orientation.TopLeft, result.Orientation);
    }

    [Fact]
    public async Task WebpLosslessKeepsPixelValues()
    {
        var source = Path.Combine(_folder, "lossless.png");
        using (var image = new MagickImage(MagickColors.Red, 3, 3)) image.Write(source, MagickFormat.Png);
        var output = await ConversionService.ConvertAsync(source, "webp",
            imageOptions: new ImageConversionOptions(Lossless: true));
        using var imageResult = new MagickImage(output);
        Assert.Equal(65535, imageResult.GetPixels().GetPixel(1, 1).ToColor()!.R);
    }

    [Fact]
    public async Task AvifLosslessKeepsPixelValues()
    {
        var source = Path.Combine(_folder, "lossless-avif.png");
        using (var image = new MagickImage(new MagickColor(12336, 23387, 34438), 3, 3))
        {
            image.Depth = 8;
            image.Write(source, MagickFormat.Png);
        }
        var output = await ConversionService.ConvertAsync(source, "avif",
            imageOptions: new ImageConversionOptions(Lossless: true));
        using var before = new MagickImage(source);
        using var after = new MagickImage(output);
        var expected = before.GetPixels().GetPixel(1, 1).ToColor()!;
        var actual = after.GetPixels().GetPixel(1, 1).ToColor()!;
        Assert.Equal((expected.R, expected.G, expected.B), (actual.R, actual.G, actual.B));
    }

    [Fact]
    public async Task MultiPageTiffIsRejectedWithoutOutput()
    {
        var source = Path.Combine(_folder, "pages.tiff");
        using (var frames = new MagickImageCollection())
        {
            frames.Add(new MagickImage(MagickColors.Red, 2, 2));
            frames.Add(new MagickImage(MagickColors.Blue, 2, 2));
            frames.Write(source, MagickFormat.Tiff);
        }
        await Assert.ThrowsAsync<NotSupportedException>(() => ConversionService.ConvertAsync(source, "jpg"));
        Assert.False(File.Exists(Path.Combine(_folder, "pages.jpg")));
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_SOFFICE")]
    public async Task RtfToPdfUsesPrivateEngineWhenProvided()
    {
        RequireEngine("LOCALCONVERTER_SOFFICE");
        var source = Path.Combine(_folder, "a document.rtf");
        File.WriteAllText(source, @"{\rtf1\ansi LocalConverter test}");
        var original = File.ReadAllBytes(source);
        var result = await ConversionService.ConvertAsync(source, "pdf");
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(result), 0, 4));
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_SOFFICE")]
    public async Task DocxToPdfUsesPrivateEngineWhenProvided()
    {
        RequireEngine("LOCALCONVERTER_SOFFICE");
        var source = Path.Combine(_folder, "document.docx");
        using (var file = File.Create(source))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            Write(zip, "[Content_Types].xml", """<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
            Write(zip, "_rels/.rels", """<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
            Write(zip, "word/document.xml", """<?xml version="1.0"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>LocalConverter test</w:t></w:r></w:p></w:body></w:document>""");
        }
        var original = File.ReadAllBytes(source);
        var progress = new ProgressRecorder();

        var result = await ConversionService.ConvertAsync(source, "pdf", progress: progress);

        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(result), 0, 4));
        Assert.Contains(progress.Values, value => value > 0 && value < 1);
        Assert.Contains(1, progress.Values);

        foreach (var target in new[] { "txt", "odt", "rtf" })
        {
            var converted = await ConversionService.ConvertAsync(source, target);
            Assert.True(new FileInfo(converted).Length > 0);
            if (target == "txt") Assert.Contains("LocalConverter test", File.ReadAllText(converted));
        }
    }

    [Fact]
    public async Task PdfTextBecomesTxtAndEditableDocument()
    {
        var source = CreatePdf(withText: true);
        var original = File.ReadAllBytes(source);
        var progress = new ProgressRecorder();
        var txt = await ConversionService.ConvertAsync(source, "txt", progress: progress);
        Assert.Contains("First page", File.ReadAllText(txt));
        Assert.Contains("Second page", File.ReadAllText(txt));
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.Contains(progress.Values, value => value > 0 && value < 1);
        Assert.Contains(1, progress.Values);

        var docx = await ConversionService.ConvertAsync(source, "docx");
        Assert.True(new FileInfo(docx).Length > 0);
        Assert.Equal(original, File.ReadAllBytes(source));
        using var editable = WordprocessingDocument.Open(docx, false);
        Assert.Contains("First page", editable.MainDocumentPart!.Document!.InnerText);
        Assert.Contains("Second page", editable.MainDocumentPart.Document.InnerText);
        Assert.Empty(editable.MainDocumentPart.ImageParts);
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_SOFFICE")]
    public async Task PdfToOdtAndRtfRetainsAnIllustration()
    {
        RequireEngine("LOCALCONVERTER_SOFFICE");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Illustrated document", 12, new PdfPoint(54, 770), font);
        using (var picture = new MagickImage(MagickColors.Red, 64, 40))
            page.AddPng(picture.ToByteArray(MagickFormat.Png), new PdfRectangle(54, 650, 118, 690));
        var source = Path.Combine(_folder, "illustrated.pdf");
        File.WriteAllBytes(source, builder.Build());

        var odt = await ConversionService.ConvertAsync(source, "odt");
        using (var archive = ZipFile.OpenRead(odt))
        {
            Assert.Contains(archive.Entries, entry => entry.FullName.StartsWith("Pictures/", StringComparison.Ordinal));
            var content = archive.GetEntry("content.xml");
            Assert.NotNull(content);
            using var reader = new StreamReader(content.Open());
            var document = System.Xml.Linq.XDocument.Parse(await reader.ReadToEndAsync());
            Assert.Contains("Illustrated", document.Root!.Value);
            Assert.Contains("document", document.Root.Value);
        }
        var rtf = await ConversionService.ConvertAsync(source, "rtf");
        Assert.Contains("\\pict", File.ReadAllText(rtf));
        Assert.Contains("Illustrated", File.ReadAllText(rtf));
        Assert.Contains("document", File.ReadAllText(rtf));
    }

    [Fact]
    public async Task PdfEditableRebuildsListsTablesAndColor()
    {
        var source = Path.Combine(_folder, "layout-reference.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var boldFont = builder.AddStandard14Font(Standard14Font.HelveticaBold);
        var page = builder.AddPage(PageSize.A4);
        page.SetTextAndFillColor(0, 64, 160);
        page.AddText("Colored heading", 16, new PdfPoint(54, 770), font);
        page.SetTextAndFillColor(0, 0, 0);
        page.AddText("- First item", 12, new PdfPoint(65, 730), font);
        page.AddText("- Second item", 12, new PdfPoint(65, 705), font);
        page.AddText("Important", 12, new PdfPoint(54, 675), boldFont);
        page.SetStrokeColor(50, 80, 100);
        page.SetTextAndFillColor(230, 240, 250);
        page.DrawRectangle(new PdfPoint(50, 620), 160, 30, 1, true);
        page.DrawRectangle(new PdfPoint(210, 620), 160, 30, 1, true);
        page.DrawRectangle(new PdfPoint(50, 590), 160, 30, 1, true);
        page.DrawRectangle(new PdfPoint(210, 590), 160, 30, 1, true);
        page.SetTextAndFillColor(0, 0, 0);
        page.AddText("Alpha", 11, new PdfPoint(60, 630), font);
        page.AddText("Beta", 11, new PdfPoint(220, 630), font);
        page.AddText("Gamma", 11, new PdfPoint(60, 600), font);
        page.AddText("Delta", 11, new PdfPoint(220, 600), font);
        File.WriteAllBytes(source, builder.Build());

        var output = await ConversionService.ConvertAsync(source, "docx");
        var qaFolder = Environment.GetEnvironmentVariable("LOCALCONVERTER_LAYOUT_QA_DIR");
        if (!string.IsNullOrWhiteSpace(qaFolder))
        {
            Directory.CreateDirectory(qaFolder);
            File.Copy(source, Path.Combine(qaFolder, "source-layout-reference.pdf"), true);
            File.Copy(output, Path.Combine(qaFolder, "layout-reference.docx"), true);
        }
        using var docx = WordprocessingDocument.Open(output, false);
        var document = docx.MainDocumentPart!.Document!;
        var validationErrors = new OpenXmlValidator().Validate(docx).ToArray();
        Assert.True(validationErrors.Length == 0, string.Join(Environment.NewLine,
            validationErrors.Select(error => $"{error.Path?.XPath}: {error.Description}")));
        Assert.Contains("Colored heading", document.InnerText);
        Assert.True(document.Descendants<Paragraph>().Count(paragraph => paragraph.ParagraphProperties?.NumberingProperties is not null) >= 2);
        var table = Assert.Single(document.Descendants<Table>());
        Assert.Equal(4, table.Descendants<TableCell>().Count());
        Assert.Contains(document.Descendants<Color>(), color => color.Val?.Value == "0040A0");
        Assert.NotEmpty(document.Descendants<DocumentFormat.OpenXml.Wordprocessing.Bold>());
    }

    [Fact]
    public async Task PdfEditableKeepsCalloutFillAndColumnOrder()
    {
        var source = Path.Combine(_folder, "columns-and-callout.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Left top", 12, new PdfPoint(50, 750), font);
        page.AddText("Right top", 12, new PdfPoint(320, 750), font);
        page.AddText("Left bottom", 12, new PdfPoint(50, 700), font);
        page.AddText("Right bottom", 12, new PdfPoint(320, 700), font);
        page.SetStrokeColor(20, 90, 120);
        page.SetTextAndFillColor(235, 245, 250);
        page.DrawRectangle(new PdfPoint(50, 570), 250, 42, 1, true);
        page.SetTextAndFillColor(0, 0, 0);
        page.AddText("Callout text", 12, new PdfPoint(62, 588), font);
        page.SetTextAndFillColor(225, 235, 245);
        page.DrawRectangle(new PdfPoint(50, 470), 250, 70, 1, true);
        page.SetTextAndFillColor(0, 0, 0);
        page.AddText("First boxed line", 12, new PdfPoint(62, 515), font);
        page.AddText("Second boxed line", 12, new PdfPoint(62, 490), font);
        File.WriteAllBytes(source, builder.Build());

        var output = await ConversionService.ConvertAsync(source, "docx");
        var qaFolder = Environment.GetEnvironmentVariable("LOCALCONVERTER_LAYOUT_QA_DIR");
        if (!string.IsNullOrWhiteSpace(qaFolder))
        {
            Directory.CreateDirectory(qaFolder);
            File.Copy(source, Path.Combine(qaFolder, "source-columns-and-callout.pdf"), true);
            File.Copy(output, Path.Combine(qaFolder, "columns-and-callout.docx"), true);
        }
        using var docx = WordprocessingDocument.Open(output, false);
        Assert.Empty(new OpenXmlValidator().Validate(docx));
        var paragraphs = docx.MainDocumentPart!.Document!.Descendants<Paragraph>().ToList();
        var texts = paragraphs.Select(paragraph => paragraph.InnerText).ToList();
        Assert.Contains("Left top", texts);
        Assert.Contains("Left bottom", texts);
        Assert.Contains("Right top", texts);
        Assert.True(texts.IndexOf("Left top") < texts.IndexOf("Left bottom"));
        Assert.True(texts.IndexOf("Left bottom") < texts.IndexOf("Right top"));
        var boxes = docx.MainDocumentPart.Document.Descendants<Table>().ToArray();
        Assert.Equal(2, boxes.Length);
        var callout = Assert.Single(boxes, box => box.InnerText.Contains("Callout text"));
        Assert.Equal("EBF5FA", callout.Descendants<DocumentFormat.OpenXml.Wordprocessing.Shading>().Single().Fill?.Value);
        var multiLineBox = Assert.Single(boxes, box => box.InnerText.Contains("First boxed line"));
        Assert.Equal("E1EBF5", multiLineBox.Descendants<DocumentFormat.OpenXml.Wordprocessing.Shading>().Single().Fill?.Value);
        Assert.Contains("First boxed line", multiLineBox.InnerText);
        Assert.Contains("Second boxed line", multiLineBox.InnerText);
    }

    [Fact]
    public async Task PdfVisualDocxKeepsEachPageAsImage()
    {
        var source = CreatePdf(withText: true);
        var original = File.ReadAllBytes(source);
        var result = await ConversionService.ConvertAsync(source, "docx", pdfDocxMode: PdfDocxMode.Visual);

        Assert.Equal(original, File.ReadAllBytes(source));
        using var docx = WordprocessingDocument.Open(result, false);
        Assert.Equal(2, docx.MainDocumentPart!.ImageParts.Count());
        Assert.DoesNotContain("First page", docx.MainDocumentPart.Document!.InnerText);
        Assert.Single(docx.MainDocumentPart.Document.Descendants<DocumentFormat.OpenXml.Wordprocessing.SectionProperties>());
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LOCALCONVERTER_SOFFICE")))
        {
            var rendered = await ConversionService.ConvertAsync(result, "pdf");
            using var roundTrip = PdfDocument.Open(rendered);
            Assert.Equal(2, roundTrip.NumberOfPages);
        }
    }

    [Fact]
    public async Task ScannedPdfWithoutTextIsRejected()
    {
        var source = CreatePdf(withText: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ConversionService.ConvertAsync(source, "txt"));
        Assert.False(File.Exists(Path.ChangeExtension(source, ".txt")));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task DigitalPdfSkipsOcrWithoutCreatingAnIntermediate()
    {
        var source = CreatePdf(withText: true);
        var destination = Path.Combine(_folder, "unneeded-ocr.pdf");

        Assert.False(await PdfOcrService.CreateSearchableIfNeededAsync(source, destination));
        Assert.False(File.Exists(destination));
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_TESSERACT", "LOCALCONVERTER_QPDF")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task OcrMakesScannedPdfSearchableAndPreservesDigitalPages()
    {
        RequireEngine("LOCALCONVERTER_TESSERACT");
        RequireEngine("LOCALCONVERTER_QPDF");
        var digital = CreatePdf(withText: true);
        var image = Path.Combine(_folder, "scan.png");
        using (var input = File.OpenRead(digital))
            Conversion.SavePng(image, input, page: 0, options: new RenderOptions(Dpi: 300));
        var scanned = Path.Combine(_folder, "scanned.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.ImagesToPdf, [image], scanned));
        var original = File.ReadAllBytes(scanned);
        Assert.True(PdfOcrService.NeedsOcr(scanned));

        var mixed = Path.Combine(_folder, "mixed.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Merge, [digital, scanned], mixed));
        var searchable = Path.Combine(_folder, "mixed-searchable.pdf");
        Assert.True(await PdfOcrService.CreateSearchableIfNeededAsync(mixed, searchable));

        Assert.Equal(original, File.ReadAllBytes(scanned));
        using var pdf = PdfDocument.Open(searchable);
        Assert.Equal(3, pdf.NumberOfPages);
        Assert.Contains("First page", pdf.GetPage(1).Text);
        Assert.Contains("Second page", pdf.GetPage(2).Text);
        Assert.Contains("First page", pdf.GetPage(3).Text, StringComparison.OrdinalIgnoreCase);
        Assert.False(PdfOcrService.NeedsOcr(searchable));

        var docxPath = await ConversionService.ConvertAsync(scanned, "docx");
        using var editableDocx = WordprocessingDocument.Open(docxPath, false);
        Assert.Contains("First page", editableDocx.MainDocumentPart!.Document!.InnerText, StringComparison.OrdinalIgnoreCase);

        var cancelled = Path.Combine(_folder, "cancelled.pdf");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfOcrService.CreateSearchableAsync(scanned, cancelled, cancellation.Token));
        Assert.False(File.Exists(cancelled));
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_TESSERACT", "LOCALCONVERTER_QPDF")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task OcrRecognizesScannedTextOnPageWithNativePageNumber()
    {
        RequireEngine("LOCALCONVERTER_TESSERACT");
        RequireEngine("LOCALCONVERTER_QPDF");
        var digital = CreatePdf(withText: true);
        var scanImage = Path.Combine(_folder, "numbered-scan.png");
        using (var input = File.OpenRead(digital))
            Conversion.SavePng(scanImage, input, page: 0, options: new RenderOptions(Dpi: 300));
        var scan = Path.Combine(_folder, "numbered-scan.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.ImagesToPdf, [scanImage], scan));
        var mixed = Path.Combine(_folder, "scan-with-number.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Number, [scan], mixed));
        var searchable = Path.Combine(_folder, "searchable-numbered.pdf");

        Assert.True(await PdfOcrService.NeedsOcrAsync(mixed));
        await PdfOcrService.CreateSearchableAsync(mixed, searchable);

        using var before = PdfDocument.Open(mixed);
        using var after = PdfDocument.Open(searchable);
        Assert.Equal(before.GetPage(1).GetImages().Count(), after.GetPage(1).GetImages().Count());
        Assert.Contains("First page", after.GetPage(1).Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1", after.GetPage(1).Text);
        using (var originalFile = File.OpenRead(mixed))
        using (var searchableFile = File.OpenRead(searchable))
        using (var originalPages = Conversion.ToImages(originalFile, [0], leaveOpen: true,
                   options: new RenderOptions(Dpi: 72)).GetEnumerator())
        using (var searchablePages = Conversion.ToImages(searchableFile, [0], leaveOpen: true,
                   options: new RenderOptions(Dpi: 72)).GetEnumerator())
        {
            Assert.True(originalPages.MoveNext());
            Assert.True(searchablePages.MoveNext());
            using var originalBitmap = originalPages.Current;
            using var searchableBitmap = searchablePages.Current;
            Assert.Equal(originalBitmap.Pixels, searchableBitmap.Pixels);
        }

        var forced = Path.Combine(_folder, "forced-numbered.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Ocr, [mixed], forced,
            Ocr: new OcrOptions(OcrMode.Force)));
        using var forcedPdf = PdfDocument.Open(forced);
        Assert.Contains("First page", forcedPdf.GetPage(1).Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before.GetPage(1).GetImages().Count(), forcedPdf.GetPage(1).GetImages().Count());
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_FFMPEG")]
    public async Task Mp4ToMp3PreservesOriginalAndUsesNumberedName()
    {
        RequireEngine("LOCALCONVERTER_FFMPEG");
        var source = CreateMp4(withAudio: true, "video with spaces.mp4");
        var original = File.ReadAllBytes(source);
        var existing = Path.ChangeExtension(source, ".mp3");
        File.WriteAllText(existing, "keep");

        Assert.Equal(InputKind.Media, ConversionCatalog.Classify(source));
        Assert.True(ConversionCatalog.CanConvert(source, "mp3"));
        Assert.False(ConversionCatalog.CanConvert(source, "png"));
        var progress = new ProgressRecorder();
        var output = await ConversionService.ConvertAsync(source, "mp3", progress: progress);

        Assert.Equal("video with spaces (1).mp3", Path.GetFileName(output));
        Assert.Equal("keep", File.ReadAllText(existing));
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.True(new FileInfo(output).Length > 0);
        Assert.Contains(progress.Values, value => value > 0 && value <= 0.99);
        var probe = RunMediaTool(Path.Combine(Path.GetDirectoryName(Environment.GetEnvironmentVariable("LOCALCONVERTER_FFMPEG"))!, "ffprobe.exe"),
            "-v", "error", "-select_streams", "a:0", "-show_entries", "stream=codec_name", "-of", "csv=p=0", output);
        Assert.Contains("mp3", probe);
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_FFMPEG")]
    public async Task Mp4WithoutAudioAndDamagedMp4AreRejected()
    {
        RequireEngine("LOCALCONVERTER_FFMPEG");
        var silent = CreateMp4(withAudio: false, "silent.mp4");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ConversionService.ConvertAsync(silent, "mp3"));
        Assert.Equal(AppText.MediaNoAudio, error.Message);
        Assert.False(File.Exists(Path.ChangeExtension(silent, ".mp3")));

        var damaged = Path.Combine(_folder, "damaged.mp4");
        File.WriteAllBytes(damaged, [1, 2, 3]);
        error = await Assert.ThrowsAsync<InvalidOperationException>(() => ConversionService.ConvertAsync(damaged, "mp3"));
        Assert.Equal(AppText.MediaFailed, error.Message);
        Assert.False(File.Exists(Path.ChangeExtension(damaged, ".mp3")));
    }

    [Trait("Category", "Integration")]
    [EngineTheory("LOCALCONVERTER_FFMPEG")]
    [InlineData("avi", "pcm_s16le")]
    [InlineData("mov", "aac")]
    [InlineData("m4a", "aac")]
    [InlineData("mkv", "aac")]
    [InlineData("webm", "libopus")]
    [InlineData("wav", "pcm_s16le")]
    [InlineData("flac", "flac")]
    public async Task AdditionalMediaContainersConvertToMp3(string extension, string codec)
    {
        var ffmpeg = Environment.GetEnvironmentVariable("LOCALCONVERTER_FFMPEG");
        if (string.IsNullOrWhiteSpace(ffmpeg))
            throw Xunit.Sdk.SkipException.ForSkip("Set LOCALCONVERTER_FFMPEG to run this integration test.");
        var source = Path.Combine(_folder, "audio with spaces." + extension);
        RunMediaTool(ffmpeg, "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "sine=frequency=440:duration=1",
            "-c:a", codec, "-y", source);
        var original = File.ReadAllBytes(source);
        var progress = new ProgressRecorder();

        var output = await ConversionService.ConvertAsync(source, "mp3", progress: progress);

        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.True(new FileInfo(output).Length > 0);
        Assert.Contains(progress.Values, value => value > 0 && value < 1);
        Assert.Contains(1, progress.Values);
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_FFMPEG")]
    public async Task ExplorerBatchConvertsMp4WithoutOpeningWindow()
    {
        RequireEngine("LOCALCONVERTER_FFMPEG");
        var source = CreateMp4(withAudio: true, "batch.mp4");
        var selection = Path.Combine(_folder, "selection.json");
        File.WriteAllText(selection, JsonSerializer.Serialize(new[] { source }));

        var result = await ExplorerConversionService.ConvertAsync(selection, "mp3");

        Assert.Equal(1, result.Converted);
        Assert.Empty(result.Failures);
        Assert.True(File.Exists(Path.ChangeExtension(source, ".mp3")));
    }

    [Trait("Category", "Integration")]
    [EngineFact("LOCALCONVERTER_FFMPEG")]
    public async Task Mp4WithTwoAudioTracksProducesOneMp3Track()
    {
        var ffmpeg = Environment.GetEnvironmentVariable("LOCALCONVERTER_FFMPEG");
        if (string.IsNullOrWhiteSpace(ffmpeg))
            throw Xunit.Sdk.SkipException.ForSkip("Set LOCALCONVERTER_FFMPEG to run this integration test.");
        var source = Path.Combine(_folder, "two tracks.mp4");
        RunMediaTool(ffmpeg, "-hide_banner", "-loglevel", "error",
            "-f", "lavfi", "-i", "color=c=black:s=32x32:d=1",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=1",
            "-f", "lavfi", "-i", "sine=frequency=880:duration=1",
            "-map", "0:v:0", "-map", "1:a:0", "-map", "2:a:0",
            "-c:v", "mpeg4", "-c:a", "aac", "-shortest", "-y", source);
        var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");
        var sourceStreams = RunMediaTool(ffprobe, "-v", "error", "-select_streams", "a", "-show_entries", "stream=index", "-of", "csv=p=0", source);
        Assert.Equal(2, sourceStreams.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);

        var output = await ConversionService.ConvertAsync(source, "mp3");

        var outputStreams = RunMediaTool(ffprobe, "-v", "error", "-select_streams", "a", "-show_entries", "stream=index", "-of", "csv=p=0", output);
        Assert.Single(outputStreams.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    private string CreateMp4(bool withAudio, string name)
    {
        var source = Path.Combine(_folder, name);
        var ffmpeg = Environment.GetEnvironmentVariable("LOCALCONVERTER_FFMPEG")!;
        var arguments = new List<string> { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=32x32:d=1" };
        if (withAudio) arguments.AddRange(["-f", "lavfi", "-i", "sine=frequency=440:duration=1"]);
        arguments.AddRange(["-c:v", "mpeg4"]);
        if (withAudio) arguments.AddRange(["-c:a", "aac", "-shortest"]);
        arguments.AddRange(["-y", source]);
        RunMediaTool(ffmpeg, [.. arguments]);
        return source;
    }

    private static string RunMediaTool(string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var standardOutput = process.StandardOutput.ReadToEnd();
        var standardError = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, standardError);
        return standardOutput;
    }

    private sealed class ProgressRecorder : IProgress<double>
    {
        public List<double> Values { get; } = [];
        public void Report(double value) => Values.Add(value);
    }

    private string CreatePdf(bool withText)
    {
        var source = Path.Combine(_folder, withText ? "text.pdf" : "scan.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var first = builder.AddPage(PageSize.A4);
        if (withText) first.AddText("First page", 12, new PdfPoint(25, 700), font);
        var second = builder.AddPage(PageSize.A4);
        if (withText) second.AddText("Second page", 12, new PdfPoint(25, 700), font);
        File.WriteAllBytes(source, builder.Build());
        return source;
    }

    private static void RequireEngine(string variable)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
            throw Xunit.Sdk.SkipException.ForSkip($"Set {variable} to run this integration test.");
    }

    private static void Write(ZipArchive zip, string path, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path).Open());
        writer.Write(content);
    }
}
