using System.Globalization;
using LocalConverter.Core;

namespace LocalConverter.Tests;

public sealed class LocalizationTests
{
    [Theory]
    [InlineData("en-US", "Convert files", "1 file", "Video and audio", "This file has no audio track.", "Progress", "Output")]
    [InlineData("es-ES", "Convertir archivos", "1 archivo", "Vídeo y audio", "Este archivo no tiene pista de audio.", "Progreso", "Salida")]
    [InlineData("fr-FR", "Convert files", "1 file", "Video and audio", "This file has no audio track.", "Progress", "Output")]
    public void TextUsesUiCultureWithEnglishFallback(string culture, string button, string count, string media, string noAudio, string progress, string target)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            Assert.Equal(button, AppText.ConvertFiles);
            Assert.Equal(count, AppText.FileCount(1));
            Assert.Equal(media, AppText.Media);
            Assert.Equal(noAudio, AppText.MediaNoAudio);
            Assert.Equal(progress, AppText.ProgressColumn);
            Assert.Equal(target, AppText.TargetColumn);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
