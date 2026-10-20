using System.Globalization;
using LocalConverter.Core;

namespace LocalConverter.Tests;

public sealed class LocalizationTests
{
    [Theory]
    [InlineData("en-US", "Convert files", "1 file")]
    [InlineData("es-ES", "Convertir archivos", "1 archivo")]
    [InlineData("fr-FR", "Convert files", "1 file")]
    public void TextUsesUiCultureWithEnglishFallback(string culture, string button, string count)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            Assert.Equal(button, AppText.ConvertFiles);
            Assert.Equal(count, AppText.FileCount(1));
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
