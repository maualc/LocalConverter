using System.IO;
using System.Text.Json;
using System.Windows;

namespace LocalConverter.App;

public sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LocalConverter", "settings.json");

    public string ImageFormat { get; set; } = "JPG";
    public string DocumentFormat { get; set; } = "PDF";
    public string MediaFormat { get; set; } = "MP3";
    public int PdfDocxModeIndex { get; set; }
    public int ImageQuality { get; set; } = 90;
    public bool ImageLossless { get; set; }
    public bool ImageKeepMetadata { get; set; } = true;
    public bool ImageKeepDepth { get; set; } = true;
    public string JpegBackground { get; set; } = "#FFFFFF";
    public string? OutputDirectory { get; set; }
    public string Language { get; set; } = AppLanguage.SystemCode;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public static void CopyWindowBounds(Window from, Window to)
    {
        if (double.IsFinite(from.Left) && double.IsFinite(from.Top))
        {
            to.WindowStartupLocation = WindowStartupLocation.Manual;
            to.Left = from.Left;
            to.Top = from.Top;
        }
    }
}
