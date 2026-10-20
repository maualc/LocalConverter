namespace LocalConverter.Core;

public static class PdfPageSelection
{
    public static IReadOnlyList<int> Parse(string value, int pageCount)
    {
        if (pageCount < 1) throw new ArgumentOutOfRangeException(nameof(pageCount));
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException(PdfText.T("Selecciona al menos una página.", "Select at least one page."), nameof(value));
        var pages = new List<int>();
        foreach (var part in value.Split(',', StringSplitOptions.TrimEntries))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length is < 1 or > 2 || !int.TryParse(ends[0], out var first)
                || first < 1 || first > pageCount)
                throw new ArgumentException(PdfText.T($"Rango de páginas no válido: {part}", $"Invalid page range: {part}"), nameof(value));
            var last = first;
            if (ends.Length == 2 && (!int.TryParse(ends[1], out last) || last < first || last > pageCount))
                throw new ArgumentException(PdfText.T($"Rango de páginas no válido: {part}", $"Invalid page range: {part}"), nameof(value));
            for (var page = first; page <= last; page++)
            {
                if (!pages.Contains(page)) pages.Add(page);
            }
        }
        return pages;
    }

    public static string ToQpdfRange(IEnumerable<int> pages) => string.Join(',', pages);
}
