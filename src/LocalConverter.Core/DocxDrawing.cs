using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Drawing;
using DocumentFormat.OpenXml.Wordprocessing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using V = DocumentFormat.OpenXml.Vml;
using WPS = DocumentFormat.OpenXml.Office2010.Word.DrawingShape;

namespace LocalConverter.Core;

internal static class DocxDrawing
{
    internal const string ShapeNamespace = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    internal static long Emu(double points) => checked((long)Math.Round(points * 12700));
    private static string Pt(double value) => value.ToString("0.###", CultureInfo.InvariantCulture) + "pt";

    internal static AlternateContent PositionedTextWithFallback(TextBoxContent content, double left, double top,
        double width, double height, uint id)
    {
        var choice = new AlternateContentChoice { Requires = "wps" };
        choice.Append(PositionedText((TextBoxContent)content.CloneNode(true), left, top, width, height, id));
        var fallback = new AlternateContentFallback(new DocumentFormat.OpenXml.Wordprocessing.Picture(new V.Shape(new V.TextBox(content) { Inset = "0,0,0,0" })
        {
            Id = "lc_fb_" + id, Filled = false, Stroked = false,
            Style = $"position:absolute;margin-left:{Pt(left)};margin-top:{Pt(Math.Max(0, top))};" +
                $"width:{Pt(Math.Max(1, width))};height:{Pt(height)};z-index:{id};" +
                "mso-position-horizontal-relative:page;mso-position-vertical-relative:page;mso-wrap-style:none"
        }));
        return new AlternateContent(choice, fallback);
    }

    internal static Drawing PositionedText(TextBoxContent content, double left, double top,
        double width, double height, uint id)
    {
        var shape = new WPS.WordprocessingShape(
            new WPS.NonVisualDrawingShapeProperties { TextBox = true },
            new WPS.ShapeProperties(
                new Transform2D(new Offset { X = 0, Y = 0 }, new Extents { Cx = Emu(width), Cy = Emu(height) }),
                new PresetGeometry(new AdjustValueList()) { Preset = ShapeTypeValues.Rectangle },
                new NoFill(), new DocumentFormat.OpenXml.Drawing.Outline(new NoFill())),
            new WPS.TextBoxInfo2(content),
            new WPS.TextBodyProperties(new NoAutoFit())
            {
                LeftInset = 0, TopInset = 0, RightInset = 0, BottomInset = 0,
                Anchor = TextAnchoringTypeValues.Top
            });
        return new Drawing(Anchor(new Graphic(new GraphicData(shape) { Uri = ShapeNamespace }),
            left, top, width, height, id, false));
    }

    internal static DW.Anchor Anchor(Graphic graphic, double left, double top, double width,
        double height, uint id, bool behind) => new(
            new DW.SimplePosition { X = 0, Y = 0 },
            new DW.HorizontalPosition(new DW.PositionOffset(Emu(left).ToString(System.Globalization.CultureInfo.InvariantCulture)))
                { RelativeFrom = DW.HorizontalRelativePositionValues.Page },
            new DW.VerticalPosition(new DW.PositionOffset(Emu(top).ToString(System.Globalization.CultureInfo.InvariantCulture)))
                { RelativeFrom = DW.VerticalRelativePositionValues.Page },
            new DW.Extent { Cx = Emu(width), Cy = Emu(height) },
            new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
            new DW.WrapNone(), new DW.DocProperties { Id = id, Name = "LocalConverter object " + id },
            new DW.NonVisualGraphicFrameDrawingProperties(), graphic)
        {
            SimplePos = false, RelativeHeight = behind ? 0U : id, BehindDoc = behind,
            Locked = false, LayoutInCell = false, AllowOverlap = true,
            DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U
        };
}
