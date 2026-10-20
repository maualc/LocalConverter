using System.Globalization;
using LocalConverter.Core;

namespace LocalConverter.Tests;

public sealed class LocalizationTests
{
    [Theory]
    [InlineData("en-US", "Convert files", "1 file", "Video", "This MP4 has no audio track.", "Progress")]
    [InlineData("es-ES", "Convertir archivos", "1 archivo", "Vídeo", "Este MP4 no tiene pista de audio.", "Progreso")]
    [InlineData("fr-FR", "Convert files", "1 file", "Video", "This MP4 has no audio track.", "Progress")]
    public void TextUsesUiCultureWithEnglishFallback(string culture, string button, string count, string media, string noAudio, string progress)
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
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
