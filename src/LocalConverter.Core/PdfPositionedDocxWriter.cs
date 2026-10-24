using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SkiaSharp;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;
using V = DocumentFormat.OpenXml.Vml;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace LocalConverter.Core;

internal static class PdfPositionedDocxWriter
{
    private static string Pt(double value) => value.ToString("0.###", CultureInfo.InvariantCulture) + "pt";

    internal static void Write(PdfPageLayout layout, MainDocumentPart main, Body body, double scale,
        ref uint drawingId, CancellationToken cancellationToken)
    {
        var page = layout.Page;
        var anchorParagraph = new Paragraph(new ParagraphProperties(new SpacingBetweenLines
            { Before = "0", After = "0", Line = "1", LineRule = LineSpacingRuleValues.Exact }));
        body.Append(anchorParagraph);
        if (page.Paths.Count > 0 || page.GetImages().Any())
        {
            using var background = RenderGraphics(page, cancellationToken);
            var drawing = PdfDocxConverter.CreateImage(main, background, page.Width * scale, page.Height * scale, drawingId++);
            var inline = drawing.GetFirstChild<DW.Inline>()!;
            var floating = new DW.Anchor(new DW.SimplePosition { X = 0, Y = 0 },
                new DW.HorizontalPosition(new DW.PositionOffset("0")) { RelativeFrom = DW.HorizontalRelativePositionValues.Page },
                new DW.VerticalPosition(new DW.PositionOffset("0")) { RelativeFrom = DW.VerticalRelativePositionValues.Page },
                inline.Extent!.CloneNode(true), new DW.WrapNone(), inline.DocProperties!.CloneNode(true),
                inline.GetFirstChild<DocumentFormat.OpenXml.Drawing.Graphic>()!.CloneNode(true))
            {
                DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U,
                SimplePos = false, RelativeHeight = 0U, BehindDoc = true, Locked = false,
                LayoutInCell = true, AllowOverlap = true
            };
            inline.Remove();
            drawing.Append(floating);
            anchorParagraph.Append(new Run(drawing));
        }
        var tables = layout.FindAlignedTables();
        var tableLines = tables.SelectMany(table => table.Rows.SelectMany(row => row)).ToHashSet();
        var tableStarts = tables.ToDictionary(table => table.Rows[0][0]);
        var reading = layout.ReadingLines().ToArray();
        for (var index = 0; index < reading.Length; index++)
        {
            var line = reading[index];
            cancellationToken.ThrowIfCancellationRequested();
            if (tableStarts.TryGetValue(line, out var table))
            {
                var first = table.Rows[0][0];
                var rowGap = table.Rows[0][0].Baseline - table.Rows[1][0].Baseline;
                var tableHeight = (first.Baseline - table.Rows[^1][0].Baseline + rowGap) * scale + 30;
                var content = new TextBoxContent(CreateTable(table, scale), new Paragraph());
                anchorParagraph.Append(new Run(new Picture(Box(content, first.Left * scale,
                    (page.Height - first.Baseline - first.FontSize) * scale,
                    (table.Right - first.Left) * scale, tableHeight, drawingId++))));
            }
            if (tableLines.Contains(line)) continue;
            var block = new List<PdfLayoutLine> { line };
            while (index + 1 < reading.Length && !tableLines.Contains(reading[index + 1]) &&
                CanJoin(block[^1], reading[index + 1]) && (block.Count < 2 ||
                    Math.Abs((block[0].Baseline - block[1].Baseline) -
                        (block[^1].Baseline - reading[index + 1].Baseline)) < 0.8))
                block.Add(reading[++index]);
            var size = line.FontSize * scale;
            var left = line.Left * scale;
            var top = (page.Height - line.Baseline) * scale - size;
            var width = Math.Min(page.Width * scale - left, block.Max(item => item.Width) * scale + size * 1.5);
            var lineHeight = block.Count > 1 ? (block[0].Baseline - block[1].Baseline) * scale : size * 1.3;
            var paragraph = new Paragraph(new ParagraphProperties(new SpacingBetweenLines
            {
                Before = "0", After = "0", Line = Math.Max(1, (int)Math.Round(lineHeight * 20)).ToString(CultureInfo.InvariantCulture),
                LineRule = LineSpacingRuleValues.Exact
            }));
            foreach (var blockLine in block)
            {
                if (blockLine != line) paragraph.Append(new Run(new Break()));
                AppendText(paragraph, blockLine, scale);
            }
            var height = (line.Baseline - block[^1].Baseline) * scale + Math.Max(30, size * 2);
            var shape = Box(new TextBoxContent(paragraph), left, top, width, height, drawingId++);
            anchorParagraph.Append(new Run(new Picture(shape)));
        }
    }

    private static bool CanJoin(PdfLayoutLine first, PdfLayoutLine second) =>
        first.Container == second.Container && Math.Abs(first.Left - second.Left) < 1 &&
        Math.Abs(first.FontSize - second.FontSize) < 0.1 &&
        first.Letters[0].FontName == second.Letters[0].FontName &&
        first.Baseline - second.Baseline > first.FontSize &&
        first.Baseline - second.Baseline < first.FontSize * 2;

    private static V.Shape Box(TextBoxContent content, double left, double top, double width, double height, uint id) =>
        new(new V.TextBox(content) { Inset = "0,0,0,0" })
        {
            Id = "lc_text_" + id, Filled = false, Stroked = false,
            Style = $"position:absolute;margin-left:{Pt(left)};margin-top:{Pt(Math.Max(0, top))};" +
                $"width:{Pt(Math.Max(1, width))};height:{Pt(height)};z-index:1;" +
                "mso-position-horizontal-relative:page;mso-position-vertical-relative:page;mso-wrap-style:none"
        };

    private static Table CreateTable(PdfLayoutTable item, double scale)
    {
        var columns = item.Rows[0];
        var widths = columns.Select((line, index) =>
            (index + 1 < columns.Count ? columns[index + 1].Left : item.Right) - line.Left).ToArray();
        var table = new Table(new TableProperties(new TableWidth
            { Type = TableWidthUnitValues.Dxa, Width = ((int)((item.Right - columns[0].Left) * scale * 20)).ToString(CultureInfo.InvariantCulture) },
            new TableLayout { Type = TableLayoutValues.Fixed }));
        table.Append(new TableGrid(widths.Select(width => new GridColumn
            { Width = ((int)(width * scale * 20)).ToString(CultureInfo.InvariantCulture) })));
        for (var index = 0; index < item.Rows.Count; index++)
        {
            var lines = item.Rows[index];
            var gap = index + 1 < item.Rows.Count ? lines[0].Baseline - item.Rows[index + 1][0].Baseline :
                item.Rows[index - 1][0].Baseline - lines[0].Baseline;
            var row = new TableRow(new TableRowProperties(new CantSplit(), new TableRowHeight
                { Val = (uint)Math.Max(1, Math.Round(gap * scale * 20)), HeightType = HeightRuleValues.Exact }));
            for (var column = 0; column < lines.Count; column++)
            {
                var paragraph = new Paragraph(new ParagraphProperties(new SpacingBetweenLines
                    { Before = "0", After = "0", Line = ((int)(lines[column].FontSize * scale * 26)).ToString(CultureInfo.InvariantCulture),
                        LineRule = LineSpacingRuleValues.Exact }));
                AppendText(paragraph, lines[column], scale);
                row.Append(new TableCell(new TableCellProperties(new TableCellWidth
                    { Type = TableWidthUnitValues.Dxa, Width = ((int)(widths[column] * scale * 20)).ToString(CultureInfo.InvariantCulture) },
                    new TableCellMargin(new TopMargin { Width = "0", Type = TableWidthUnitValues.Dxa },
                        new LeftMargin { Width = "0", Type = TableWidthUnitValues.Dxa },
                        new BottomMargin { Width = "0", Type = TableWidthUnitValues.Dxa },
                        new RightMargin { Width = "0", Type = TableWidthUnitValues.Dxa })), paragraph));
            }
            table.Append(row);
        }
        return table;
    }

    private static void AppendText(Paragraph paragraph, PdfLayoutLine line, double scale)
    {
        Letter? previous = null;
        var text = new StringBuilder();
        Letter? style = null;
        void Flush()
        {
            if (text.Length == 0) return;
            paragraph.Append(PdfDocxConverter.StyledRun(text.ToString(), style, scale));
            text.Clear();
        }
        foreach (var letter in line.Letters)
        {
            if (style is not null && (style.FontName != letter.FontName ||
                Math.Abs(style.PointSize - letter.PointSize) > 0.01 || !Equals(style.Color, letter.Color))) Flush();
            if (previous is not null && !string.IsNullOrWhiteSpace(previous.Value) &&
                !string.IsNullOrWhiteSpace(letter.Value) &&
                letter.StartBaseLine.X - previous.StartBaseLine.X - previous.Width > letter.PointSize * 0.15)
                text.Append(' ');
            style = letter;
            text.Append(letter.Value);
            previous = letter;
        }
        Flush();
    }

    private static MemoryStream RenderGraphics(Page page, CancellationToken cancellationToken)
    {
        // Render only graphics, never the source text: the text remains editable above this layer.
        var pixelsPerPoint = Math.Min(2.5, 4096 / Math.Max(page.Width, page.Height));
        using var bitmap = new SKBitmap(Math.Max(1, (int)Math.Ceiling(page.Width * pixelsPerPoint)),
            Math.Max(1, (int)Math.Ceiling(page.Height * pixelsPerPoint)));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale((float)pixelsPerPoint);
        foreach (var path in page.Paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (path.IsClipping || (!path.IsFilled && !path.IsStroked)) continue;
            using var drawing = SKPath.ParseSvgPathData(PathData(path, page.Height));
            if (drawing is null) continue;
            drawing.FillType = path.FillingRule == FillingRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
            if (path.IsFilled)
            {
                using var paint = new SKPaint { Color = Color(path.FillColor), IsAntialias = true, Style = SKPaintStyle.Fill };
                canvas.DrawPath(drawing, paint);
            }
            if (path.IsStroked)
            {
                using var paint = new SKPaint { Color = Color(path.StrokeColor), IsAntialias = true,
                    Style = SKPaintStyle.Stroke, StrokeWidth = (float)Math.Max(0.1, path.LineWidth) };
                canvas.DrawPath(drawing, paint);
            }
        }
        foreach (var image in page.GetImages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!image.TryGetPng(out var png)) continue;
            using var decoded = SKBitmap.Decode(png);
            if (decoded is null) continue;
            var box = image.BoundingBox;
            canvas.DrawBitmap(decoded, new SKRect((float)box.Left, (float)(page.Height - box.Top),
                (float)box.Right, (float)(page.Height - box.Bottom)), new SKSamplingOptions());
        }
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var stream = new MemoryStream();
        encoded.SaveTo(stream);
        stream.Position = 0;
        return stream;
    }

    private static string PathData(UglyToad.PdfPig.Graphics.PdfPath path, double height)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var svg = new StringBuilder();
            foreach (var subpath in path)
                foreach (var command in subpath.Commands) command.WriteSvg(svg, height);
            return svg.ToString();
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    private static SKColor Color(IColor? color)
    {
        if (color is null) return SKColors.Black;
        var (r, g, b) = color.ToRGBValues();
        return new SKColor((byte)Math.Clamp(Math.Round(r * 255), 0, 255),
            (byte)Math.Clamp(Math.Round(g * 255), 0, 255), (byte)Math.Clamp(Math.Round(b * 255), 0, 255));
    }
}
