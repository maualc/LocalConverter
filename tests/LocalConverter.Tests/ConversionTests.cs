using ImageMagick;
using LocalConverter.Core;
using System.IO.Compression;

namespace LocalConverter.Tests;

public sealed class ConversionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LocalConverterTests", Guid.NewGuid().ToString("N"));
    public ConversionTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task WebpToJpgPreservesOriginalAndUsesWhiteForTransparency()
    {
        var source = Path.Combine(_folder, "foto.webp");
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
        var source = Path.Combine(_folder, "imagen.png");
        using (var image = new MagickImage(MagickColors.Red, 2, 2)) image.Write(source, MagickFormat.Png);
        File.WriteAllText(Path.Combine(_folder, "imagen.jpg"), "keep");

        var result = await ConversionService.ConvertAsync(source, ImageOutput.Jpg);

        Assert.Equal("imagen (1).jpg", Path.GetFileName(result));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(_folder, "imagen.jpg")));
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
    public async Task DocxToPdfUsesPrivateEngineWhenProvided()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LOCALCONVERTER_SOFFICE"))) return;
        var source = Path.Combine(_folder, "documento.docx");
        using (var file = File.Create(source))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            Write(zip, "[Content_Types].xml", """<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
            Write(zip, "_rels/.rels", """<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
            Write(zip, "word/document.xml", """<?xml version="1.0"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Prueba LocalConverter</w:t></w:r></w:p></w:body></w:document>""");
        }
        var original = File.ReadAllBytes(source);

        var result = await ConversionService.ConvertAsync(source, ImageOutput.Jpg);

        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(result), 0, 4));
    }

    private static void Write(ZipArchive zip, string path, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path).Open());
        writer.Write(content);
    }
}
