using LocalConverter.Core;
using ImageMagick;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace LocalConverter.Tests;

[Trait("Category", "Integration")]
public sealed class PdfOperationTests : IDisposable
{
    [EngineTheory("LOCALCONVERTER_QPDF")]
    [InlineData(0, true)]
    [InlineData(3, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public void QpdfWarningExitDoesNotCountAsFailure(int exitCode, bool expected) =>
        Assert.Equal(expected, QpdfTool.IsSuccessfulExitCode(exitCode));

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LocalConverterPdfTests", Guid.NewGuid().ToString("N"));
    private readonly string? _originalQpdf = Environment.GetEnvironmentVariable("LOCALCONVERTER_QPDF");

    public PdfOperationTests()
    {
        Directory.CreateDirectory(_folder);
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var bundled = Path.Combine(root, "artifacts", "stage", "engine", "qpdf", "bin", "qpdf.exe");
        var qpdf = !string.IsNullOrWhiteSpace(_originalQpdf) ? _originalQpdf : bundled;
        if (!File.Exists(qpdf)) throw new FileNotFoundException("Run scripts/prepare-pdf-engine.ps1 before PDF tests.", qpdf);
        Environment.SetEnvironmentVariable("LOCALCONVERTER_QPDF", qpdf);
    }

    [EngineFact("LOCALCONVERTER_QPDF")]
    public void PageRangesValidateBoundsAndKeepOrder()
    {
        Assert.Equal([3, 1, 2, 5], PdfPageSelection.Parse("3,1-2,5,1", 5));
        Assert.Throws<ArgumentException>(() => PdfPageSelection.Parse("1,6", 5));
        Assert.Throws<ArgumentException>(() => PdfPageSelection.Parse("3-1", 5));
        Assert.Throws<ArgumentException>(() => PdfPageSelection.Parse("", 5));
        Assert.Equal("1,3,5-8", PdfPageSelection.Format([8, 1, 7, 3, 5, 6, 5]));
        Assert.Equal("3,1-2,6-8,5", PdfPageSelection.ToQpdfRange([3, 1, 2, 6, 7, 8, 5]));
        Assert.Equal(10_000, PdfPageSelection.Parse("1-10000", 10_000).Count);
        Assert.Empty(PdfPageSelection.Format([]));
    }

    [EngineFact("LOCALCONVERTER_QPDF")]
    public async Task OrganizePagesAndKeepSource()
    {
        var source = CreatePdf("source.pdf", "One", "Two", "Three");
        await PdfOperationService.ValidatePageCountAsync(source, 3);
        await Assert.ThrowsAsync<InvalidDataException>(() => PdfOperationService.ValidatePageCountAsync(source, 2));
        var original = File.ReadAllBytes(source);
        var extracted = Path.Combine(_folder, "extracted.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Extract, [source], extracted, [3, 1]));
        Assert.Equal(["Three", "One"], PageTexts(extracted));

        var deleted = Path.Combine(_folder, "deleted.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Delete, [source], deleted, [2]));
        Assert.Equal(["One", "Three"], PageTexts(deleted));

        var reordered = Path.Combine(_folder, "reordered.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Reorder, [source], reordered, [3, 1, 2]));
        Assert.Equal(["Three", "One", "Two"], PageTexts(reordered));
        await Assert.ThrowsAsync<ArgumentException>(() => PdfOperationService.ExecuteAsync(
            new PdfJob(PdfAction.Reorder, [source], Path.Combine(_folder, "incomplete-order.pdf"), [3, 1])));
        await Assert.ThrowsAsync<ArgumentException>(() => PdfOperationService.ExecuteAsync(
            new PdfJob(PdfAction.Merge, [source, source], Path.Combine(_folder, "missing-password.pdf"), InputPasswords: [null])));

        var splitFolder = Path.Combine(_folder, "split");
        var parts = await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.SplitRanges, [source], splitFolder,
            Groups: [[1, 2], [3]]));
        Assert.Equal(2, parts.Count);
        Assert.Equal(["One", "Two"], PageTexts(parts[0]));
        Assert.Equal(["Three"], PageTexts(parts[1]));
        var repeated = await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.SplitRanges, [source], splitFolder,
            Groups: [[1, 2], [3]]));
        Assert.All(repeated, path => Assert.Contains("(1)", path));

        var byPage = await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.SplitPages, [source], Path.Combine(_folder, "by-page")));
        Assert.Equal(3, byPage.Count);
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [EngineFact("LOCALCONVERTER_QPDF")]
    public async Task MergeAndPasswordProtection()
    {
        var first = CreatePdf("first.pdf", "First");
        var second = CreatePdf("second.pdf", "Second");
        var merged = Path.Combine(_folder, "merged.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Merge, [second, first], merged));
        Assert.Equal(["Second", "First"], PageTexts(merged));

        var protectedPath = Path.Combine(_folder, "protected.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Protect, [merged], protectedPath, NewPassword: "test-password"));
        Assert.Equal(2, await PdfOperationService.GetPageCountAsync(protectedPath, "test-password"));
        var preview = Path.Combine(_folder, "protected-preview.png");
        await PdfOperationService.RenderPreviewAsync(protectedPath, 1, preview, "test-password");
        Assert.True(new FileInfo(preview).Length > 100);
        var extractedProtected = Path.Combine(_folder, "protected-extract.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Extract, [protectedPath], extractedProtected, [1], Password: "test-password"));
        Assert.Equal(1, await PdfOperationService.GetPageCountAsync(extractedProtected, "test-password"));
        var protectedMerge = Path.Combine(_folder, "protected-merge.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Merge, [protectedPath, first], protectedMerge,
            InputPasswords: ["test-password", null]));
        Assert.Equal(3, await PdfOperationService.GetPageCountAsync(protectedMerge, "test-password"));
        var unlocked = Path.Combine(_folder, "unlocked.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Unlock, [protectedPath], unlocked, Password: "test-password"));
        Assert.Equal(["Second", "First"], PageTexts(unlocked));

        var unicodeProtected = Path.Combine(_folder, "unicode.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Protect, [first], unicodeProtected, NewPassword: "señal-漢字"));
        Assert.Equal(1, await PdfOperationService.GetPageCountAsync(unicodeProtected, "señal-漢字"));
    }

    [EngineFact("LOCALCONVERTER_QPDF")]
    public async Task InvalidDeleteDoesNotCreateOutput()
    {
        var source = CreatePdf("single.pdf", "Only");
        var output = Path.Combine(_folder, "invalid.pdf");
        await Assert.ThrowsAsync<ArgumentException>(() => PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Delete, [source], output, [1])));
        Assert.False(File.Exists(output));
        var unavailable = Path.Combine(_folder, "missing-folder", "output.pdf");
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => PdfOperationService.ExecuteAsync(
            new PdfJob(PdfAction.Extract, [source], unavailable, [1])));
        Assert.False(File.Exists(unavailable));
    }

    [EngineFact("LOCALCONVERTER_QPDF")]
    public async Task PageRenderingAndContentEdits()
    {
        var source = CreatePdf("visual.pdf", "Visible", "Second");
        var imageFolder = Path.Combine(_folder, "pages");
        var images = await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.PdfToPng, [source], imageFolder, [1]));
        Assert.Single(images);
        Assert.True(new FileInfo(images[0]).Length > 100);
        var jpgs = await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.PdfToJpg, [source], imageFolder, [2]));
        Assert.Single(jpgs);
        Assert.True(new FileInfo(jpgs[0]).Length > 100);

        var numbered = Path.Combine(_folder, "numbered.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Number, [source], numbered));
        Assert.Equal(2, PageTexts(numbered).Length);

        var watermark = Path.Combine(_folder, "watermark.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Watermark, [source], watermark, Text: "COPY"));
        Assert.Contains("COPY", string.Join(' ', PageTexts(watermark)));

        var cropped = Path.Combine(_folder, "cropped.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Crop, [source], cropped, CropPoints: 18));
        Assert.Equal(2, PageTexts(cropped).Length);
    }

    [EngineFact("LOCALCONVERTER_QPDF")]
    public void BatchedRendererKeepsRequestedOrder()
    {
        var source = CreatePdf("batch.pdf", "First", "Second", "Third");
        using var pages = PdfPageRenderer.Render(source, [2, 0], 72).GetEnumerator();
        Assert.True(pages.MoveNext());
        using var third = pages.Current;
        using var expectedThirdPages = PdfPageRenderer.Render(source, [2], 72).GetEnumerator();
        Assert.True(expectedThirdPages.MoveNext());
        using var expectedThird = expectedThirdPages.Current;
        Assert.Equal(expectedThird.Pixels, third.Pixels);
        Assert.True(pages.MoveNext());
        using var first = pages.Current;
        using var expectedFirstPages = PdfPageRenderer.Render(source, [0], 72).GetEnumerator();
        Assert.True(expectedFirstPages.MoveNext());
        using var expectedFirst = expectedFirstPages.Current;
        Assert.Equal(expectedFirst.Pixels, first.Pixels);
        Assert.False(pages.MoveNext());
    }

    [EngineFact("LOCALCONVERTER_QPDF")]
    public async Task ImagesCreatePdfAndRotatePages()
    {
        var png = Path.Combine(_folder, "picture.png");
        using (var image = new MagickImage(MagickColors.Red, 100, 80)) image.Write(png);
        var pdf = Path.Combine(_folder, "image.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.ImagesToPdf, [png], pdf));
        Assert.Single(PageTexts(pdf));
        var rotated = Path.Combine(_folder, "rotated.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Rotate, [pdf], rotated, Rotation: 90));
        Assert.Single(PageTexts(rotated));
    }

    [EngineFact("LOCALCONVERTER_QPDF")]
    public async Task CompressionAndFailedPasswordLeaveNoPartialResult()
    {
        var source = CreatePdf("compress.pdf", "First", "Second", "Third");
        var original = File.ReadAllBytes(source);
        foreach (var action in new[] { PdfAction.CompressLossless, PdfAction.CompressImages })
        {
            var output = Path.Combine(_folder, action + ".pdf");
            try
            {
                await PdfOperationService.ExecuteAsync(new PdfJob(action, [source], output));
                Assert.True(new FileInfo(output).Length < original.Length);
            }
            catch (InvalidOperationException)
            {
                Assert.False(File.Exists(output));
            }
        }

        var encrypted = Path.Combine(_folder, "secret.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Protect, [source], encrypted, NewPassword: "right"));
        var failed = Path.Combine(_folder, "wrong.pdf");
        await Assert.ThrowsAnyAsync<Exception>(() => PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Unlock, [encrypted], failed, Password: "wrong")));
        Assert.False(File.Exists(failed));
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [EngineFact("LOCALCONVERTER_QPDF")]
    public async Task ScannedPagesAndCancellation()
    {
        var source = Path.Combine(_folder, "scan.pdf");
        var picture = Path.Combine(_folder, "scan.png");
        using (var image = new MagickImage(MagickColors.White, 200, 280)) image.Write(picture);
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.ImagesToPdf, [picture, picture], source));
        var extracted = Path.Combine(_folder, "scan-page.pdf");
        await PdfOperationService.ExecuteAsync(new PdfJob(PdfAction.Extract, [source], extracted, [2]));
        Assert.Single(PageTexts(extracted));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var canceled = Path.Combine(_folder, "canceled.pdf");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfOperationService.ExecuteAsync(
            new PdfJob(PdfAction.Merge, [source, extracted], canceled), cancellation.Token));
        Assert.False(File.Exists(canceled));
    }

    private string CreatePdf(string name, params string[] texts)
    {
        var path = Path.Combine(_folder, name);
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in texts) builder.AddPage(PageSize.A4).AddText(text, 12, new PdfPoint(25, 700), font);
        File.WriteAllBytes(path, builder.Build());
        return path;
    }

    private static string[] PageTexts(string path)
    {
        using var document = PdfDocument.Open(path);
        return document.GetPages().Select(page => page.Text.Trim()).ToArray();
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("LOCALCONVERTER_QPDF", _originalQpdf);
        try { Directory.Delete(_folder, true); } catch { }
    }
}
