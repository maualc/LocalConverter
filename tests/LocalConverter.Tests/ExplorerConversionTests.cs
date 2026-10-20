using System.Text.Json;
using ImageMagick;
using LocalConverter.Core;

namespace LocalConverter.Tests;

public sealed class ExplorerConversionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LocalConverterExplorerTests", Guid.NewGuid().ToString("N"));

    public ExplorerConversionTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, recursive: true);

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
