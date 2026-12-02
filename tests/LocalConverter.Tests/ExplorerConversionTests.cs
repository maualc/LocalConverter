using System.Text.Json;
using ImageMagick;
using LocalConverter.Core;

namespace LocalConverter.Tests;

public sealed class ExplorerConversionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LocalConverterExplorerTests", Guid.NewGuid().ToString("N"));

    public ExplorerConversionTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("sample.bmp", "jpg")]
    [InlineData("sample.gif", "png")]
    [InlineData("sample.tif", "avif")]
    [InlineData("sample.tiff", "jpg")]
    [InlineData("sample.avif", "tiff")]
    [InlineData("sample.odt", "pdf")]
    [InlineData("sample.rtf", "pdf")]
    [InlineData("sample.doc", "pdf")]
    [InlineData("sample.pptx", "pdf")]
    [InlineData("sample.odp", "pdf")]
    [InlineData("sample.xlsx", "pdf")]
    [InlineData("sample.ods", "pdf")]
    [InlineData("sample.avi", "mp3")]
    [InlineData("sample.mov", "mp3")]
    [InlineData("sample.m4v", "mp3")]
    [InlineData("sample.mkv", "mp3")]
    [InlineData("sample.webm", "mp3")]
    [InlineData("sample.wmv", "mp3")]
    [InlineData("sample.m4a", "mp3")]
    [InlineData("sample.aac", "mp3")]
    [InlineData("sample.wav", "mp3")]
    [InlineData("sample.flac", "mp3")]
    [InlineData("sample.ogg", "mp3")]
    public void CatalogExposesNewRoutes(string path, string target)
    {
        Assert.True(ConversionCatalog.CanConvert(path, target));
        Assert.Contains(Path.GetExtension(path), ConversionCatalog.SupportedExtensions);
        Assert.Contains(target, ConversionCatalog.TargetsFor(path));
    }

    [Fact]
    public async Task ExcelOffersOnlyPdfAndRejectsDirectWordConversion()
    {
        var source = Path.Combine(_folder, "sample.xlsx");
        var selection = Path.Combine(_folder, "selection.json");
        File.WriteAllBytes(source, []);
        File.WriteAllText(selection, JsonSerializer.Serialize(new[] { source }));

        Assert.Equal("pdf", Assert.Single(ConversionCatalog.TargetsFor(source)));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            ConversionService.ConvertAsync(source, "docx", pdfDocxMode: PdfDocxMode.Editable));

        var result = await ExplorerConversionService.ConvertAsync(selection, "docx");
        Assert.Equal(0, result.Converted);
        Assert.Empty(result.OutputPaths);
        Assert.False(File.Exists(Path.ChangeExtension(source, ".docx")));
    }

    [Fact]
    public async Task ImageTargetConvertsOnlyApplicableFiles()
    {
        var imagePath = Path.Combine(_folder, "image.png");
        var documentPath = Path.Combine(_folder, "document.docx");
        var selectionPath = Path.Combine(_folder, "selection.json");
        using (var image = new MagickImage(MagickColors.Red, 2, 2)) image.Write(imagePath, MagickFormat.Png);
        File.WriteAllText(documentPath, "untouched");
        File.WriteAllText(selectionPath, JsonSerializer.Serialize(new[] { imagePath, imagePath, documentPath }));

        var result = await ExplorerConversionService.ConvertAsync(selectionPath, "jpg");

        Assert.Equal(1, result.Converted);
        Assert.Empty(result.Failures);
        Assert.True(File.Exists(Path.Combine(_folder, "image.jpg")));
        Assert.False(File.Exists(Path.Combine(_folder, "document.pdf")));
        Assert.Equal("untouched", File.ReadAllText(documentPath));
    }

    [Fact]
    public async Task InvalidImageIsReportedWithoutCreatingOutput()
    {
        var imagePath = Path.Combine(_folder, "broken.png");
        var selectionPath = Path.Combine(_folder, "selection.json");
        File.WriteAllText(imagePath, "not an image");
        File.WriteAllText(selectionPath, JsonSerializer.Serialize(new[] { imagePath }));

        var result = await ExplorerConversionService.ConvertAsync(selectionPath, "webp");

        Assert.Equal(0, result.Converted);
        Assert.Single(result.Failures);
        Assert.Equal("broken.png", result.Failures[0].FileName);
        Assert.False(File.Exists(Path.Combine(_folder, "broken.webp")));
    }
}
