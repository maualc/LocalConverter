namespace LocalConverter.Core;

public static class PdfPageSelection
{
    public static IReadOnlyList<int> Parse(string value, int pageCount)
    {
        if (pageCount < 1) throw new ArgumentOutOfRangeException(nameof(pageCount));
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException(PdfText.T("Selecciona al menos una página.", "Select at least one page."), nameof(value));
        var pages = new List<int>();
        var seen = new HashSet<int>();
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
                if (seen.Add(page)) pages.Add(page);
            }
        }
        return pages;
    }

    public static string ToQpdfRange(IEnumerable<int> pages)
    {
        var ordered = pages.ToArray();
        if (ordered.Length == 0) return string.Empty;
        var ranges = new List<string>();
        for (var index = 0; index < ordered.Length;)
        {
            var first = ordered[index];
            var last = first;
            while (index + 1 < ordered.Length && ordered[index + 1] == last + 1)
                last = ordered[++index];
            ranges.Add(first == last ? first.ToString() : $"{first}-{last}");
            index++;
        }
        return string.Join(',', ranges);
    }

    public static string Format(IEnumerable<int> pages)
    {
        var sorted = pages.Distinct().Order().ToArray();
        var ranges = new List<string>();
        for (var index = 0; index < sorted.Length;)
        {
            var first = sorted[index];
            var last = first;
            while (index + 1 < sorted.Length && sorted[index + 1] == last + 1) last = sorted[++index];
            ranges.Add(first == last ? first.ToString() : $"{first}-{last}");
            index++;
        }
        return string.Join(',', ranges);
    }
}
