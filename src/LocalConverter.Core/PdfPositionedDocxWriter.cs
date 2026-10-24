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
        foreach (var line in layout.Lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = line.FontSize * scale;
            var left = line.Left * scale;
            var top = (page.Height - line.Baseline) * scale - size;
            var width = Math.Min(page.Width * scale - left, line.Width * scale + size * 1.5);
            var paragraph = new Paragraph(new ParagraphProperties(new SpacingBetweenLines
            {
                Before = "0", After = "0", Line = Math.Max(1, (int)Math.Round(size * 26)).ToString(CultureInfo.InvariantCulture),
                LineRule = LineSpacingRuleValues.Exact
            }));
            AppendText(paragraph, line, scale);
            var shape = new V.Shape(new V.TextBox(new TextBoxContent(paragraph)) { Inset = "0,0,0,0" })
            {
                Id = "lc_text_" + drawingId++, Filled = false, Stroked = false,
                Style = $"position:absolute;margin-left:{Pt(left)};margin-top:{Pt(Math.Max(0, top))};" +
                    $"width:{Pt(Math.Max(1, width))};height:{Pt(Math.Max(30, size * 2))};z-index:1;" +
                    "mso-position-horizontal-relative:page;mso-position-vertical-relative:page;mso-wrap-style:none"
            };
            anchorParagraph.Append(new Run(new Picture(shape)));
        }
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
