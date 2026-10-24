using System.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace LocalConverter.Core;

internal sealed record PdfLayoutLine(IReadOnlyList<Letter> Letters, double Left, double Baseline,
    double Width, double FontSize, int Container)
{
    internal string Text => PdfPageLayout.TextOf(Letters);
}

internal sealed record PdfLayoutTable(IReadOnlyList<IReadOnlyList<PdfLayoutLine>> Rows, double Right);

internal sealed record PdfPageLayout(Page Page, IReadOnlyList<PdfLayoutLine> Lines)
{
    internal IEnumerable<PdfLayoutLine> ReadingLines()
    {
        var regions = Page.Paths.Where(path => path.IsFilled).Select(path => path.GetBoundingRectangle())
            .Where(box => box is not null && box.Value.Width >= 80 && box.Value.Height >= 40 &&
                box.Value.Width * box.Value.Height < Page.Width * Page.Height * 0.6)
            .Select(box => box!.Value).OrderBy(box => box.Width * box.Height).ToArray();
        return Lines.Select((line, index) =>
            {
                var region = Array.FindIndex(regions, box => line.Left >= box.Left - 1 &&
                    line.Left + line.Width <= box.Right + 1 && line.Baseline >= box.Bottom && line.Baseline <= box.Top);
                return (Line: line, Key: region < 0 ? -index - 1 : region);
            })
            .GroupBy(item => item.Key)
            .OrderByDescending(group => group.Max(item => item.Line.Baseline))
            .ThenBy(group => group.Min(item => item.Line.Left))
            .SelectMany(group => group.OrderByDescending(item => item.Line.Baseline)
                .ThenBy(item => item.Line.Left).Select(item => item.Line));
    }

    internal IReadOnlyList<PdfLayoutTable> FindAlignedTables()
    {
        var rows = Lines.GroupBy(line => Math.Round(line.Baseline, 1))
            .OrderByDescending(group => group.Key)
            .Select(group => (IReadOnlyList<PdfLayoutLine>)group.OrderBy(line => line.Left).ToArray())
            .Where(row => row.Count >= 3 && row.Zip(row.Skip(1)).All(pair =>
                pair.First.Left + pair.First.Width < pair.Second.Left - 2)).ToArray();
        var tables = new List<PdfLayoutTable>();
        var current = new List<IReadOnlyList<PdfLayoutLine>>();
        void Flush()
        {
            if (current.Count >= 3)
            {
                var lastRight = current.Max(row => row[^1].Left + row[^1].Width);
                var background = Page.Paths.Where(path => path.IsFilled).Select(path => path.GetBoundingRectangle())
                    .Where(box => box is not null && box.Value.Left <= current[0][0].Left &&
                        box.Value.Right >= lastRight && box.Value.Height < 80 &&
                        box.Value.Bottom <= current[0][0].Baseline && box.Value.Top >= current[0][0].Baseline)
                    .OrderBy(box => box!.Value.Width).FirstOrDefault();
                tables.Add(new PdfLayoutTable(current.ToArray(), background?.Right ?? lastRight + 8));
            }
            current.Clear();
        }
        foreach (var row in rows)
        {
            if (current.Count > 0)
            {
                var previous = current[^1];
                if (row.Count != previous.Count || previous[0].Baseline - row[0].Baseline > 72 ||
                    row.Zip(previous).Any(pair => Math.Abs(pair.First.Left - pair.Second.Left) > 2) ||
                    Lines.Any(line => line.Baseline < previous[0].Baseline - 1 &&
                        line.Baseline > row[0].Baseline + 1)) Flush();
            }
            current.Add(row);
        }
        Flush();
        return tables;
    }

    internal static bool CanPosition(Page page) => page.Rotation.Value == 0 &&
        page.Letters.All(letter => (int)letter.RenderingMode < 3);

    internal static bool NeedsPositionedLayout(Page page) => CanPosition(page) &&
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
