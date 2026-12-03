using System.Globalization;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace LocalConverter.Core;

public enum InputKind { Unsupported, Image, Document, Pdf, Media }
public enum ImageOutput { Jpg, Png, Webp, Bmp, Tiff, Avif, Jxl, Ico }

public static class ConversionService
{
    public static async Task<ConversionResult> ConvertDetailedAsync(string source, string target,
        CancellationToken cancellationToken = default, IProgress<double>? progress = null,
        PdfDocxMode pdfDocxMode = PdfDocxMode.Editable, ImageConversionOptions? imageOptions = null,
        string? outputDirectory = null)
    {
        using var warnings = new WarningScope();
        var path = await ConvertAsync(source, target, cancellationToken, progress, pdfDocxMode, imageOptions, outputDirectory);
        return new ConversionResult(path, warnings.Warnings.ToArray());
    }

    public static InputKind Classify(string path) => ConversionCatalog.Classify(path);

    public static bool IsSameImageFormat(string source, ImageOutput output)
    {
        var extension = Path.GetExtension(source).ToLowerInvariant();
        return output switch
        {
            ImageOutput.Jpg => extension is ".jpg" or ".jpeg",
            ImageOutput.Png => extension == ".png",
            ImageOutput.Webp => extension == ".webp",
            ImageOutput.Bmp => extension == ".bmp",
            ImageOutput.Tiff => extension is ".tif" or ".tiff",
            ImageOutput.Jxl => extension == ".jxl",
            ImageOutput.Ico => extension == ".ico",
            _ => extension == ".avif"
        };
    }

    public static Task<string> ConvertAsync(string source, ImageOutput output, CancellationToken cancellationToken = default) =>
        ConvertAsync(source, output.ToString().ToLowerInvariant(), cancellationToken);

    public static async Task<string> ConvertAsync(string source, string target, CancellationToken cancellationToken = default,
        IProgress<double>? progress = null, PdfDocxMode pdfDocxMode = PdfDocxMode.Editable,
        ImageConversionOptions? imageOptions = null, string? outputDirectory = null)
    {
        if (!File.Exists(source)) throw new FileNotFoundException(AppText.FileNotFound, source);
        if (Classify(source) == InputKind.Image &&
            Enum.TryParse<ImageOutput>(target, true, out var selected) && IsSameImageFormat(source, selected))
            throw new InvalidOperationException(AppText.AlreadySameFormat);
        if (!ConversionCatalog.CanConvert(source, target)) throw new NotSupportedException(AppText.UnsupportedFormat);
        if (!string.IsNullOrWhiteSpace(outputDirectory)) Directory.CreateDirectory(outputDirectory);
        progress?.Report(0);
        return Classify(source) switch
        {
            InputKind.Image => await Task.Run(() => ImageConverter.Convert(
                source, Enum.Parse<ImageOutput>(target, true),
                imageOptions ?? new ImageConversionOptions(), progress, cancellationToken,
                (src, ext) => TemporarySibling(src, ext, outputDirectory),
                (tmp, src, ext) => MoveToAvailableName(tmp, src, ext, outputDirectory),
                TryDelete), cancellationToken),
            InputKind.Document => await ConvertDocumentAsync(source, target.ToLowerInvariant(), cancellationToken, progress, outputDirectory),
            InputKind.Pdf => await ConvertPdfAsync(source, target.ToLowerInvariant(), cancellationToken, progress, pdfDocxMode, outputDirectory),
            InputKind.Media => await MediaConverter.ConvertAsync(source, target.ToLowerInvariant(), cancellationToken, progress,
                (src, ext) => TemporarySibling(src, ext, outputDirectory),
                (tmp, src, ext) => MoveToAvailableName(tmp, src, ext, outputDirectory),
                TryDelete),
            _ => throw new NotSupportedException(AppText.UnsupportedFormat)
        };
    }

    /// <summary>
    /// Converts multiple office documents targeting the same output format and LibreOffice export filter
    /// in a single headless soffice invocation, avoiding repeated 2-4s cold-start penalties.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, ConversionResult>> ConvertDocumentBatchAsync(
        IReadOnlyList<string> sources, string target, CancellationToken cancellationToken = default,
        string? outputDirectory = null)
    {
        target = target.ToLowerInvariant();
        var results = new Dictionary<string, ConversionResult>(StringComparer.OrdinalIgnoreCase);
        if (sources.Count == 0) return results;
        if (sources.Count == 1)
        {
            results[sources[0]] = await ConvertDetailedAsync(sources[0], target, cancellationToken, outputDirectory: outputDirectory);
            return results;
        }
        if (!string.IsNullOrWhiteSpace(outputDirectory)) Directory.CreateDirectory(outputDirectory);
        var exe = ResolveLibreOfficeExecutable();

        // Group by filter (Writer/Impress/Calc) and split each group across a few soffice processes. Each process
        // converts its chunk sequentially, so running chunks side by side uses the extra cores of the machine.
        var chunks = sources
            .GroupBy(src => LibreOfficeExportFilter(src, target))
            .SelectMany(group => SplitForParallelOffice(group.ToArray()).Select(chunk => (Export: group.Key, Files: chunk)))
            .ToArray();
        var sync = new object();
        await Parallel.ForEachAsync(chunks, new ParallelOptions
        {
            MaxDegreeOfParallelism = MaxParallelOfficeProcesses,
            CancellationToken = cancellationToken
        }, async (chunk, ct) =>
        {
            var (export, files) = chunk;
            var chunkResults = new Dictionary<string, ConversionResult>(StringComparer.OrdinalIgnoreCase);
            var jobDir = Path.Combine(Path.GetTempPath(), "LocalConverter", Guid.NewGuid().ToString("N"));
            var stagingDir = Path.Combine(jobDir, "in");
            var outputDir = Path.Combine(jobDir, "out");
            Directory.CreateDirectory(stagingDir);
            Directory.CreateDirectory(outputDir);
            try
            {
                var stagedMap = new List<(string Original, string Staged, string Stem)>();
                for (var i = 0; i < files.Length; i++)
                {
                    var orig = files[i];
                    var stem = $"doc_{i:000}";
                    var staged = Path.Combine(stagingDir, stem + Path.GetExtension(orig));
                    File.Copy(orig, staged);
                    stagedMap.Add((orig, staged, stem));
                }

                var extension = "." + target;
                var timeout = TimeSpan.FromMinutes(Math.Clamp(2 + files.Length * 0.5, 2, 15));
                var completed = await RunLibreOfficeAsync(exe, export, outputDir, stagedMap.Select(item => item.Staged).ToArray(),
                    timeout, ct, () => stagedMap.Any(item => File.Exists(Path.Combine(outputDir, item.Stem + extension))));
                if (completed)
                {
                    foreach (var (original, _, stem) in stagedMap)
                    {
                        var expected = Path.Combine(outputDir, stem + extension);
                        if (File.Exists(expected) && new FileInfo(expected).Length > 0)
                        {
                            var finalPath = MoveToAvailableName(expected, original, extension, outputDirectory);
                            chunkResults[original] = new ConversionResult(finalPath, []);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            finally
            {
                try { Directory.Delete(jobDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            // Fallback individually for any file in the chunk that did not complete in the batch.
            foreach (var orig in files)
            {
                if (chunkResults.ContainsKey(orig)) continue;
                chunkResults[orig] = await ConvertDetailedAsync(orig, target, ct, outputDirectory: outputDirectory);
            }
            lock (sync)
            {
                foreach (var (key, value) in chunkResults) results[key] = value;
            }
        });
        return results;
    }

    /// <summary>Concurrent soffice processes for batches; each one holds 150-400 MB, so stay modest.</summary>
    private static int MaxParallelOfficeProcesses => Math.Clamp(Environment.ProcessorCount / 4, 1, 3);

    internal static IEnumerable<string[]> SplitForParallelOffice(string[] files)
    {
        // A warm soffice converts small documents in a fraction of its start-up time, so only split when each
        // process still gets a few documents. Chunks are capped at 25 files to keep command lines short.
        const int minimumPerProcess = 3;
        var processes = Math.Clamp(files.Length / minimumPerProcess, 1, MaxParallelOfficeProcesses);
        var size = Math.Min(25, (int)Math.Ceiling(files.Length / (double)processes));
        return files.Chunk(size);
    }

    private static async Task<string> ConvertPdfAsync(string source, string target, CancellationToken cancellationToken,
        IProgress<double>? progress, PdfDocxMode pdfDocxMode, string? outputDirectory)
    {
        if (target is "docx" or "odt" or "rtf")
        {
            var temporary = TemporarySibling(source, ".docx", outputDirectory);
            var ocrPdf = TemporarySibling(source, ".pdf", outputDirectory);
            string? converted = null;
            try
            {
                var input = source;
                if (target != "docx" || pdfDocxMode == PdfDocxMode.Editable)
                {
                    if (await PdfOcrService.CreateSearchableIfNeededAsync(source, ocrPdf, cancellationToken))
                    {
                        input = ocrPdf;
                    }
                }
                var mode = target == "docx" ? pdfDocxMode : PdfDocxMode.Editable;
                var layoutProgress = progress is null ? null : new InlineProgress(value => progress.Report(value * (target == "docx" ? 0.95 : 0.7)));
                await PdfDocxConverter.ConvertAsync(input, temporary, mode, cancellationToken, layoutProgress);
                converted = target == "docx" ? temporary : await ConvertDocumentAsync(temporary, target, cancellationToken,
                    progress is null ? null : new InlineProgress(value => progress.Report(0.7 + value * 0.25)), outputDirectory);
                cancellationToken.ThrowIfCancellationRequested();
                var result = MoveToAvailableName(converted, source, "." + target, outputDirectory);
                progress?.Report(1);
                return result;
            }
            finally { TryDelete(temporary); TryDelete(ocrPdf); if (converted is not null) TryDelete(converted); }
        }
        var jobDir = Path.Combine(Path.GetTempPath(), "LocalConverter", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(jobDir);
        try
        {
            var textPath = Path.Combine(jobDir, Path.GetFileNameWithoutExtension(source) + ".txt");
            var ocrPdf = Path.Combine(jobDir, "searchable.pdf");
            var input = source;
            if (await PdfOcrService.CreateSearchableIfNeededAsync(source, ocrPdf, cancellationToken))
            {
                input = ocrPdf;
            }
            var text = new StringBuilder();
            await Task.Run(() =>
            {
                using var pdf = PdfDocument.Open(input);
                var pageCount = pdf.NumberOfPages;
                foreach (var page in pdf.GetPages())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var pageText = ContentOrderTextExtractor.GetText(page).Trim();
                    if (pageText.Length > 0) text.AppendLine(pageText).AppendLine();
                    progress?.Report(0.05 + page.Number * 0.55 / pageCount);
                }
            }, cancellationToken);
            if (text.Length == 0) throw new InvalidOperationException(AppText.PdfHasNoText);
            await File.WriteAllTextAsync(textPath, text.ToString().TrimEnd() + Environment.NewLine, new UTF8Encoding(false), cancellationToken);
            if (target == "txt")
            {
                cancellationToken.ThrowIfCancellationRequested();
                var output = MoveToAvailableName(textPath, source, ".txt", outputDirectory);
                progress?.Report(1);
                return output;
            }
            var documentProgress = progress is null ? null : new InlineProgress(value => progress.Report(0.6 + value * 0.35));
            var converted = await ConvertDocumentAsync(textPath, target, cancellationToken, documentProgress, outputDirectory);
            progress?.Report(0.98);
            cancellationToken.ThrowIfCancellationRequested();
            var finalOutput = MoveToAvailableName(converted, source, "." + target, outputDirectory);
            progress?.Report(1);
            return finalOutput;
        }
        finally
        {
            try { Directory.Delete(jobDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string ResolveLibreOfficeExecutable()
    {
        var engineRoot = Environment.GetEnvironmentVariable("LOCALCONVERTER_SOFFICE");
        var exe = !string.IsNullOrWhiteSpace(engineRoot)
            ? engineRoot
            : Path.Combine(AppContext.BaseDirectory, "engine", "libreoffice", "program", "soffice.com");
        if (!File.Exists(exe))
        {
            var fallback = Path.ChangeExtension(exe, ".exe");
            if (File.Exists(fallback)) exe = fallback;
            else throw new FileNotFoundException(AppText.EngineMissing, exe);
        }
        return exe;
    }

    private static string LibreOfficeExportFilter(string source, string target)
    {
        var pdfFilter = Path.GetExtension(source).ToLowerInvariant() switch
        {
            ".pptx" or ".odp" => "impress_pdf_Export",
            ".xlsx" or ".ods" => "calc_pdf_Export",
            _ => "writer_pdf_Export"
        };
        return target switch
        {
            "pdf" => "pdf:" + pdfFilter,
            "docx" => "docx:Office Open XML Text",
            "odt" => "odt:writer8",
            "rtf" => "rtf:Rich Text Format",
            "txt" => "txt:Text (encoded):UTF8",
            _ => throw new NotSupportedException(AppText.UnsupportedFormat)
        };
    }

    private static List<string> BuildLibreOfficeArgs(string profileDir, string export, string outputDir, IEnumerable<string> inputs)
    {
        var arguments = new List<string>
        {
            "-env:UserInstallation=" + new Uri(profileDir + Path.DirectorySeparatorChar).AbsoluteUri,
            "--headless", "--invisible", "--nologo", "--nodefault",
            "--nofirststartwizard", "--nolockcheck", "--norestore", "--nocrashreport",
            "--convert-to", export, "--outdir", outputDir
        };
        arguments.AddRange(inputs);
        return arguments;
    }

    private static async Task<string> ConvertDocumentAsync(string source, string target, CancellationToken cancellationToken,
        IProgress<double>? progress, string? outputDirectory = null)
    {
        var exe = ResolveLibreOfficeExecutable();
        var jobDir = Path.Combine(Path.GetTempPath(), "LocalConverter", Guid.NewGuid().ToString("N"));
        var outputDir = Path.Combine(jobDir, "output");
        Directory.CreateDirectory(outputDir);
        try
        {
            var export = LibreOfficeExportFilter(source, target);
            var extension = "." + target;
            var expected = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(source) + extension);
            progress?.Report(0.1);
            var converted = await RunLibreOfficeAsync(exe, export, outputDir, [source], TimeSpan.FromMinutes(2),
                cancellationToken, () => File.Exists(expected));
            if (!converted) throw new InvalidOperationException(AppText.DocumentFailed);
            progress?.Report(0.9);
            cancellationToken.ThrowIfCancellationRequested();
            var output = MoveToAvailableName(expected, source, extension, outputDirectory);
            progress?.Report(1);
            return output;
        }
        finally
        {
            try { Directory.Delete(jobDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Runs soffice with a pooled, already initialized profile. When a reused profile fails, the profile is discarded
    /// and the conversion is retried once with a fresh one so a damaged profile never turns into a conversion error.
    /// </summary>
    private static async Task<bool> RunLibreOfficeAsync(string exe, string export, string outputDir, IReadOnlyList<string> inputs,
        TimeSpan timeout, CancellationToken cancellationToken, Func<bool> succeeded)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var profile = attempt == 0
                ? LibreOfficeProfilePool.Acquire(exe)
                : LibreOfficeProfilePool.ProfileLease.Temporary();
            ProcessResult result;
            try
            {
                result = await ExternalProcess.RunAsync(exe, BuildLibreOfficeArgs(profile.Directory, export, outputDir, inputs),
                    cancellationToken, timeout);
            }
            catch (TimeoutException)
            {
                profile.Discard();
                throw new TimeoutException(AppText.ConversionTimedOut);
            }
            catch
            {
                profile.Discard();
                throw;
            }
            if (result.ExitCode == 0 && succeeded()) return true;
            if (!profile.IsPooled) return false;
            profile.Discard();
            if (!profile.Reused) return false;
        }
        return false;
    }

    private static string TemporarySibling(string source, string extension, string? outputDirectory = null) =>
        Path.Combine(string.IsNullOrWhiteSpace(outputDirectory) ? Path.GetDirectoryName(source)! : outputDirectory,
            $".localconverter-{Guid.NewGuid():N}{extension}");

    private static string MoveToAvailableName(string temp, string source, string extension, string? outputDirectory = null)
    {
        var folder = string.IsNullOrWhiteSpace(outputDirectory) ? Path.GetDirectoryName(source)! : outputDirectory;
        var stem = Path.GetFileNameWithoutExtension(source);
        for (var index = 0; index < 10000; index++)
        {
            var suffix = index == 0 ? "" : $" ({index})";
            var path = Path.Combine(folder, stem + suffix + extension);
            if (File.Exists(path)) continue;
            try { File.Move(temp, path); return path; }
            catch (IOException) when (File.Exists(path)) { }
        }
        throw new IOException(AppText.NoAvailableName);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private sealed class InlineProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
