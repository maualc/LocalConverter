using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PDFtoImage;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace LocalConverter.Core;

public enum PdfDocxMode { Editable, Visual }

internal static class PdfDocxConverter
{
    private const double MaxPagePoints = 1584; // Word limits either page dimension to 22 inches.

    public static async Task ConvertAsync(string source, string destination, PdfDocxMode mode,
        CancellationToken cancellationToken, IProgress<double>? progress)
    {
        await Task.Run(() => Convert(source, destination, mode, cancellationToken, progress), cancellationToken);
    }

    private static void Convert(string source, string destination, PdfDocxMode mode,
        CancellationToken cancellationToken, IProgress<double>? progress)
    {
        if (mode == PdfDocxMode.Visual && !OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("PDF rendering is supported on Windows.");
        using var pdf = PdfDocument.Open(source);
        using var docx = WordprocessingDocument.Create(destination, WordprocessingDocumentType.Document);
        var main = docx.AddMainDocumentPart();
        main.Document = new Document(new Body());
        var body = main.Document.Body!;
        uint drawingId = 1;
        for (var index = 0; index < pdf.NumberOfPages; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = pdf.GetPage(index + 1);
            var scale = Math.Min(1, MaxPagePoints / Math.Max(page.Width, page.Height));
            var width = page.Width * scale;
            var height = page.Height * scale;
            if (mode == PdfDocxMode.Visual)
            {
                using var input = File.OpenRead(source);
                using var picture = new MemoryStream();
                Conversion.SavePng(picture, input, page: index, options: new RenderOptions(Dpi: 180));
                picture.Position = 0;
                var paragraph = new Paragraph();
                paragraph.Append(new ParagraphProperties(new SpacingBetweenLines { Before = "0", After = "0" }));
                paragraph.Append(new Run(CreateImage(main, picture, width, height, drawingId++)));
                body.Append(paragraph);
            }
            else
            {
                var words = page.GetWords(NearestNeighbourWordExtractor.Instance).ToArray();
                var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
                var ordered = UnsupervisedReadingOrderDetector.Instance.Get(blocks);
                var items = ordered.Select(block => new LayoutItem(block.BoundingBox.Top, block.BoundingBox.Left,
                    block.BoundingBox.Width, block.Text, null)).ToList();
                foreach (var image in page.GetImages())
                {
                    if (words.Length > 0 && image.BoundingBox.Width * image.BoundingBox.Height
                        > page.Width * page.Height * 0.8) continue;
                    if (image.TryGetPng(out var png))
                        items.Add(new LayoutItem(image.BoundingBox.Top, image.BoundingBox.Left,
                            image.BoundingBox.Width, null, png));
                }
                var previousBottom = page.Height;
                foreach (var item in items.OrderByDescending(item => item.Top).ThenBy(item => item.Left))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var paragraph = new Paragraph();
                    var before = Math.Clamp((previousBottom - item.Top) * 20 * scale, 0, 1440);
                    paragraph.Append(new ParagraphProperties(
                        new Indentation { Left = ((int)Math.Clamp(item.Left * 20 * scale, 0, 28000)).ToString() },
                        new SpacingBetweenLines { Before = ((int)before).ToString(), After = "0" }));
                    if (item.Png is null)
                    {
                        paragraph.Append(new Run(new Text(item.Text ?? string.Empty) { Space = SpaceProcessingModeValues.Preserve }));
                    }
                    else
                    {
                        using var picture = new MemoryStream(item.Png);
                        var imageWidth = Math.Min(item.Width * scale, width - Math.Max(0, item.Left * scale));
                        var imageHeight = imageWidth;
                        using var bitmap = SkiaSharp.SKBitmap.Decode(item.Png);
                        if (bitmap is not null && bitmap.Width > 0)
                            imageHeight = imageWidth * bitmap.Height / bitmap.Width;
                        paragraph.Append(new Run(CreateImage(main, picture, imageWidth, imageHeight, drawingId++)));
                    }
                    body.Append(paragraph);
                    previousBottom = item.Top;
                }
                if (items.Count == 0) body.Append(new Paragraph());
            }
            var section = SectionFor(width, height, mode == PdfDocxMode.Visual);
            if (index < pdf.NumberOfPages - 1)
            {
                section.PrependChild(new SectionType { Val = SectionMarkValues.NextPage });
                ((Paragraph)body.LastChild!).ParagraphProperties ??= new ParagraphProperties();
                ((Paragraph)body.LastChild!).ParagraphProperties!.Append(section);
            }
            else body.Append(section);
            progress?.Report((index + 1.0) / pdf.NumberOfPages * 0.95);
        }
        main.Document.Save();
    }

    private static SectionProperties SectionFor(double width, double height, bool visual) => new(
        new PageSize { Width = (uint)Math.Round(width * 20), Height = (uint)Math.Round(height * 20) },
        new PageMargin
        {
            Top = visual ? 0 : 360, Right = visual ? (uint)0 : 360,
            Bottom = visual ? 0 : 360, Left = visual ? (uint)0 : 360,
            Header = 0, Footer = 0, Gutter = 0
        });

    private static Drawing CreateImage(MainDocumentPart main, Stream png, double widthPoints, double heightPoints, uint id)
    {
        var part = main.AddImagePart(ImagePartType.Png);
        part.FeedData(png);
        var relation = main.GetIdOfPart(part);
        var cx = (long)Math.Max(1, Math.Round(widthPoints * 12700));
        var cy = (long)Math.Max(1, Math.Round(heightPoints * 12700));
        var picture = new PIC.Picture(
            new PIC.NonVisualPictureProperties(
                new PIC.NonVisualDrawingProperties { Id = id, Name = $"Page image {id}" },
                new PIC.NonVisualPictureDrawingProperties()),
            new PIC.BlipFill(new A.Blip { Embed = relation }, new A.Stretch(new A.FillRectangle())),
            new PIC.ShapeProperties(
                new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }));
        var inline = new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy },
            new DW.DocProperties { Id = id, Name = $"Page image {id}" },
            new A.Graphic(new A.GraphicData(picture) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        { DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U };
        return new Drawing(inline);
    }

    private sealed record LayoutItem(double Top, double Left, double Width, string? Text, byte[]? Png);
}
