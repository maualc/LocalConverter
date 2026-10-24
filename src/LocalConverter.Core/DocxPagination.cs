using Graphic = DocumentFormat.OpenXml.Drawing.Graphic;
using DocumentFormat.OpenXml.Wordprocessing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace LocalConverter.Core;

internal sealed record DocxPageGeometry(double Width, double Height, bool ZeroMargins);

internal static class DocxPagination
{
    internal static Paragraph AnchorParagraph() => new(new ParagraphProperties(
        new KeepNext { Val = false }, new KeepLines { Val = false }, new WidowControl { Val = false },
        new SpacingBetweenLines { Before = "0", After = "0", Line = "1", LineRule = LineSpacingRuleValues.Exact }));

    internal static Drawing FloatImage(Drawing drawing, double left, double top,
        double width, double height, uint id, bool behind = true)
    {
        var inline = drawing.GetFirstChild<DW.Inline>()!;
        var graphic = (Graphic)inline.GetFirstChild<Graphic>()!.CloneNode(true);
        inline.Remove();
        drawing.Append(DocxDrawing.Anchor(graphic, left, top, width, height, id, behind));
        return drawing;
    }

    internal static void BeginPage(Body body, int firstChild, bool pageBreak)
    {
        if (!pageBreak) return;
        if (body.ChildElements[firstChild] is not Paragraph paragraph)
        {
            paragraph = AnchorParagraph();
            body.InsertAt(paragraph, firstChild);
        }
        paragraph.ParagraphProperties ??= new ParagraphProperties();
        paragraph.ParagraphProperties.PageBreakBefore = new PageBreakBefore();
    }

    internal static bool EndPage(Body body, DocxPageGeometry current, DocxPageGeometry? next)
    {
        if (next == current) return true;
        var section = new SectionProperties(new PageSize
            {
                Width = (uint)Math.Round(current.Width * 20), Height = (uint)Math.Round(current.Height * 20),
                Orient = current.Width > current.Height ? PageOrientationValues.Landscape : PageOrientationValues.Portrait
            }, new PageMargin
            {
                Top = current.ZeroMargins ? 0 : 360, Bottom = current.ZeroMargins ? 0 : 360,
                Left = current.ZeroMargins ? 0U : 360U, Right = current.ZeroMargins ? 0U : 360U,
                Header = 0U, Footer = 0U, Gutter = 0U
            });
        if (next is null) body.Append(section);
        else
        {
            section.PrependChild(new SectionType { Val = SectionMarkValues.NextPage });
            if (body.LastChild is not Paragraph paragraph) paragraph = body.AppendChild(AnchorParagraph());
            paragraph.ParagraphProperties ??= new ParagraphProperties();
            paragraph.ParagraphProperties.Append(section);
        }
        return false;
    }
}
