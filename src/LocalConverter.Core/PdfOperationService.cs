using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using ImageMagick;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;
using PDFtoImage;
using SkiaSharp;
using UglyToad.PdfPig;

namespace LocalConverter.Core;

public enum PdfAction
{
    Merge, SplitPages, SplitRanges, Extract, Delete, Reorder, Rotate, Crop,
    Number, Watermark, Protect, Unlock, CompressLossless, CompressImages,
    PdfToJpg, PdfToPng, ImagesToPdf, Ocr
}

public sealed record PdfJob(
    PdfAction Action,
    IReadOnlyList<string> Inputs,
    string Destination,
    IReadOnlyList<int>? Pages = null,
    IReadOnlyList<IReadOnlyList<int>>? Groups = null,
    string? Password = null,
    string? NewPassword = null,
    int Rotation = 90,
    double CropPoints = 18,
    string? Text = null,
    IReadOnlyList<string?>? InputPasswords = null,
    OcrOptions? Ocr = null,
    double WatermarkOpacity = 0.28,
    double WatermarkAngle = -35,
    int WatermarkFontSize = 44,
    string NumberFormat = "{0}");

public static partial class PdfOperationService
{
    private static readonly PdfAction[] MultiOutputActions =
        [PdfAction.SplitPages, PdfAction.SplitRanges, PdfAction.PdfToJpg, PdfAction.PdfToPng];

    private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".avif", ".heic", ".heif", ".jxl"
    };

    [GeneratedRegex(@"/Type\s*/Sig\b|/FT\s*/Sig\b|/SigFlags\b", RegexOptions.Compiled)]
    private static partial Regex SignatureTokenRegex();

    public static bool IsMultiOutput(PdfAction action) => MultiOutputActions.Contains(action);

    public static async Task<int> GetPageCountAsync(string source, string? password = null, CancellationToken cancellationToken = default)
    {
        if (OperatingSystem.IsWindows())
        {
            var fastCount = await Task.Run(() => OperatingSystem.IsWindows() ? TryGetPageCountFast(source, password) : null, cancellationToken);
            if (fastCount is > 0) return fastCount.Value;
        }
        var args = new List<string>();
        if (!string.IsNullOrEmpty(password)) args.Add("--password=" + password);
        args.AddRange(["--show-npages", source]);
        var output = await RunQpdfAsync(args, cancellationToken);
        if (!int.TryParse(output.Trim(), out var count) || count < 1)
            throw new InvalidDataException(PdfText.T("El PDF no contiene páginas legibles.", "The PDF contains no readable pages."));
        return count;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int? TryGetPageCountFast(string source, string? password)
    {
        try
        {
            using var stream = File.OpenRead(source);
            var count = Conversion.GetPageCount(stream, leaveOpen: false, password: password);
            return count > 0 ? count : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool MightContainSignatures(string source)
    {
        try
        {
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(source);
            var catalog = pdf.Structure.Catalog.CatalogDictionary;
            if (catalog.TryGet(UglyToad.PdfPig.Tokens.NameToken.AcroForm, out var acroToken))
            {
                if (acroToken is UglyToad.PdfPig.Tokens.IndirectReferenceToken reference
                    && pdf.Structure.GetObject(reference.Data)?.Data is UglyToad.PdfPig.Tokens.DictionaryToken resolved)
                    acroToken = resolved;
                if (acroToken is UglyToad.PdfPig.Tokens.DictionaryToken acro
                    && acro.TryGet(UglyToad.PdfPig.Tokens.NameToken.Create("SigFlags"), out var flags)
                    && flags is UglyToad.PdfPig.Tokens.NumericToken num && num.Int > 0)
                    return true;
            }
        }
        catch { }

        // Fallback stream scan for non-standard or encrypted PDFs.
        using var stream = File.OpenRead(source);
        var buffer = new byte[64 * 1024];
        var previous = "";
        int length;
        while ((length = stream.Read(buffer)) > 0)
        {
            var chunk = previous + Encoding.Latin1.GetString(buffer, 0, length);
            if (SignatureTokenRegex().IsMatch(chunk)) return true;
            previous = chunk[^Math.Min(chunk.Length, 32)..];
        }
        return false;
    }

    public static async Task<IReadOnlyList<string>> ExecuteAsync(PdfJob job, CancellationToken cancellationToken = default,
        IProgress<double>? progress = null) =>
        (await ExecuteDetailedAsync(job, cancellationToken, progress)).Paths;

    public static async Task<PdfOperationResult> ExecuteDetailedAsync(PdfJob job, CancellationToken cancellationToken = default,
        IProgress<double>? progress = null)
    {
        using var warnings = new WarningScope();
        var paths = await ExecuteCoreAsync(job, cancellationToken, progress);
        return new PdfOperationResult(paths, warnings.Warnings.ToArray());
    }

    private static async Task<IReadOnlyList<string>> ExecuteCoreAsync(PdfJob job, CancellationToken cancellationToken,
        IProgress<double>? progress)
    {
        if (job.Inputs.Count == 0 || job.Inputs.Any(path => !File.Exists(path)))
            throw new FileNotFoundException(PdfText.T("Selecciona archivos de entrada existentes.", "Select existing input files."));
        if (job.InputPasswords is { Count: > 0 } && job.InputPasswords.Count != job.Inputs.Count)
            throw new ArgumentException(PdfText.T("Indica una contraseña por cada archivo de entrada.", "Provide one password entry per input file."));
        if (string.IsNullOrWhiteSpace(job.Destination)) throw new ArgumentException(PdfText.T("Elige un destino.", "Choose a destination."));
        var multi = IsMultiOutput(job.Action);
        if (multi) Directory.CreateDirectory(job.Destination);
        else
        {
            var parent = Path.GetDirectoryName(Path.GetFullPath(job.Destination))!;
            if (!Directory.Exists(parent)) throw new DirectoryNotFoundException(parent);
            if (File.Exists(job.Destination)) throw new IOException(PdfText.T("El destino ya existe.", "The destination already exists."));
            if (job.Inputs.Any(path => Path.GetFullPath(path).Equals(Path.GetFullPath(job.Destination), StringComparison.OrdinalIgnoreCase)))
                throw new IOException(PdfText.T("El destino no puede ser un archivo de entrada.", "The destination cannot be an input file."));
        }

        progress?.Report(0.02);
        var workingRoot = multi ? job.Destination : Path.GetDirectoryName(Path.GetFullPath(job.Destination))!;
        var workspace = Path.Combine(workingRoot, ".localconverter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        using var responseWorkspace = QpdfTool.UseWorkspace(workspace);
        var committed = new List<string>();
        try
        {
            var inputs = new List<string>();
            foreach (var input in job.Inputs)
            {
                var currentPassword = job.InputPasswords is { Count: > 0 } ? job.InputPasswords[inputs.Count] : job.Password;
                if (Path.GetExtension(input).Equals(".pdf", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(currentPassword))
                {
                    var decrypted = Path.Combine(workspace, $"input-{inputs.Count}.pdf");
                    await RunQpdfAsync(["--password=" + currentPassword, "--decrypt", input, decrypted], cancellationToken);
                    inputs.Add(decrypted);
                }
                else inputs.Add(input);
            }

            var source = inputs[0];
            var results = new List<string>();
            var expectedPageCounts = new List<int>();
            int? sourcePageCount = null;
            async Task<int> SourcePageCountAsync() => sourcePageCount ??=
                await GetPageCountAsync(source, cancellationToken: cancellationToken);
            var baseName = Path.GetFileNameWithoutExtension(job.Inputs[0]);
            var temp = Path.Combine(workspace, "result.pdf");
            switch (job.Action)
            {
                case PdfAction.Ocr:
                    var ocrProgress = progress is null ? null : new InlineProgress(value => progress.Report(0.05 + value * 0.85));
                    await PdfOcrService.CreateSearchableAsync(source, temp, job.Ocr ?? new OcrOptions(), cancellationToken, ocrProgress);
                    results.Add(temp);
                    expectedPageCounts.Add(await SourcePageCountAsync());
                    break;
                case PdfAction.Merge:
                    if (inputs.Count < 2) throw new ArgumentException(PdfText.T("Selecciona al menos dos PDF.", "Select at least two PDFs."));
                    var mergeArgs = new List<string> { inputs[0], "--pages", ".", "1-z" };
                    foreach (var input in inputs.Skip(1)) mergeArgs.AddRange([input, "1-z"]);
                    mergeArgs.AddRange(["--", temp]);
                    progress?.Report(0.2);
                    await RunQpdfAsync(mergeArgs, cancellationToken);
                    progress?.Report(0.8);
                    results.Add(temp);
                    var mergedPages = 0;
                    foreach (var input in inputs)
                        mergedPages = checked(mergedPages + await GetPageCountAsync(input, cancellationToken: cancellationToken));
                    expectedPageCounts.Add(mergedPages);
                    break;
                case PdfAction.Extract:
                case PdfAction.Delete:
                case PdfAction.Reorder:
                    var count = await SourcePageCountAsync();
                    var selected = RequirePages(job.Pages, count);
                    if (job.Action == PdfAction.Reorder && (selected.Count != count || selected.Distinct().Count() != count))
                        throw new ArgumentException(PdfText.T("El nuevo orden debe incluir todas las páginas una sola vez.",
                            "The new order must include every page exactly once."));
                    var pages = job.Action == PdfAction.Delete
                        ? Enumerable.Range(1, count).Except(selected).ToArray()
                        : selected.ToArray();
                    if (pages.Length == 0) throw new ArgumentException(PdfText.T("El resultado debe contener al menos una página.", "The result must contain at least one page."));
                    progress?.Report(0.2);
                    await SelectPagesAsync(source, pages, temp, cancellationToken);
                    progress?.Report(0.85);
                    results.Add(temp);
                    expectedPageCounts.Add(pages.Length);
                    break;
                case PdfAction.SplitPages:
                    {
                        var total = await SourcePageCountAsync();
                        var splitDir = Path.Combine(workspace, "split-pages");
                        Directory.CreateDirectory(splitDir);
                        var pattern = Path.Combine(splitDir, "part.pdf");
                        progress?.Report(0.15);
                        await RunQpdfAsync(["--split-pages", source, pattern], cancellationToken);
                        progress?.Report(0.8);
                        var generated = Directory.GetFiles(splitDir, "part-*.pdf")
                            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                        if (generated.Length != total)
                            throw new InvalidDataException(PdfText.T("El PDF generado no contiene el número esperado de páginas.",
                                "The generated PDF does not contain the expected number of pages."));
                        for (var index = 0; index < generated.Length; index++)
                        {
                            var renamed = Path.Combine(workspace, $"{baseName}-part-{index + 1:000}.pdf");
                            File.Move(generated[index], renamed);
                            results.Add(renamed);
                            expectedPageCounts.Add(1);
                        }
                        break;
                    }
                case PdfAction.SplitRanges:
                    {
                        var total = await SourcePageCountAsync();
                        var groups = job.Groups ?? throw new ArgumentException(PdfText.T("Indica los rangos para separar.", "Enter page ranges to split."));
                        if (groups.Count == 0) throw new ArgumentException(PdfText.T("Indica los rangos para separar.", "Enter page ranges to split."));
                        for (var index = 0; index < groups.Count; index++)
                        {
                            var pagesInGroup = RequirePages(groups[index], total);
                            var output = Path.Combine(workspace, $"{baseName}-part-{index + 1:000}.pdf");
                            await SelectPagesAsync(source, pagesInGroup, output, cancellationToken);
                            results.Add(output);
                            expectedPageCounts.Add(pagesInGroup.Count);
                            progress?.Report(0.1 + (index + 1.0) / groups.Count * 0.75);
                        }
                        break;
                    }
                case PdfAction.Rotate:
                    if (job.Rotation is not (90 or 180 or 270)) throw new ArgumentException(PdfText.T("Elige 90, 180 o 270 grados.", "Choose 90, 180 or 270 degrees."));
                    var rotatePages = job.Pages is { Count: > 0 }
                        ? PdfPageSelection.ToQpdfRange(RequirePages(job.Pages, await SourcePageCountAsync()))
                        : "1-z";
                    progress?.Report(0.2);
                    await RunQpdfAsync([source, "--rotate=+" + job.Rotation + ":" + rotatePages, temp], cancellationToken);
                    progress?.Report(0.85);
                    results.Add(temp);
                    expectedPageCounts.Add(await SourcePageCountAsync());
                    break;
                case PdfAction.Protect:
                    if (string.IsNullOrEmpty(job.NewPassword)) throw new ArgumentException(PdfText.T("Introduce una contraseña nueva.", "Enter a new password."));
                    var ownerPassword = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                    progress?.Report(0.2);
                    await RunQpdfAsync(["--encrypt", job.NewPassword, ownerPassword, "256", "--", source, temp], cancellationToken);
                    progress?.Report(0.85);
                    results.Add(temp);
                    expectedPageCounts.Add(await SourcePageCountAsync());
                    break;
                case PdfAction.Unlock:
                    if (string.IsNullOrEmpty(job.Password)) throw new ArgumentException(PdfText.T("Introduce la contraseña actual.", "Enter the current password."));
                    progress?.Report(0.2);
                    await RunQpdfAsync(["--decrypt", source, temp], cancellationToken);
                    progress?.Report(0.85);
                    results.Add(temp);
                    expectedPageCounts.Add(await SourcePageCountAsync());
                    break;
                case PdfAction.CompressLossless:
                case PdfAction.CompressImages:
                    {
                        var compressInput = source;
                        if (job.Action == PdfAction.CompressImages)
                        {
                            var downsampled = Path.Combine(workspace, "downsampled.pdf");
                            progress?.Report(0.15);
                            if (await Task.Run(() => TryDownsampleEmbeddedImages(source, downsampled, maxDimension: 1500, jpegQuality: 72, cancellationToken), cancellationToken))
                                compressInput = downsampled;
                            progress?.Report(0.5);
                        }
                        var compression = new List<string> { "--compress-streams=y", "--recompress-flate", "--compression-level=9", "--object-streams=generate" };
                        if (job.Action == PdfAction.CompressImages) compression.AddRange(["--optimize-images", "--jpeg-quality=70"]);
                        compression.AddRange([compressInput, temp]);
                        await RunQpdfAsync(compression, cancellationToken);
                        progress?.Report(0.85);
                        if (new FileInfo(temp).Length >= new FileInfo(source).Length)
                            throw new InvalidOperationException(PdfText.T("Este PDF no se puede reducir con el modo elegido.", "This PDF could not be made smaller with the selected mode."));
                        results.Add(temp);
                        expectedPageCounts.Add(await SourcePageCountAsync());
                        break;
                    }
                case PdfAction.Crop:
                case PdfAction.Number:
                case PdfAction.Watermark:
                    await Task.Run(() => EditPages(job, source, temp, cancellationToken, progress), cancellationToken);
                    results.Add(temp);
                    expectedPageCounts.Add(await SourcePageCountAsync());
                    break;
                case PdfAction.ImagesToPdf:
                    await Task.Run(() =>
                    {
                        ImagesToPdf(inputs, temp, cancellationToken, progress);
                    }, cancellationToken);
                    results.Add(temp);
                    expectedPageCounts.Add(inputs.Count);
                    break;
                case PdfAction.PdfToJpg:
                case PdfAction.PdfToPng:
                    var exportPages = job.Pages is { Count: > 0 }
                        ? RequirePages(job.Pages, await SourcePageCountAsync())
                        : Enumerable.Range(1, await SourcePageCountAsync()).ToArray();
                    await Task.Run(() =>
                    {
                        using var render = PdfPageRenderer.Render(source, exportPages.Select(page => page - 1), 180).GetEnumerator();
                        var done = 0;
                        foreach (var page in exportPages)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (!render.MoveNext()) throw new InvalidDataException("PDF rendering stopped before the selected pages were complete.");
                            using var bitmap = render.Current;
                            var jpeg = job.Action == PdfAction.PdfToJpg;
                            var output = Path.Combine(workspace, $"{baseName}-page-{page:000}" + (jpeg ? ".jpg" : ".png"));
                            PdfPageRenderer.Save(bitmap, output, jpeg);
                            results.Add(output);
                            done++;
                            progress?.Report(0.05 + (double)done / exportPages.Count * 0.85);
                        }
                    }, cancellationToken);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(job.Action));
            }

            if (job.Action is not (PdfAction.Merge or PdfAction.Protect or PdfAction.Unlock or PdfAction.ImagesToPdf or PdfAction.PdfToJpg or PdfAction.PdfToPng)
                && !string.IsNullOrEmpty(job.Password))
            {
                var encryptedDirectory = Path.Combine(workspace, "encrypted");
                Directory.CreateDirectory(encryptedDirectory);
                for (var index = 0; index < results.Count; index++)
                {
                    var encrypted = Path.Combine(encryptedDirectory, Path.GetFileName(results[index]));
                    await RunQpdfAsync(["--copy-encryption=" + job.Inputs[0], "--encryption-file-password=" + job.Password,
                        results[index], encrypted], cancellationToken);
                    results[index] = encrypted;
                }
                if (job.Action is PdfAction.CompressImages or PdfAction.CompressLossless
                    && new FileInfo(results[0]).Length >= new FileInfo(job.Inputs[0]).Length)
                    throw new InvalidOperationException(PdfText.T("Este PDF no se puede reducir con el modo elegido.", "This PDF could not be made smaller with the selected mode."));
            }
            if (job.Action == PdfAction.Merge && job.InputPasswords is { Count: > 0 })
            {
                var protectedIndex = Enumerable.Range(0, job.InputPasswords.Count)
                    .FirstOrDefault(index => !string.IsNullOrEmpty(job.InputPasswords[index]), -1);
                if (protectedIndex >= 0)
                {
                    var encrypted = Path.Combine(workspace, "encrypted-merge.pdf");
                    await RunQpdfAsync(["--copy-encryption=" + job.Inputs[protectedIndex],
                        "--encryption-file-password=" + job.InputPasswords[protectedIndex], results[0], encrypted], cancellationToken);
                    results[0] = encrypted;
                }
            }
            if (expectedPageCounts.Count > 0)
            {
                if (expectedPageCounts.Count != results.Count) throw new InvalidDataException(AppText.DocumentFailed);
                var resultPassword = job.Action switch
                {
                    PdfAction.Protect => job.NewPassword,
                    PdfAction.Unlock or PdfAction.ImagesToPdf => null,
                    PdfAction.Merge => job.InputPasswords?.FirstOrDefault(password => !string.IsNullOrEmpty(password)),
                    _ => job.Password
                };
                for (var index = 0; index < results.Count; index++)
                    await ValidatePageCountAsync(results[index], expectedPageCounts[index], resultPassword, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var result in results)
            {
                var destination = multi
                    ? MoveToAvailablePath(result, job.Destination, Path.GetFileName(result))
                    : job.Destination;
                if (!multi) File.Move(result, destination);
                committed.Add(destination);
            }
            progress?.Report(1);
            return committed;
        }
        catch
        {
            foreach (var path in committed) { try { File.Delete(path); } catch { } }
            throw;
        }
        finally
        {
            try { Directory.Delete(workspace, recursive: true); } catch { }
        }
    }

    private static bool TryDownsampleEmbeddedImages(string source, string destination, int maxDimension, int jpegQuality,
        CancellationToken cancellationToken)
    {
        try
        {
            using var pdf = PdfReader.Open(source, PdfDocumentOpenMode.Modify);
            var visited = new HashSet<PdfDictionary>();
            var changed = false;

            void ProcessResources(PdfDictionary? resources)
            {
                var xObjects = resources?.Elements.GetDictionary("/XObject");
                if (xObjects is null) return;
                foreach (var entry in xObjects.Elements.Values)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var dict = (entry is PdfReference reference ? reference.Value : entry) as PdfDictionary;
                    if (dict is null || !visited.Add(dict)) continue;
                    var subtype = dict.Elements.GetName("/Subtype");
                    if (subtype == "/Form")
                    {
                        ProcessResources(dict.Elements.GetDictionary("/Resources"));
                        continue;
                    }
                    if (subtype != "/Image" || dict.Stream?.Value is null) continue;
                    // Skip masked / stencil / soft-masked images to preserve alpha fidelity.
                    if (dict.Elements.ContainsKey("/SMask") || dict.Elements.ContainsKey("/Mask")
                        || dict.Elements.GetBoolean("/ImageMask"))
                        continue;

                    var width = dict.Elements.GetInteger("/Width");
                    var height = dict.Elements.GetInteger("/Height");
                    if (width <= 0 || height <= 0) continue;
                    var filter = dict.Elements.GetName("/Filter");
                    if (filter != "/DCTDecode" && filter != "/FlateDecode") continue;

                    SKBitmap? decoded = null;
                    try
                    {
                        if (filter == "/DCTDecode")
                            decoded = SKBitmap.Decode(dict.Stream.Value);
                        else if (filter == "/FlateDecode" && dict.Elements.GetInteger("/BitsPerComponent") == 8)
                        {
                            var colorSpace = dict.Elements.GetName("/ColorSpace");
                            var raw = dict.Stream.UnfilteredValue;
                            if (colorSpace == "/DeviceRGB" && raw.Length == width * height * 3)
                                decoded = CreateBitmapFromRgb(raw, width, height);
                            else if (colorSpace == "/DeviceGray" && raw.Length == width * height)
                                decoded = CreateBitmapFromGray(raw, width, height);
                        }
                        if (decoded is null) continue;

                        var longest = Math.Max(decoded.Width, decoded.Height);
                        SKBitmap target = decoded;
                        var resized = false;
                        if (longest > maxDimension)
                        {
                            var scale = (double)maxDimension / longest;
                            var newWidth = Math.Max(1, (int)Math.Round(decoded.Width * scale));
                            var newHeight = Math.Max(1, (int)Math.Round(decoded.Height * scale));
                            var scaled = decoded.Resize(new SKImageInfo(newWidth, newHeight, SKColorType.Bgra8888, SKAlphaType.Opaque),
                                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                            if (scaled is not null)
                            {
                                target = scaled;
                                resized = true;
                            }
                        }
                        try
                        {
                            using var encoded = target.Encode(SKEncodedImageFormat.Jpeg, jpegQuality);
                            if (encoded is null) continue;
                            var newBytes = encoded.ToArray();
                            if (newBytes.Length < dict.Stream.Value.Length)
                            {
                                dict.Stream.Value = newBytes;
                                dict.Elements["/Width"] = new PdfInteger(target.Width);
                                dict.Elements["/Height"] = new PdfInteger(target.Height);
                                dict.Elements["/Filter"] = new PdfName("/DCTDecode");
                                dict.Elements["/ColorSpace"] = new PdfName("/DeviceRGB");
                                dict.Elements["/BitsPerComponent"] = new PdfInteger(8);
                                dict.Elements.Remove("/DecodeParms");
                                dict.Elements["/Length"] = new PdfInteger(newBytes.Length);
                                changed = true;
                            }
                        }
                        finally { if (resized) target.Dispose(); }
                    }
                    finally { decoded?.Dispose(); }
                }
            }

            foreach (var page in pdf.Pages)
                ProcessResources(page.Elements.GetDictionary("/Resources"));

            if (!changed) return false;
            pdf.Save(destination);
            return File.Exists(destination) && new FileInfo(destination).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static SKBitmap CreateBitmapFromRgb(byte[] rgb, int width, int height)
    {
        var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var span = bitmap.GetPixelSpan();
        var src = 0;
        var dst = 0;
        var total = width * height;
        for (var i = 0; i < total; i++)
        {
            span[dst] = rgb[src + 2];
            span[dst + 1] = rgb[src + 1];
            span[dst + 2] = rgb[src];
            span[dst + 3] = 255;
            src += 3;
            dst += 4;
        }
        return bitmap;
    }

    private static SKBitmap CreateBitmapFromGray(byte[] gray, int width, int height)
    {
        var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var span = bitmap.GetPixelSpan();
        var dst = 0;
        for (var i = 0; i < gray.Length; i++)
        {
            var g = gray[i];
            span[dst] = g;
            span[dst + 1] = g;
            span[dst + 2] = g;
            span[dst + 3] = 255;
            dst += 4;
        }
        return bitmap;
    }

    public static async Task<string> RenderPreviewAsync(string source, int page, string destination, string? password = null, CancellationToken cancellationToken = default)
    {
        await Task.Run(() => RenderPage(source, page - 1, destination, false, password, 72), cancellationToken);
        return destination;
    }

    private static void RenderPage(string source, int zeroBasedPage, string destination, bool jpeg, string? password = null, int dpi = 180)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("PDF rendering is supported on Windows.");
        using var input = File.OpenRead(source);
        var options = new RenderOptions(Dpi: dpi);
        if (jpeg) Conversion.SaveJpeg(destination, input, page: zeroBasedPage, password: password, options: options);
        else Conversion.SavePng(destination, input, page: zeroBasedPage, password: password, options: options);
    }

    private static IReadOnlyList<int> RequirePages(IReadOnlyList<int>? pages, int count)
    {
        if (pages is null || pages.Count == 0 || pages.Any(page => page < 1 || page > count))
            throw new ArgumentException(PdfText.T($"Selecciona páginas entre 1 y {count}.", $"Select pages between 1 and {count}."));
        return pages;
    }

    private static Task SelectPagesAsync(string source, IEnumerable<int> pages, string output, CancellationToken cancellationToken) =>
        RunQpdfAsync([source, "--pages", ".", PdfPageSelection.ToQpdfRange(pages), "--", output], cancellationToken);

    internal static async Task ValidatePageCountAsync(string path, int expected, string? password = null,
        CancellationToken cancellationToken = default)
    {
        var actual = await GetPageCountAsync(path, password, cancellationToken);
        if (actual != expected)
            throw new InvalidDataException(PdfText.T("El PDF generado no contiene el número esperado de páginas.",
                "The generated PDF does not contain the expected number of pages."));
    }

    private static string MoveToAvailablePath(string source, string folder, string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var index = 0; index < 10000; index++)
        {
            var path = Path.Combine(folder, index == 0 ? fileName : $"{stem} ({index}){extension}");
            try { File.Move(source, path); return path; }
            catch (IOException) when (File.Exists(path)) { }
        }
        throw new IOException(PdfText.T("No hay ningún nombre de salida libre.", "No free output filename is available."));
    }

    private static void EditPages(PdfJob job, string source, string destination, CancellationToken cancellationToken,
        IProgress<double>? progress = null)
    {
        if (job.Action == PdfAction.Crop && job.CropPoints < 0) throw new ArgumentException(PdfText.T("El margen de recorte no puede ser negativo.", "Crop margin must be non-negative."));
        if (job.Action == PdfAction.Watermark && string.IsNullOrWhiteSpace(job.Text)) throw new ArgumentException(PdfText.T("Escribe el texto de la marca de agua.", "Enter watermark text."));
        if (job.Action is PdfAction.Number or PdfAction.Watermark && GlobalFontSettings.FontResolver is null)
            GlobalFontSettings.FontResolver = new WindowsFontResolver();
        using var pdf = PdfReader.Open(source, PdfDocumentOpenMode.Modify);
        var pages = job.Pages is { Count: > 0 } ? RequirePages(job.Pages, pdf.PageCount).ToHashSet() : null;
        var total = pdf.PageCount;
        var format = string.IsNullOrWhiteSpace(job.NumberFormat) ? "{0}" : job.NumberFormat;
        var alpha = (int)Math.Clamp(Math.Round(job.WatermarkOpacity * 255), 16, 255);
        var watermarkBrush = new XSolidBrush(XColor.FromArgb(alpha, 96, 108, 118));
        for (var index = 0; index < total; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pages is not null && !pages.Contains(index + 1)) continue;
            var page = pdf.Pages[index];
            if (job.Action == PdfAction.Crop)
            {
                var inset = job.CropPoints;
                if (inset * 2 >= page.Width.Point || inset * 2 >= page.Height.Point)
                    throw new ArgumentException(PdfText.T("El margen de recorte es mayor que la página.", "The crop margin is larger than the page."));
                page.CropBox = new PdfRectangle(new XPoint(inset, inset), new XPoint(page.Width.Point - inset, page.Height.Point - inset));
            }
            else
            {
                using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                if (job.Action == PdfAction.Number)
                {
                    var font = new XFont("Segoe UI", 10);
                    var label = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, index + 1, total);
                    graphics.DrawString(label, font, XBrushes.DarkSlateGray,
                        new XRect(0, page.Height.Point - 36, page.Width.Point, 24), XStringFormats.Center);
                }
                else
                {
                    var font = new XFont("Segoe UI", Math.Clamp(job.WatermarkFontSize, 12, 120), XFontStyleEx.Bold);
                    var state = graphics.Save();
                    graphics.TranslateTransform(page.Width.Point / 2, page.Height.Point / 2);
                    if (Math.Abs(job.WatermarkAngle) > 0.01) graphics.RotateTransform(job.WatermarkAngle);
                    graphics.DrawString(job.Text!, font, watermarkBrush,
                        new XRect(-page.Width.Point / 2, -page.Height.Point / 2, page.Width.Point, page.Height.Point),
                        XStringFormats.Center);
                    graphics.Restore(state);
                }
            }
            progress?.Report(0.05 + (index + 1.0) / total * 0.8);
        }
        pdf.Save(destination);
    }

    private static void ImagesToPdf(IReadOnlyList<string> images, string destination, CancellationToken cancellationToken,
        IProgress<double>? progress = null)
    {
        using var pdf = new PdfSharp.Pdf.PdfDocument();
        var workspace = Path.GetDirectoryName(destination)!;
        for (var index = 0; index < images.Count; index++)
        {
            var imagePath = images[index];
            cancellationToken.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(imagePath);
            if (!SupportedImageExtensions.Contains(ext))
                throw new ArgumentException(PdfText.T("Formato de imagen no compatible para PDF.", "Unsupported image format for PDF."));

            string? temporary = null;
            try
            {
                var embedPath = imagePath;
                if (ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
                {
                    // Embed JPEG directly when EXIF orientation is normal to avoid 10x-30x PNG32 inflation.
                    var info = new MagickImageInfo(imagePath);
                    if (info.Orientation is not (ImageMagick.Orientation.Undefined or ImageMagick.Orientation.TopLeft))
                    {
                        temporary = Path.Combine(workspace, Guid.NewGuid().ToString("N") + ".jpg");
                        using var oriented = new MagickImage(imagePath);
                        oriented.AutoOrient();
                        oriented.Quality = 92;
                        oriented.Write(temporary, MagickFormat.Jpeg);
                        embedPath = temporary;
                    }
                }
                else
                {
                    using var source = new MagickImage(imagePath);
                    source.AutoOrient();
                    source.Depth = 8;
                    if (source.HasAlpha)
                    {
                        temporary = Path.Combine(workspace, Guid.NewGuid().ToString("N") + ".png");
                        source.Write(temporary, MagickFormat.Png32);
                    }
                    else
                    {
                        temporary = Path.Combine(workspace, Guid.NewGuid().ToString("N") + ".jpg");
                        source.Quality = 92;
                        source.Write(temporary, MagickFormat.Jpeg);
                    }
                    embedPath = temporary;
                }

                using var image = XImage.FromFile(embedPath);
                var page = pdf.AddPage();
                page.Width = XUnit.FromPoint(image.PointWidth);
                page.Height = XUnit.FromPoint(image.PointHeight);
                using var graphics = XGraphics.FromPdfPage(page);
                graphics.DrawImage(image, 0, 0, page.Width.Point, page.Height.Point);
            }
            finally { if (temporary is not null) { try { File.Delete(temporary); } catch { } } }
            progress?.Report(0.05 + (index + 1.0) / images.Count * 0.85);
        }
        pdf.Save(destination);
    }

    private static async Task<string> RunQpdfAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var args = arguments.ToArray();
        var result = await QpdfTool.RunAsync(args, cancellationToken);
        var output = args.LastOrDefault();
        if (output?.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) == true &&
            !args.Contains("--split-pages", StringComparer.Ordinal) &&
            (!File.Exists(output) || new FileInfo(output).Length == 0))
            throw new InvalidDataException(PdfText.T("No se generó un PDF válido.", "A valid PDF was not generated."));
        return result.Output;
    }

    private sealed class WindowsFontResolver : IFontResolver
    {
        private static readonly string FontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) => (isBold, isItalic) switch
        {
            (true, true) => new("SegoeUI#BI"),
            (true, false) => new("SegoeUI#B"),
            (false, true) => new("SegoeUI#I"),
            _ => new("SegoeUI")
        };

        public byte[]? GetFont(string faceName)
        {
            var file = faceName switch
            {
                "SegoeUI#BI" => "segoeuiz.ttf",
                "SegoeUI#B" => "segoeuib.ttf",
                "SegoeUI#I" => "segoeuii.ttf",
                _ => "segoeui.ttf"
            };
            var path = Path.Combine(FontsDir, file);
            if (!File.Exists(path)) path = Path.Combine(FontsDir, "segoeui.ttf");
            return File.ReadAllBytes(path);
        }
    }

    private sealed class InlineProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
