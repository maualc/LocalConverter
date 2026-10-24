using System.Text.Json;

namespace LocalConverter.Core;

public sealed record ConversionFailure(string FileName, string Message);
public sealed record ExplorerConversionResult(int Converted, IReadOnlyList<ConversionFailure> Failures)
{
    public IReadOnlyList<ConversionWarning> Warnings { get; init; } = [];
}

public static class ExplorerConversionService
{
    public static async Task<ExplorerConversionResult> ConvertAsync(string selectionFile, string target)
    {
        target = target.ToLowerInvariant();
        if (target is not ("jpg" or "png" or "webp" or "bmp" or "tiff" or "avif" or "pdf" or "docx" or "odt" or "rtf" or "txt" or "mp3"))
            throw new ArgumentException("Invalid conversion target.", nameof(target));
        var paths = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(selectionFile)) ?? [];
        var failures = new List<ConversionFailure>();
        var warnings = new List<ConversionWarning>();
        var converted = 0;

        foreach (var path in paths.Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!ConversionCatalog.CanConvert(path, target)) continue;
            try
            {
                var result = await ConversionService.ConvertDetailedAsync(path, target);
                warnings.AddRange(result.Warnings.Select(warning => warning with
                {
                    Message = Path.GetFileName(path) + ": " + warning.Message
                }));
                converted++;
            }
            catch (Exception ex)
            {
                failures.Add(new ConversionFailure(Path.GetFileName(path), FriendlyError(ex)));
            }
        }

        return new ExplorerConversionResult(converted, failures) { Warnings = warnings };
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
