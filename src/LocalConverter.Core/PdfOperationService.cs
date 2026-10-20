using System.Diagnostics;
using System.Text;
using ImageMagick;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PDFtoImage;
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
    IReadOnlyList<string?>? InputPasswords = null);

public static class PdfOperationService
{
    private static readonly PdfAction[] MultiOutputActions =
        [PdfAction.SplitPages, PdfAction.SplitRanges, PdfAction.PdfToJpg, PdfAction.PdfToPng];

    public static bool IsMultiOutput(PdfAction action) => MultiOutputActions.Contains(action);

    public static async Task<int> GetPageCountAsync(string source, string? password = null, CancellationToken cancellationToken = default)
    {
        var args = new List<string>();
        if (!string.IsNullOrEmpty(password)) args.Add("--password=" + password);
        args.AddRange(["--show-npages", source]);
        var output = await RunQpdfAsync(args, cancellationToken);
        if (!int.TryParse(output.Trim(), out var count) || count < 1)
            throw new InvalidDataException(PdfText.T("El PDF no contiene páginas legibles.", "The PDF contains no readable pages."));
        return count;
    }

    public static bool MightContainSignatures(string source)
    {
        // PDF names may contain whitespace between tokens. This is a conservative warning check.
        using var stream = File.OpenRead(source);
        var buffer = new byte[64 * 1024];
        var previous = "";
        int length;
        while ((length = stream.Read(buffer)) > 0)
        {
            var chunk = previous + Encoding.Latin1.GetString(buffer, 0, length);
            if (System.Text.RegularExpressions.Regex.IsMatch(chunk, @"/Type\s*/Sig\b|/FT\s*/Sig\b")) return true;
            previous = chunk[^Math.Min(chunk.Length, 32)..];
        }
        return false;
    }

    public static async Task<IReadOnlyList<string>> ExecuteAsync(PdfJob job, CancellationToken cancellationToken = default)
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

        var workingRoot = multi ? job.Destination : Path.GetDirectoryName(Path.GetFullPath(job.Destination))!;
        var workspace = Path.Combine(workingRoot, ".localconverter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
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
            var baseName = Path.GetFileNameWithoutExtension(job.Inputs[0]);
            var temp = Path.Combine(workspace, "result.pdf");
            switch (job.Action)
            {
                case PdfAction.Ocr:
                    await PdfOcrService.CreateSearchableAsync(source, temp, cancellationToken);
                    results.Add(temp);
                    break;
                case PdfAction.Merge:
                    if (inputs.Count < 2) throw new ArgumentException(PdfText.T("Selecciona al menos dos PDF.", "Select at least two PDFs."));
                    var mergeArgs = new List<string> { inputs[0], "--pages", ".", "1-z" };
                    foreach (var input in inputs.Skip(1)) mergeArgs.AddRange([input, "1-z"]);
                    mergeArgs.AddRange(["--", temp]);
                    await RunQpdfAsync(mergeArgs, cancellationToken);
                    results.Add(temp);
                    break;
                case PdfAction.Extract:
                case PdfAction.Delete:
                case PdfAction.Reorder:
                    var count = await GetPageCountAsync(source, cancellationToken: cancellationToken);
                    var selected = RequirePages(job.Pages, count);
                    if (job.Action == PdfAction.Reorder && (selected.Count != count || selected.Distinct().Count() != count))
                        throw new ArgumentException(PdfText.T("El nuevo orden debe incluir todas las páginas una sola vez.",
                            "The new order must include every page exactly once."));
                    var pages = job.Action == PdfAction.Delete
                        ? Enumerable.Range(1, count).Except(selected).ToArray()
                        : selected.ToArray();
                    if (pages.Length == 0) throw new ArgumentException(PdfText.T("El resultado debe contener al menos una página.", "The result must contain at least one page."));
                    await SelectPagesAsync(source, pages, temp, cancellationToken);
                    results.Add(temp);
                    break;
                case PdfAction.SplitPages:
                case PdfAction.SplitRanges:
                    var total = await GetPageCountAsync(source, cancellationToken: cancellationToken);
                    IReadOnlyList<IReadOnlyList<int>> groups = job.Action == PdfAction.SplitPages
                        ? Enumerable.Range(1, total).Select(page => (IReadOnlyList<int>)new[] { page }).ToArray()
                        : job.Groups ?? throw new ArgumentException(PdfText.T("Indica los rangos para separar.", "Enter page ranges to split."));
                    if (groups.Count == 0) throw new ArgumentException(PdfText.T("Indica los rangos para separar.", "Enter page ranges to split."));
                    for (var index = 0; index < groups.Count; index++)
                    {
                        var pagesInGroup = RequirePages(groups[index], total);
                        var output = Path.Combine(workspace, $"{baseName}-part-{index + 1:000}.pdf");
                        await SelectPagesAsync(source, pagesInGroup, output, cancellationToken);
                        results.Add(output);
                    }
                    break;
                case PdfAction.Rotate:
                    if (job.Rotation is not (90 or 180 or 270)) throw new ArgumentException(PdfText.T("Elige 90, 180 o 270 grados.", "Choose 90, 180 or 270 degrees."));
                    var rotatePages = job.Pages is { Count: > 0 }
                        ? PdfPageSelection.ToQpdfRange(RequirePages(job.Pages, await GetPageCountAsync(source, cancellationToken: cancellationToken)))
                        : "1-z";
                    await RunQpdfAsync([source, "--rotate=+" + job.Rotation + ":" + rotatePages, temp], cancellationToken);
                    results.Add(temp);
                    break;
                case PdfAction.Protect:
                    if (string.IsNullOrEmpty(job.NewPassword)) throw new ArgumentException(PdfText.T("Introduce una contraseña nueva.", "Enter a new password."));
                    var ownerPassword = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                    await RunQpdfAsync(["--encrypt", job.NewPassword, ownerPassword, "256", "--", source, temp], cancellationToken);
                    results.Add(temp);
                    break;
                case PdfAction.Unlock:
                    if (string.IsNullOrEmpty(job.Password)) throw new ArgumentException(PdfText.T("Introduce la contraseña actual.", "Enter the current password."));
                    await RunQpdfAsync(["--decrypt", source, temp], cancellationToken);
                    results.Add(temp);
                    break;
                case PdfAction.CompressLossless:
                case PdfAction.CompressImages:
                    var compression = new List<string> { "--compress-streams=y", "--recompress-flate", "--compression-level=9", "--object-streams=generate" };
                    if (job.Action == PdfAction.CompressImages) compression.AddRange(["--optimize-images", "--jpeg-quality=70"]);
                    compression.AddRange([source, temp]);
                    await RunQpdfAsync(compression, cancellationToken);
                    if (new FileInfo(temp).Length >= new FileInfo(source).Length)
                        throw new InvalidOperationException(PdfText.T("Este PDF no se puede reducir con el modo elegido.", "This PDF could not be made smaller with the selected mode."));
                    results.Add(temp);
                    break;
                case PdfAction.Crop:
                case PdfAction.Number:
                case PdfAction.Watermark:
                    await Task.Run(() => EditPages(job, source, temp, cancellationToken), cancellationToken);
                    results.Add(temp);
                    break;
                case PdfAction.ImagesToPdf:
                    await Task.Run(() => ImagesToPdf(inputs, temp, cancellationToken), cancellationToken);
                    results.Add(temp);
                    break;
                case PdfAction.PdfToJpg:
                case PdfAction.PdfToPng:
                    var exportPages = job.Pages is { Count: > 0 }
                        ? RequirePages(job.Pages, await GetPageCountAsync(source, cancellationToken: cancellationToken))
                        : Enumerable.Range(1, await GetPageCountAsync(source, cancellationToken: cancellationToken)).ToArray();
                    foreach (var page in exportPages)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var suffix = job.Action == PdfAction.PdfToJpg ? ".jpg" : ".png";
                        var output = Path.Combine(workspace, $"{baseName}-page-{page:000}" + suffix);
                        await Task.Run(() => RenderPage(source, page - 1, output, job.Action == PdfAction.PdfToJpg), cancellationToken);
                        results.Add(output);
                    }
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
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var result in results)
            {
                var destination = multi ? AvailablePath(job.Destination, Path.GetFileName(result)) : job.Destination;
                File.Move(result, destination);
                committed.Add(destination);
            }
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

    private static string AvailablePath(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        if (!File.Exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var index = 1; index < 10000; index++)
        {
            path = Path.Combine(folder, $"{stem} ({index}){extension}");
            if (!File.Exists(path)) return path;
        }
        throw new IOException(PdfText.T("No hay ningún nombre de salida libre.", "No free output filename is available."));
    }

    private static void EditPages(PdfJob job, string source, string destination, CancellationToken cancellationToken)
    {
        if (job.Action == PdfAction.Crop && job.CropPoints < 0) throw new ArgumentException(PdfText.T("El margen de recorte no puede ser negativo.", "Crop margin must be non-negative."));
        if (job.Action == PdfAction.Watermark && string.IsNullOrWhiteSpace(job.Text)) throw new ArgumentException(PdfText.T("Escribe el texto de la marca de agua.", "Enter watermark text."));
        if (job.Action is PdfAction.Number or PdfAction.Watermark && GlobalFontSettings.FontResolver is null)
            GlobalFontSettings.FontResolver = new WindowsFontResolver();
        using var pdf = PdfReader.Open(source, PdfDocumentOpenMode.Modify);
        var pages = job.Pages is { Count: > 0 } ? RequirePages(job.Pages, pdf.PageCount).ToHashSet() : null;
        for (var index = 0; index < pdf.PageCount; index++)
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
                continue;
            }
            using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            var font = new XFont("Segoe UI", job.Action == PdfAction.Number ? 10 : 30);
            if (job.Action == PdfAction.Number)
                graphics.DrawString((index + 1).ToString(), font, XBrushes.DarkSlateGray,
                    new XRect(0, page.Height.Point - 36, page.Width.Point, 24), XStringFormats.Center);
            else
                graphics.DrawString(job.Text!, font, XBrushes.LightGray,
                    new XRect(24, 0, page.Width.Point - 48, page.Height.Point), XStringFormats.Center);
        }
        pdf.Save(destination);
    }

    private static void ImagesToPdf(IEnumerable<string> images, string destination, CancellationToken cancellationToken)
    {
        using var pdf = new PdfSharp.Pdf.PdfDocument();
        foreach (var imagePath in images)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Path.GetExtension(imagePath).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png"))
                throw new ArgumentException(PdfText.T("Solo se admiten imágenes JPG y PNG.", "Only JPG and PNG images are accepted."));
            var normalized = Path.Combine(Path.GetDirectoryName(destination)!, Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (var source = new MagickImage(imagePath))
                {
                    source.AutoOrient();
                    source.Depth = 8;
                    source.Format = MagickFormat.Png32;
                    source.Write(normalized);
                }
                using var image = XImage.FromFile(normalized);
                var page = pdf.AddPage();
                page.Width = XUnit.FromPoint(image.PointWidth);
                page.Height = XUnit.FromPoint(image.PointHeight);
                using var graphics = XGraphics.FromPdfPage(page);
                graphics.DrawImage(image, 0, 0, page.Width.Point, page.Height.Point);
            }
            finally { try { File.Delete(normalized); } catch { } }
        }
        pdf.Save(destination);
    }

    private static async Task<string> RunQpdfAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var args = arguments.ToArray();
        var path = Environment.GetEnvironmentVariable("LOCALCONVERTER_QPDF");
        if (string.IsNullOrWhiteSpace(path)) path = Path.Combine(AppContext.BaseDirectory, "engine", "qpdf", "bin", "qpdf.exe");
        if (!File.Exists(path)) throw new FileNotFoundException(PdfText.T("Falta el motor local de PDF. Reinstala LocalConverter.", "The local PDF engine is missing. Reinstall LocalConverter."), path);
        var info = new ProcessStartInfo(path) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        string? responseFile = null;
        if (args.Any(argument => argument.StartsWith("--password=", StringComparison.Ordinal)
            || argument.StartsWith("--encryption-file-password=", StringComparison.Ordinal) || argument == "--encrypt"))
        {
            var folder = Path.Combine(Path.GetTempPath(), "LocalConverter");
            Directory.CreateDirectory(folder);
            responseFile = Path.Combine(folder, "qpdf-" + Guid.NewGuid().ToString("N") + ".args");
            if (args.Any(argument => argument.Contains('\n') || argument.Contains('\r')))
                throw new ArgumentException(PdfText.T("Los argumentos PDF no pueden contener saltos de línea.", "PDF arguments cannot contain line breaks."));
            await File.WriteAllLinesAsync(responseFile, args, new UTF8Encoding(false), cancellationToken);
            info.ArgumentList.Add("@" + responseFile);
        }
        else foreach (var argument in args) info.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(info) ?? throw new IOException(PdfText.T("No se pudo iniciar el motor PDF.", "Could not start the PDF engine."));
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            try { await process.WaitForExitAsync(cancellationToken); }
            catch (OperationCanceledException) { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
            var output = await stdout;
            var error = await stderr;
            if (process.ExitCode != 0)
            {
                var passwordError = error.Contains("password", StringComparison.OrdinalIgnoreCase);
                throw new InvalidDataException(passwordError
                    ? PdfText.T("La contraseña es incorrecta o falta.", "The password is missing or incorrect.")
                    : PdfText.T("No se pudo procesar el PDF. Comprueba que el archivo no esté dañado.",
                        string.IsNullOrWhiteSpace(error) ? "The PDF could not be processed." : error.Trim()));
            }
            return output;
        }
        finally { if (responseFile is not null) { try { File.Delete(responseFile); } catch { } } }
    }

    private sealed class WindowsFontResolver : IFontResolver
    {
        public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) => new("SegoeUI");
        public byte[]? GetFont(string faceName) => File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf"));
    }
}
