namespace LocalConverter.Core;

public sealed record ConversionWarning(string Code, string Message);
public sealed record ConversionResult(string Path, IReadOnlyList<ConversionWarning> Warnings);
public sealed record PdfOperationResult(IReadOnlyList<string> Paths, IReadOnlyList<ConversionWarning> Warnings);

internal sealed class WarningScope : IDisposable
{
    private static readonly AsyncLocal<List<ConversionWarning>?> Current = new();
    private readonly List<ConversionWarning>? _previous;
    internal List<ConversionWarning> Warnings { get; } = [];

    internal WarningScope()
    {
        _previous = Current.Value;
        Current.Value = Warnings;
    }

    internal static void Add(string code, string message) => Current.Value?.Add(new ConversionWarning(code, message));

    public void Dispose() => Current.Value = _previous;
}
