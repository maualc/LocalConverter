using System.Text.Json;

namespace LocalConverter.Core;

public sealed record ConversionFailure(string FileName, string Message);
public sealed record ExplorerConversionResult(int Converted, IReadOnlyList<ConversionFailure> Failures);

public static class ExplorerConversionService
{
    public static async Task<ExplorerConversionResult> ConvertAsync(string selectionFile, string target)
    {
        var output = target.ToLowerInvariant() switch
        {
            "jpg" => ImageOutput.Jpg,
            "png" => ImageOutput.Png,
            "webp" => ImageOutput.Webp,
            "pdf" => (ImageOutput?)null,
            _ => throw new ArgumentException("Invalid conversion target.", nameof(target))
        };
        var paths = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(selectionFile)) ?? [];
        var failures = new List<ConversionFailure>();
        var converted = 0;

        foreach (var path in paths.Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var kind = ConversionService.Classify(path);
            if (output is null ? kind != InputKind.Document : kind != InputKind.Image) continue;
            if (output is ImageOutput imageOutput && ConversionService.IsSameImageFormat(path, imageOutput)) continue;
            try
            {
                await ConversionService.ConvertAsync(path, output ?? ImageOutput.Jpg);
                converted++;
            }
            catch (Exception ex)
            {
                failures.Add(new ConversionFailure(Path.GetFileName(path), FriendlyError(ex)));
            }
        }

        return new ExplorerConversionResult(converted, failures);
    }

    public static string FriendlyError(Exception ex) => ex switch
    {
        FileNotFoundException missing when missing.FileName?.EndsWith("soffice.com", StringComparison.OrdinalIgnoreCase) == true
            || missing.FileName?.EndsWith("soffice.exe", StringComparison.OrdinalIgnoreCase) == true => AppText.EngineMissing,
        FileNotFoundException => AppText.FileNotFound,
        NotSupportedException or TimeoutException or InvalidOperationException => ex.Message,
        _ => AppText.ConversionFailed
    };
}
