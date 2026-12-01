using System.Collections.Concurrent;
using System.Text.Json;

namespace LocalConverter.Core;

public sealed record ConversionFailure(string FileName, string Message);
public sealed record ExplorerConversionResult(int Converted, IReadOnlyList<ConversionFailure> Failures)
{
    public IReadOnlyList<ConversionWarning> Warnings { get; init; } = [];
    public IReadOnlyList<string> OutputPaths { get; init; } = [];
}

public static class ExplorerConversionService
{
    public static async Task<ExplorerConversionResult> ConvertAsync(string selectionFile, string target,
        CancellationToken cancellationToken = default)
    {
        target = target.ToLowerInvariant();
        if (!ConversionCatalog.AllTargets.Contains(target, StringComparer.Ordinal))
            throw new ArgumentException("Invalid conversion target.", nameof(target));
        var paths = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(selectionFile, cancellationToken)) ?? [];
        var eligible = paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path => ConversionCatalog.CanConvert(path, target))
            .ToArray();

        var failures = new ConcurrentBag<ConversionFailure>();
        var warnings = new ConcurrentBag<ConversionWarning>();
        var outputs = new ConcurrentBag<string>();
        var converted = 0;

        // Batch office documents into a single LibreOffice invocation when multiple documents are selected.
        var documents = eligible.Where(path => ConversionCatalog.Classify(path) == InputKind.Document).ToArray();
        var others = eligible.Where(path => ConversionCatalog.Classify(path) != InputKind.Document).ToArray();

        if (documents.Length > 1)
        {
            try
            {
                var batch = await ConversionService.ConvertDocumentBatchAsync(documents, target, cancellationToken);
                foreach (var (source, result) in batch)
                {
                    outputs.Add(result.Path);
                    foreach (var warning in result.Warnings)
                        warnings.Add(warning with { Message = Path.GetFileName(source) + ": " + warning.Message });
                    Interlocked.Increment(ref converted);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // Fall back to per-file processing so individual errors are isolated and reported cleanly.
                others = [.. others, .. documents];
            }
        }
        else if (documents.Length == 1)
        {
            others = [.. others, documents[0]];
        }

        var maxParallel = Math.Clamp(Environment.ProcessorCount, 2, 6);
        await Parallel.ForEachAsync(others, new ParallelOptions
        {
            MaxDegreeOfParallelism = maxParallel,
            CancellationToken = cancellationToken
        }, async (path, ct) =>
        {
            try
            {
                var result = await ConversionService.ConvertDetailedAsync(path, target, ct);
                outputs.Add(result.Path);
                foreach (var warning in result.Warnings)
                    warnings.Add(warning with { Message = Path.GetFileName(path) + ": " + warning.Message });
                Interlocked.Increment(ref converted);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                failures.Add(new ConversionFailure(Path.GetFileName(path), FriendlyError(ex)));
            }
        });

        return new ExplorerConversionResult(converted, failures.ToArray())
        {
            Warnings = warnings.ToArray(),
            OutputPaths = outputs.ToArray()
        };
    }

    public static string FriendlyError(Exception ex) => ex switch
    {
        FileNotFoundException missing when missing.FileName?.EndsWith("soffice.com", StringComparison.OrdinalIgnoreCase) == true
            || missing.FileName?.EndsWith("soffice.exe", StringComparison.OrdinalIgnoreCase) == true => AppText.EngineMissing,
        FileNotFoundException missing when missing.FileName?.EndsWith("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) == true
            || missing.FileName?.EndsWith("ffprobe.exe", StringComparison.OrdinalIgnoreCase) == true => AppText.MediaEngineMissing,
        FileNotFoundException => AppText.FileNotFound,
        NotSupportedException or TimeoutException or InvalidOperationException => ex.Message,
        _ => AppText.ConversionFailed
    };
}
