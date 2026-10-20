using System.Globalization;

namespace LocalConverter.Core;

public static class PdfText
{
    public static string T(string spanish, string english) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? spanish : english;
}
