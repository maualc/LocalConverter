namespace LocalConverter.Core;

public sealed record ImageConversionOptions(
    int Quality = 90,
    bool Lossless = false,
    bool KeepMetadata = true,
    bool PreserveHighBitDepth = true,
    string JpegBackground = "#FFFFFF")
{
    public void Validate()
    {
        if (Quality is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(Quality));
        if (!System.Text.RegularExpressions.Regex.IsMatch(JpegBackground, "^#[0-9A-Fa-f]{6}$"))
            throw new ArgumentException("JPG background must be an RGB hex color.", nameof(JpegBackground));
    }
}
