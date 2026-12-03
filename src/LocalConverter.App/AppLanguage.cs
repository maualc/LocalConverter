using System.Globalization;
using System.Windows.Controls;

namespace LocalConverter.App;

public sealed record LanguageOption(string Code, string Label);

public static class AppLanguage
{
    public const string SystemCode = "system";
    public const string SpanishCode = "es";
    public const string EnglishCode = "en";

    private static readonly CultureInfo SystemUiCulture = CultureInfo.CurrentUICulture;

    public static string CurrentCode { get; private set; } = SystemCode;

    public static string Normalize(string? code) => code?.Trim().ToLowerInvariant() switch
    {
        SpanishCode => SpanishCode,
        EnglishCode => EnglishCode,
        _ => SystemCode
    };

    public static CultureInfo ResolveCulture(string? code, CultureInfo? systemFallback = null) => Normalize(code) switch
    {
        SpanishCode => CultureInfo.GetCultureInfo("es"),
        EnglishCode => CultureInfo.GetCultureInfo("en"),
        _ => systemFallback ?? SystemUiCulture
    };

    public static void Apply(string? code, CultureInfo? systemFallback = null)
    {
        CurrentCode = Normalize(code);
        var culture = ResolveCulture(CurrentCode, systemFallback);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
    }

    public static void ApplySaved() => Apply(AppSettings.Load().Language);

    public static void SaveAndApply(string? code)
    {
        Apply(code);
        var settings = AppSettings.Load();
        settings.Language = CurrentCode;
        settings.Save();
    }

    public static IReadOnlyList<LanguageOption> BuildOptions() =>
    [
        new(SystemCode, PdfUiText.T("Idioma del sistema", "System language")),
        new(SpanishCode, "Español"),
        new(EnglishCode, "English")
    ];

    public static void PopulateSelector(ComboBox selector)
    {
        var options = BuildOptions();
        selector.ItemsSource = options;
        selector.DisplayMemberPath = nameof(LanguageOption.Label);
        selector.SelectedItem = options.FirstOrDefault(o => o.Code == CurrentCode) ?? options[0];
        selector.ToolTip = PdfUiText.T("Idioma de la aplicación", "App language");
    }
}
