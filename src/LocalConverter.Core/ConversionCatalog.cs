using System.Reflection;

namespace LocalConverter.Core;

public static class ConversionCatalog
{
    private sealed record Route(InputKind Kind, string[] Targets);
    private static readonly IReadOnlyDictionary<string, Route> Routes = Load();
    public static IReadOnlyList<string> ImageTargets { get; } = ["jpg", "png", "webp", "bmp", "tiff", "avif", "jxl", "ico"];
    public static IReadOnlyList<string> DocumentTargets { get; } = ["pdf", "docx", "odt", "rtf", "txt"];
    public static IReadOnlyList<string> MediaTargets { get; } = ["mp3", "wav", "flac", "m4a", "ogg", "mp4", "webm", "mkv", "gif"];
    public static IReadOnlyList<string> AllTargets { get; } = [.. ImageTargets, .. DocumentTargets, .. MediaTargets];
    public static IReadOnlyList<string> SupportedExtensions { get; } = Routes.Keys.ToArray();
    public static string FileDialogFilter => string.Join(';', SupportedExtensions.Select(extension => "*" + extension));

    public static InputKind Classify(string path) =>
        Routes.TryGetValue(Path.GetExtension(path).ToLowerInvariant(), out var route) ? route.Kind : InputKind.Unsupported;

    public static bool CanConvert(string path, string target) =>
        Routes.TryGetValue(Path.GetExtension(path).ToLowerInvariant(), out var route)
        && route.Targets.Contains(target.ToLowerInvariant(), StringComparer.Ordinal);

    public static IReadOnlyList<string> TargetsFor(string path) =>
        Routes.TryGetValue(Path.GetExtension(path).ToLowerInvariant(), out var route)
            ? route.Targets
            : [];

    private static IReadOnlyDictionary<string, Route> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("LocalConverter.Core.conversion-formats.txt")
            ?? throw new InvalidOperationException("The conversion catalog is missing.");
        using var reader = new StreamReader(stream);
        var routes = new Dictionary<string, Route>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
            var parts = line.Split('|');
            if (parts.Length != 3 || !parts[0].StartsWith('.') || parts[0] != parts[0].ToLowerInvariant())
                throw new InvalidDataException("Invalid conversion catalog entry: " + line);
            var kind = parts[1] switch { "image" => InputKind.Image, "document" => InputKind.Document, "pdf" => InputKind.Pdf, "media" => InputKind.Media, _ => InputKind.Unsupported };
            var targets = parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (kind == InputKind.Unsupported || targets.Length == 0 || !routes.TryAdd(parts[0], new Route(kind, targets)))
                throw new InvalidDataException("Invalid conversion catalog entry: " + line);
        }
        return routes;
    }
}
