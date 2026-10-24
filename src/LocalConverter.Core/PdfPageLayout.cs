using System.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace LocalConverter.Core;

internal sealed record PdfLayoutLine(IReadOnlyList<Letter> Letters, double Left, double Baseline,
    double Width, double FontSize, int Container)
{
    internal string Text => PdfPageLayout.TextOf(Letters);
}

internal sealed record PdfPageLayout(Page Page, IReadOnlyList<PdfLayoutLine> Lines)
{
    internal static bool NeedsPositionedLayout(Page page) => page.Rotation.Value == 0 &&
        (page.Paths.Count(path => path.IsFilled) >= 12 ||
         page.Paths.Count(path => path.Any(subpath => subpath.Commands.Any(command =>
             command is PdfSubpath.CubicBezierCurve or PdfSubpath.QuadraticBezierCurve))) >= 4);

    internal static PdfPageLayout Analyze(Page page, CancellationToken cancellationToken)
    {
        var containers = page.Paths.Where(path => path.IsFilled).Select(path => path.GetBoundingRectangle())
            .Where(box => box is not null).Select(box => box!.Value)
            .OrderBy(box => box.Width * box.Height).ToArray();
        int ContainerOf(Letter letter) => Array.FindIndex(containers, box =>
            letter.StartBaseLine.X >= box.Left && letter.StartBaseLine.X <= box.Right &&
            letter.StartBaseLine.Y >= box.Bottom && letter.StartBaseLine.Y <= box.Top);
        var lines = new List<PdfLayoutLine>();
        // Baselines are clustered by tolerance, not rounded into arbitrary bins.
        var rows = new List<List<Letter>>();
        foreach (var letter in page.Letters.OrderByDescending(letter => letter.StartBaseLine.Y))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = rows.LastOrDefault();
            if (row is null || Math.Abs(row[0].StartBaseLine.Y - letter.StartBaseLine.Y) > 0.8)
                rows.Add(row = []);
            row.Add(letter);
        }
        foreach (var row in rows)
        {
            var segment = new List<Letter>();
            var container = -1;
            void Flush()
            {
                if (segment.Any(letter => !string.IsNullOrWhiteSpace(letter.Value)))
                {
                    var left = segment.Min(letter => letter.StartBaseLine.X);
                    lines.Add(new PdfLayoutLine(segment.ToArray(), left, segment[0].StartBaseLine.Y,
                        segment.Max(letter => letter.StartBaseLine.X + letter.Width) - left,
                        segment.Max(letter => letter.PointSize), container));
                }
                segment.Clear();
            }
            foreach (var letter in row.OrderBy(letter => letter.StartBaseLine.X))
            {
                var nextContainer = ContainerOf(letter);
                if (segment.Count > 0 && (nextContainer != container ||
                    letter.StartBaseLine.X - (segment[^1].StartBaseLine.X + segment[^1].Width) >
                    Math.Max(letter.PointSize, segment[^1].PointSize) * 1.5)) Flush();
                container = nextContainer;
                segment.Add(letter);
            }
            Flush();
        }
        return new PdfPageLayout(page, lines);
    }

    internal static string TextOf(IReadOnlyList<Letter> letters)
    {
        var text = new StringBuilder();
        Letter? previous = null;
        foreach (var letter in letters)
        {
            if (previous is not null && text.Length > 0 && !char.IsWhiteSpace(text[^1]) &&
                !string.IsNullOrWhiteSpace(letter.Value) &&
                letter.StartBaseLine.X - previous.StartBaseLine.X - previous.Width > letter.PointSize * 0.15)
                text.Append(' ');
            text.Append(letter.Value);
            previous = letter;
        }
        return text.ToString().Trim();
    }
}
