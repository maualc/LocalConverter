using ImageMagick;
using LocalConverter.Core;
using System.IO.Compression;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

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

        var result = await ConversionService.ConvertAsync(source, ImageOutput.Jpg);

        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.EndsWith(".jpg", result);
        using var output = new MagickImage(result);
        var pixel = output.GetPixels().GetPixel(1, 1).ToColor();
        Assert.NotNull(pixel);
        Assert.True(pixel.R > 240 && pixel.G > 240 && pixel.B > 240);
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

    [Fact]
    public async Task RtfToPdfUsesPrivateEngineWhenProvided()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LOCALCONVERTER_SOFFICE"))) return;
        var source = Path.Combine(_folder, "a document.rtf");
        File.WriteAllText(source, @"{\rtf1\ansi LocalConverter test}");
        var original = File.ReadAllBytes(source);
        var result = await ConversionService.ConvertAsync(source, "pdf");
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(result), 0, 4));
    }

    [Fact]
    public async Task DocxToPdfUsesPrivateEngineWhenProvided()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LOCALCONVERTER_SOFFICE"))) return;
        var source = Path.Combine(_folder, "document.docx");
        using (var file = File.Create(source))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            Write(zip, "[Content_Types].xml", """<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
            Write(zip, "_rels/.rels", """<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
            Write(zip, "word/document.xml", """<?xml version="1.0"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>LocalConverter test</w:t></w:r></w:p></w:body></w:document>""");
        }
        var original = File.ReadAllBytes(source);

        var result = await ConversionService.ConvertAsync(source, "pdf");

        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(result), 0, 4));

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
        var txt = await ConversionService.ConvertAsync(source, "txt");
        Assert.Contains("First page", File.ReadAllText(txt));
        Assert.Contains("Second page", File.ReadAllText(txt));
        Assert.Equal(original, File.ReadAllBytes(source));

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LOCALCONVERTER_SOFFICE"))) return;
        var docx = await ConversionService.ConvertAsync(source, "docx");
        Assert.True(new FileInfo(docx).Length > 0);
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Fact]
    public async Task ScannedPdfWithoutTextIsRejected()
    {
        var source = CreatePdf(withText: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ConversionService.ConvertAsync(source, "txt"));
        Assert.False(File.Exists(Path.ChangeExtension(source, ".txt")));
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

    private static void Write(ZipArchive zip, string path, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path).Open());
        writer.Write(content);
    }
}
