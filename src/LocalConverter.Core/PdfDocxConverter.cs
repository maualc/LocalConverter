using System.Globalization;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PDFtoImage;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using UglyToad.PdfPig.Graphics;
using UglyToad.PdfPig.Graphics.Colors;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace LocalConverter.Core;

public enum PdfDocxMode { Editable, Visual }

internal static class PdfDocxConverter
{
    private const double MaxPagePoints = 1584; // Word limits either page dimension to 22 inches.
    private static readonly Regex NumberPrefix = new(@"^\s*(\d{1,3}[.)]|[a-zA-Z][.)])\s+", RegexOptions.Compiled);

    public static Task ConvertAsync(string source, string destination, PdfDocxMode mode,
        CancellationToken cancellationToken, IProgress<double>? progress) =>
        Task.Run(() => Convert(source, destination, mode, cancellationToken, progress), cancellationToken);

    private static void Convert(string source, string destination, PdfDocxMode mode,
        CancellationToken cancellationToken, IProgress<double>? progress)
    {
        if (mode == PdfDocxMode.Visual && !OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("PDF rendering is supported on Windows.");
        using var pdf = PdfDocument.Open(source);
        var positioned = mode == PdfDocxMode.Editable && pdf.GetPages().Any(PdfPageLayout.NeedsPositionedLayout);
        if (positioned)
            WarningScope.Add("DOCX_POSITIONED_LAYOUT", PdfText.T(
                "El diseño usa cuadros de texto editables; los elementos gráficos se conservan como imágenes.",
                "The layout uses editable text boxes; graphical elements are preserved as images."));
        using var graphicsDocument = positioned ? PdfGraphicsDocument.Create(source, cancellationToken) : null;
        var graphicsDpi = positioned ? Math.Clamp((int)(4096 * 72 / pdf.GetPages()
            .Max(page => Math.Max(page.Width, page.Height))), 1, 180) : 180;
        using var graphicsPages = graphicsDocument is null ? null : PdfPageRenderer.Render(graphicsDocument.Path,
            pdf.GetPages().Where(PdfPageLayout.CanPosition).Select(page => page.Number - 1), graphicsDpi).GetEnumerator();
        using var docx = WordprocessingDocument.Create(destination, WordprocessingDocumentType.Document);
        var main = DocxPackageParts.Initialize(docx);
        if (mode == PdfDocxMode.Editable) AddNumbering(main);
        var body = main.Document!.Body!;
        var listState = new ListNumberingState(main);
        uint drawingId = 1;
        var pageBreak = false;
        DocxPageGeometry Geometry(Page page)
        {
            var factor = Math.Min(1, MaxPagePoints / Math.Max(page.Width, page.Height));
            return new DocxPageGeometry(page.Width * factor, page.Height * factor,
                mode == PdfDocxMode.Visual || positioned && PdfPageLayout.CanPosition(page));
        }

        // For Visual mode, overlap PDFium rendering with background PNG/JPEG encoding so multi-page exports run much faster.
        if (mode == PdfDocxMode.Visual)
        {
            var encodedQueue = new System.Collections.Concurrent.BlockingCollection<(int Index, byte[] Data, bool IsJpeg)>(4);
            Exception? renderError = null;
            var producer = Task.Run(() =>
            {
                try
                {
                    var pageIndex = 0;
                    foreach (var bitmap in PdfPageRenderer.Render(source, Enumerable.Range(0, pdf.NumberOfPages), 180))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        using (bitmap)
                        {
                            var encoded = EncodePageImage(bitmap, preferJpegForPhotos: true);
                            encodedQueue.Add((pageIndex++, encoded.Bytes, encoded.IsJpeg), cancellationToken);
                        }
                    }
                }
                catch (Exception ex) { renderError = ex; }
                finally { encodedQueue.CompleteAdding(); }
            }, cancellationToken);

            try
            {
                for (var index = 0; index < pdf.NumberOfPages; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!encodedQueue.TryTake(out var rendered, Timeout.Infinite, cancellationToken))
                    {
                        if (renderError is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(renderError).Throw();
                        throw new InvalidDataException("PDF rendering stopped before the last page.");
                    }
                    var page = pdf.GetPage(index + 1);
                    var scale = Math.Min(1, MaxPagePoints / Math.Max(page.Width, page.Height));
                    var width = page.Width * scale;
                    var height = page.Height * scale;
                    var firstChild = body.ChildElements.Count;
                    using var picture = new MemoryStream(rendered.Data, writable: false);
                    var paragraph = DocxPagination.AnchorParagraph();
                    var imageId = drawingId++;
                    paragraph.Append(new Run(DocxPagination.FloatImage(
                        CreateImage(main, picture, width, height, imageId, rendered.IsJpeg ? ImagePartType.Jpeg : ImagePartType.Png),
                        0, 0, width, height, imageId)));
                    body.Append(paragraph);

                    DocxPagination.BeginPage(body, firstChild, pageBreak);
                    pageBreak = DocxPagination.EndPage(body, Geometry(page),
                        index + 1 < pdf.NumberOfPages ? Geometry(pdf.GetPage(index + 2)) : null);
                    progress?.Report((index + 1.0) / pdf.NumberOfPages * 0.95);
                }
            }
            finally
            {
                producer.GetAwaiter().GetResult();
                encodedQueue.Dispose();
            }
            if (renderError is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(renderError).Throw();
            main.Document.Save();
            return;
        }

        for (var index = 0; index < pdf.NumberOfPages; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = pdf.GetPage(index + 1);
            var scale = Math.Min(1, MaxPagePoints / Math.Max(page.Width, page.Height));
            var width = page.Width * scale;
            var height = page.Height * scale;
            var firstChild = body.ChildElements.Count;
            if (positioned && PdfPageLayout.CanPosition(page))
            {
                if (graphicsPages is null || !graphicsPages.MoveNext())
                    throw new InvalidDataException("The PDF graphics layer could not be rendered.");
                using var background = graphicsPages.Current;
                PdfPositionedDocxWriter.Write(PdfPageLayout.Analyze(page, cancellationToken), main, body,
                    scale, background, ref drawingId, cancellationToken);
            }
            else WriteEditablePage(page, main, body, scale, width, listState, ref drawingId, cancellationToken);

            DocxPagination.BeginPage(body, firstChild, pageBreak);
            pageBreak = DocxPagination.EndPage(body, Geometry(page),
                index + 1 < pdf.NumberOfPages ? Geometry(pdf.GetPage(index + 2)) : null);
            progress?.Report((index + 1.0) / pdf.NumberOfPages * 0.95);
        }
        main.Document.Save();
    }

    private static void WriteEditablePage(Page page, MainDocumentPart main, Body body, double scale,
        double pageWidth, ListNumberingState listState, ref uint drawingId, CancellationToken cancellationToken)
    {
        var words = page.GetWords(NearestNeighbourWordExtractor.Instance)
            .Where(word => !string.IsNullOrWhiteSpace(word.Text)).ToArray();
        var blocks = UnsupervisedReadingOrderDetector.Instance.Get(DocstrumBoundingBoxes.Instance.GetBlocks(words)).ToList();
        var shapes = GetRectangles(page);
        var tables = FindTables(shapes, words);
        var consumed = new HashSet<Word>();
        foreach (var table in tables)
            foreach (var word in table.Cells.SelectMany(cell => cell.Words)) consumed.Add(word);
        foreach (var box in shapes.OrderBy(shape => shape.Bounds.Width * shape.Bounds.Height))
        {
            if (tables.Any(table => table.Cells.Any(cell => cell.Box == box))) continue;
            var enclosed = words.Where(word => !consumed.Contains(word) && IsInside(box.Bounds, word.BoundingBox)).ToArray();
            if (enclosed.Length == 0) continue;
            tables.Add(new TableItem(box.Bounds.Top, box.Bounds.Bottom, box.Bounds.Left,
                [[new CellItem(box, enclosed)]]));
            foreach (var word in enclosed) consumed.Add(word);
        }

        // Keep the detected reading order. A second top/left sort destroys column order.
        var items = new List<PageItem>();
        foreach (var block in blocks)
        {
            foreach (var line in block.TextLines)
            {
                var lineWords = line.Words.Where(word => !consumed.Contains(word)).ToArray();
                if (lineWords.Length > 0)
                    items.Add(new PageItem(line.BoundingBox.Top, line.BoundingBox.Left,
                        new LineItem(lineWords, line.BoundingBox, FindContainer(shapes, line.BoundingBox))));
            }
        }
        var floating = new List<PageItem>();
        foreach (var table in tables)
            floating.Add(new PageItem(table.Top, table.Left, table));
        foreach (var image in page.GetImages())
        {
            if (words.Length > 0 && image.BoundingBox.Width * image.BoundingBox.Height > page.Width * page.Height * 0.8)
                continue; // OCR page background, not a separate illustration.
            if (image.TryGetPng(out var png))
                floating.Add(new PageItem(image.BoundingBox.Top, image.BoundingBox.Left,
                    new ImageItem(png, image.BoundingBox)));
        }

        // Preserve the segmenter's column order. Insert non-text objects beside the first
        // following text line, without globally sorting text back into geometric rows.
        foreach (var figure in floating.OrderByDescending(item => item.Top))
        {
            var insertion = items.FindIndex(item => item.Top < figure.Top);
            if (insertion < 0) items.Add(figure);
            else items.Insert(insertion, figure);
        }
        var listLeft = items.Where(item => item.Value is LineItem line &&
                ListKind(string.Join(" ", line.Words.Select(word => word.Text.Trim())), line.Words[0].Text.Trim()) != 0)
            .Select(item => item.Left).DefaultIfEmpty(0).Min();
        var previousBottom = page.Height - 18 / scale;
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (item.Value)
            {
                case LineItem line:
                    var paragraph = WriteLine(line, scale, previousBottom, listLeft, page.Rotation.Value != 0, listState);
                    body.Append(paragraph);
                    previousBottom = Math.Min(previousBottom, line.Bounds.Bottom);
                    break;
                case TableItem table:
                    listState.Break();
                    var tableGap = Math.Max(0, previousBottom - table.Top);
                    if (tableGap > 2)
                        body.Append(new Paragraph(new ParagraphProperties(new SpacingBetweenLines
                            { Before = ((int)Math.Clamp((tableGap - 20) * 20 * scale, 0, 1440)).ToString(CultureInfo.InvariantCulture), After = "0" })));
                    body.Append(WriteTable(table, scale));
                    previousBottom = Math.Min(previousBottom, table.Bottom);
                    break;
                case ImageItem image:
                    listState.Break();
                    using (var picture = new MemoryStream(image.Png))
                    {
                        var imageGap = Math.Max(0, previousBottom - image.Bounds.Top);
                        var available = Math.Max(1, pageWidth - 36 - (image.Bounds.Left - 18) * scale);
                        var imageWidth = Math.Min(image.Bounds.Width * scale, available);
                        var imageHeight = imageWidth * image.Bounds.Height / Math.Max(1, image.Bounds.Width);
                        body.Append(new Paragraph(new ParagraphProperties(
                                new SpacingBetweenLines { Before = ((int)Math.Clamp(imageGap * 20 * scale, 0, 1440)).ToString(CultureInfo.InvariantCulture), After = "0" },
                                new Indentation { Left = ((int)Math.Max(0, (image.Bounds.Left - 18) * 20 * scale)).ToString(CultureInfo.InvariantCulture) }),
                            new Run(CreateImage(main, picture, imageWidth, imageHeight, drawingId++))));
                    }
                    previousBottom = Math.Min(previousBottom, image.Bounds.Bottom - 25 / scale);
                    break;
            }
        }
        if (items.Count == 0) body.Append(new Paragraph());
    }

    private static Paragraph WriteLine(LineItem line, double scale, double previousBottom, double listLeft,
        bool rotatedPage, ListNumberingState listState)
    {
        // Bounding-box X reverses or interleaves words on pages with /Rotate.
        var words = rotatedPage
            ? line.Words.OrderBy(word => word.Letters.Min(letter => letter.TextSequence)).ToArray()
            : line.Words.OrderBy(word => word.BoundingBox.Left).ToArray();
        var text = string.Join(" ", words.Select(word => word.Text.Trim()));
        var first = words[0];
        var listKind = ListKind(text, first.Text.Trim());
        var marker = first.Text.Trim();
        if (listKind == 2 && !TryNumberMarker(marker, out _, out _)) listKind = 0;
        var props = new ParagraphProperties();
        var indent = Math.Max(0, (line.Bounds.Left - 18) * 20 * scale);
        var gap = Math.Max(0, previousBottom - line.Bounds.Top);
        var paragraphIndent = new Indentation { Left = ((int)Math.Min(indent + (listKind == 0 ? 0 : 240), 12000)).ToString(CultureInfo.InvariantCulture) };
        if (listKind != 0) paragraphIndent.Hanging = "240";
        if (listKind != 0)
        {
            var level = Math.Clamp((int)Math.Round((line.Bounds.Left - listLeft) / 24), 0, 2);
            var numberingId = listKind == 1 ? 1 : listState.ForNumber(marker, level);
            props.Append(new NumberingProperties(new NumberingLevelReference { Val = level },
                new NumberingId { Val = numberingId }));
            // The visible marker is supplied by Word's numbering definition.
            words = words.Skip(1).ToArray();
        }
        else listState.Break();
        if (line.Container is { } box)
        {
            var borders = new ParagraphBorders();
            var color = Rgb(box.Path.StrokeColor) ?? "808080";
            if (box.Path.IsStroked)
            {
                borders.Append(new TopBorder { Val = BorderValues.Single, Color = color, Size = 6 },
                    new LeftBorder { Val = BorderValues.Single, Color = color, Size = 6 },
                    new BottomBorder { Val = BorderValues.Single, Color = color, Size = 6 },
                    new RightBorder { Val = BorderValues.Single, Color = color, Size = 6 });
                props.Append(borders);
            }
            if (box.Path.IsFilled && Rgb(box.Path.FillColor) is { } fill)
                props.Append(new DocumentFormat.OpenXml.Wordprocessing.Shading { Val = ShadingPatternValues.Clear, Fill = fill });
        }
        props.Append(new SpacingBetweenLines { Before = ((int)Math.Clamp(gap * 20 * scale, 0, 1440)).ToString(CultureInfo.InvariantCulture), After = "0" });
        props.Append(paragraphIndent);
        var paragraph = new Paragraph(props);
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (i > 0) paragraph.Append(new Run(new Text(" ") { Space = SpaceProcessingModeValues.Preserve }));
            foreach (var run in StyledRuns(word, scale)) paragraph.Append(run);
        }
        if (words.Length == 0) paragraph.Append(new Run(new Text(string.Empty)));
        return paragraph;
    }

    private static IEnumerable<Run> StyledRuns(Word word, double scale)
    {
        var value = word.Text.Trim();
        var letters = word.Letters.Where(letter => !string.IsNullOrWhiteSpace(letter.Value)).ToArray();
        if (letters.Length == 0 || string.Concat(letters.Select(letter => letter.Value)) != value)
        {
            yield return StyledRun(value, word.Letters.FirstOrDefault(), scale);
            yield break;
        }
        var current = new System.Text.StringBuilder();
        StyleKey? previous = null;
        Letter? representative = null;
        foreach (var letter in letters)
        {
            var key = new StyleKey(letter.FontName ?? string.Empty, letter.PointSize, Rgb(letter.Color));
            if (previous is not null && previous != key)
            {
                yield return StyledRun(current.ToString(), representative, scale);
                current.Clear();
            }
            if (current.Length == 0) representative = letter;
            current.Append(letter.Value);
            previous = key;
        }
        if (current.Length > 0) yield return StyledRun(current.ToString(), representative, scale);
    }

    internal static Run StyledRun(string text, Letter? letter, double scale)
    {
        var run = new Run();
        if (letter is not null)
        {
            var props = new RunProperties();
            var font = letter.FontName ?? string.Empty;
            var family = ResolveFontFamily(font);
            if (!string.IsNullOrEmpty(family)) props.Append(new RunFonts { Ascii = family, HighAnsi = family });
            if (font.Contains("Bold", StringComparison.OrdinalIgnoreCase)) props.Append(new Bold());
            if (font.Contains("Italic", StringComparison.OrdinalIgnoreCase) || font.Contains("Oblique", StringComparison.OrdinalIgnoreCase))
                props.Append(new Italic());
            if (Rgb(letter.Color) is { } color) props.Append(new Color { Val = color });
            var size = Math.Clamp((int)Math.Round(letter.PointSize * scale * 2), 2, 3276);
            props.Append(new FontSize { Val = size.ToString(CultureInfo.InvariantCulture) });
            run.Append(props);
        }
        run.Append(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
        return run;
    }

    private static string ResolveFontFamily(string raw)
    {
        var name = Regex.Replace(raw, @"^[A-Z]{6}\+", "");
        name = Regex.Replace(name, @"(?i)([-,](Bold|Italic|Oblique|Regular|Medium))+$", "");
        if (name.StartsWith("Helvetica", StringComparison.OrdinalIgnoreCase)) return "Arial";
        if (name.StartsWith("Times", StringComparison.OrdinalIgnoreCase)) return "Times New Roman";
        if (name.StartsWith("Courier", StringComparison.OrdinalIgnoreCase)) return "Courier New";
        return name.Trim();
    }

    private static int ListKind(string text, string firstWord)
    {
        if (firstWord is "•" or "●" or "◦" or "▪" or "■" or "-" or "–" or "·" ||
            text.StartsWith("• ", StringComparison.Ordinal) || text.StartsWith("- ", StringComparison.Ordinal)) return 1;
        return NumberPrefix.IsMatch(text) ? 2 : 0;
    }

    private enum NumberStyle { Decimal, LowerLetter, UpperLetter }

    private static bool TryNumberMarker(string marker, out int start, out NumberStyle style)
    {
        var match = Regex.Match(marker, @"^(\d{1,3}|[a-zA-Z])[.)]$");
        style = NumberStyle.Decimal;
        start = 0;
        if (!match.Success) return false;
        var value = match.Groups[1].Value;
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out start))
            return start > 0;
        style = char.IsUpper(value[0]) ? NumberStyle.UpperLetter : NumberStyle.LowerLetter;
        start = char.ToLowerInvariant(value[0]) - 'a' + 1;
        return true;
    }

    private sealed class ListNumberingState(MainDocumentPart main)
    {
        private int _nextId = 3;
        private int _currentId = 2;
        private int _nextValue;
        private int _level;
        private NumberStyle _style;
        private bool _continuous;
        private bool _firstDecimal = true;

        public void Break() => _continuous = false;

        public int ForNumber(string marker, int level)
        {
            if (!TryNumberMarker(marker, out var start, out var style)) throw new ArgumentException(nameof(marker));
            if (_continuous && _style == style && _level == level && _nextValue == start)
            {
                _nextValue++;
                return _currentId;
            }
            if (_firstDecimal && style == NumberStyle.Decimal && start == 1 && level == 0)
            {
                _currentId = 2;
            }
            else
            {
                _currentId = _nextId++;
                var abstractId = style switch
                {
                    NumberStyle.LowerLetter => 3,
                    NumberStyle.UpperLetter => 4,
                    _ => 2
                };
                var instance = new NumberingInstance(new AbstractNumId { Val = abstractId },
                    new LevelOverride(new StartOverrideNumberingValue { Val = start }) { LevelIndex = level })
                { NumberID = _currentId };
                main.NumberingDefinitionsPart!.Numbering!.Append(instance);
            }
            _style = style;
            if (style == NumberStyle.Decimal) _firstDecimal = false;
            _level = level;
            _nextValue = start + 1;
            _continuous = true;
            return _currentId;
        }
    }

    private static void AddNumbering(MainDocumentPart main)
    {
        var part = main.AddNewPart<NumberingDefinitionsPart>();
        var numbering = new Numbering();
        numbering.Append(new AbstractNum(new MultiLevelType { Val = MultiLevelValues.Multilevel },
            NumberLevel(0, NumberFormatValues.Bullet, "•"),
            NumberLevel(1, NumberFormatValues.Bullet, "◦"),
            NumberLevel(2, NumberFormatValues.Bullet, "▪")) { AbstractNumberId = 1 });
        numbering.Append(new AbstractNum(new MultiLevelType { Val = MultiLevelValues.Multilevel },
            NumberLevel(0, NumberFormatValues.Decimal, "%1."),
            NumberLevel(1, NumberFormatValues.LowerLetter, "%2."),
            NumberLevel(2, NumberFormatValues.LowerRoman, "%3.")) { AbstractNumberId = 2 });
        numbering.Append(new AbstractNum(new MultiLevelType { Val = MultiLevelValues.Multilevel },
            NumberLevel(0, NumberFormatValues.LowerLetter, "%1."),
            NumberLevel(1, NumberFormatValues.LowerLetter, "%2."),
            NumberLevel(2, NumberFormatValues.LowerLetter, "%3.")) { AbstractNumberId = 3 });
        numbering.Append(new AbstractNum(new MultiLevelType { Val = MultiLevelValues.Multilevel },
            NumberLevel(0, NumberFormatValues.UpperLetter, "%1."),
            NumberLevel(1, NumberFormatValues.UpperLetter, "%2."),
            NumberLevel(2, NumberFormatValues.UpperLetter, "%3.")) { AbstractNumberId = 4 });
        numbering.Append(new NumberingInstance(new AbstractNumId { Val = 1 }) { NumberID = 1 },
            new NumberingInstance(new AbstractNumId { Val = 2 }) { NumberID = 2 });
        part.Numbering = numbering;
    }

    private static Level NumberLevel(int index, NumberFormatValues format, string marker) =>
        new(new StartNumberingValue { Val = 1 }, new NumberingFormat { Val = format },
            new LevelText { Val = marker }, new LevelJustification { Val = LevelJustificationValues.Left },
            new PreviousParagraphProperties(new Indentation { Left = (1240 + index * 480).ToString(CultureInfo.InvariantCulture),
                Hanging = "240" })) { LevelIndex = index };

    private static List<BoxItem> GetRectangles(Page page)
    {
        var boxes = new List<BoxItem>();
        foreach (var path in page.Paths)
        {
            var bounds = path.GetBoundingRectangle();
            if (bounds is null || bounds.Value.Width < 15 || bounds.Value.Height < 8 ||
                bounds.Value.Width > page.Width * 0.98 || bounds.Value.Height > page.Height * 0.98) continue;
            boxes.Add(new BoxItem(bounds.Value, path));
        }
        return boxes;
    }

    private static BoxItem? FindContainer(IEnumerable<BoxItem> boxes, PdfRectangle line) => boxes
        .Where(box => box.Bounds.Left <= line.Left + 2 && box.Bounds.Right >= line.Right - 2 &&
                      box.Bounds.Bottom <= line.Bottom + 2 && box.Bounds.Top >= line.Top - 2)
        .OrderBy(box => box.Bounds.Width * box.Bounds.Height).FirstOrDefault();

    private static List<TableItem> FindTables(List<BoxItem> shapes, Word[] words)
    {
        // Closed rectangles with aligned rows and columns are reliable editable table cells.
        var cells = shapes.Where(shape => shape.Bounds.Width >= 25 && shape.Bounds.Height >= 12 &&
                                          shape.Bounds.Width < 400 && shape.Bounds.Height < 120).ToList();
        var tables = new List<TableItem>();
        foreach (var group in cells.GroupBy(cell => Math.Round(cell.Bounds.Left / 5)))
        {
            var firstColumn = group.OrderByDescending(cell => cell.Bounds.Top).ToList();
            if (firstColumn.Count < 2) continue;
            var rowTops = firstColumn.Select(cell => cell.Bounds.Top).DistinctBy(top => Math.Round(top / 3)).ToList();
            if (rowTops.Count < 2) continue;
            var rows = rowTops.Select(top => cells.Where(cell => Math.Abs(cell.Bounds.Top - top) < 3)
                .OrderBy(cell => cell.Bounds.Left).ToList()).Where(row => row.Count >= 2).ToList();
            if (rows.Count < 2 || rows.Select(row => row.Count).Distinct().Count() != 1 ||
                rows.Zip(rows.Skip(1)).Any(pair => pair.First.Zip(pair.Second).Any(cellsInColumn =>
                    Math.Abs(cellsInColumn.First.Bounds.Left - cellsInColumn.Second.Bounds.Left) > 3 ||
                    Math.Abs(cellsInColumn.First.Bounds.Width - cellsInColumn.Second.Bounds.Width) > 3 ||
                    Math.Abs(cellsInColumn.First.Bounds.Bottom - cellsInColumn.Second.Bounds.Top) > 3))) continue;
            var tableCells = rows.SelectMany(row => row).Distinct().ToList();
            if (tableCells.Any(cell => tables.Any(table => table.Cells.Any(existing => existing.Box == cell)))) continue;
            tables.Add(new TableItem(tableCells.Max(cell => cell.Bounds.Top), tableCells.Min(cell => cell.Bounds.Bottom),
                tableCells.Min(cell => cell.Bounds.Left), rows.Select(row => row.Select(box =>
                    new CellItem(box, words.Where(word => IsInside(box.Bounds, word.BoundingBox)).ToArray())).ToList()).ToList()));
        }
        return tables;
    }

    private static bool IsInside(PdfRectangle outer, PdfRectangle inner) =>
        inner.Left >= outer.Left - 1 && inner.Right <= outer.Right + 1 &&
        inner.Bottom >= outer.Bottom - 1 && inner.Top <= outer.Top + 1;

    private static Table WriteTable(TableItem item, double scale)
    {
        var borderColor = Rgb(item.Rows[0][0].Box.Path.StrokeColor) ?? "808080";
        var table = new Table(new TableProperties(new TableIndentation { Type = TableWidthUnitValues.Dxa,
            Width = (int)Math.Max(0, (item.Left - 12) * 20 * scale) }, new TableBorders(
            new TopBorder { Val = BorderValues.Single, Size = 4, Color = borderColor },
            new LeftBorder { Val = BorderValues.Single, Size = 4, Color = borderColor },
            new BottomBorder { Val = BorderValues.Single, Size = 4, Color = borderColor },
            new RightBorder { Val = BorderValues.Single, Size = 4, Color = borderColor },
            new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = borderColor },
            new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = borderColor })));
        var grid = new TableGrid();
        foreach (var cell in item.Rows[0]) grid.Append(new GridColumn { Width = ((int)(cell.Box.Bounds.Width * 20 * scale)).ToString(CultureInfo.InvariantCulture) });
        table.Append(grid);
        foreach (var row in item.Rows)
        {
            var outputRow = new TableRow(new TableRowProperties(new TableRowHeight
                { Val = (uint)Math.Max(1, Math.Round(row[0].Box.Bounds.Height * 20 * scale)), HeightType = HeightRuleValues.AtLeast }));
            foreach (var cell in row)
            {
                var props = new TableCellProperties(new TableCellWidth { Type = TableWidthUnitValues.Dxa,
                    Width = ((int)(cell.Box.Bounds.Width * 20 * scale)).ToString(CultureInfo.InvariantCulture) });
                if (cell.Box.Path.IsFilled && Rgb(cell.Box.Path.FillColor) is { } fill)
                    props.Append(new DocumentFormat.OpenXml.Wordprocessing.Shading { Val = ShadingPatternValues.Clear, Fill = fill });
                props.Append(new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center });
                var paragraphs = new List<Paragraph>();
                foreach (var line in cell.Words.GroupBy(word => Math.Round(word.Letters[0].StartBaseLine.Y / 3))
                    .OrderByDescending(group => group.Key))
                {
                    var paragraph = new Paragraph();
                    foreach (var word in line.OrderBy(word => word.BoundingBox.Left))
                    {
                        if (paragraph.ChildElements.Count > 0)
                            paragraph.Append(new Run(new Text(" ") { Space = SpaceProcessingModeValues.Preserve }));
                        foreach (var run in StyledRuns(word, scale)) paragraph.Append(run);
                    }
                    paragraphs.Add(paragraph);
                }
                if (paragraphs.Count == 0) paragraphs.Add(new Paragraph());
                var outputCell = new TableCell(props);
                foreach (var paragraph in paragraphs) outputCell.Append(paragraph);
                outputRow.Append(outputCell);
            }
            table.Append(outputRow);
        }
        return table;
    }

    private static string? Rgb(IColor? color)
    {
        if (color is null) return null;
        try
        {
            var (r, g, b) = color.ToRGBValues();
            return $"{(int)Math.Clamp(Math.Round(r * 255), 0, 255):X2}{(int)Math.Clamp(Math.Round(g * 255), 0, 255):X2}{(int)Math.Clamp(Math.Round(b * 255), 0, 255):X2}";
        }
        catch { return null; }
    }

    internal static (byte[] Bytes, bool IsJpeg) EncodePageImage(SkiaSharp.SKBitmap bitmap, bool preferJpegForPhotos)
    {
        using var pngData = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 80);
        if (preferJpegForPhotos && pngData.Size > 250_000)
        {
            using var jpgData = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 88);
            if (jpgData.Size * 2 < pngData.Size) return (jpgData.ToArray(), true);
        }
        return (pngData.ToArray(), false);
    }

    internal static Drawing CreateImage(MainDocumentPart main, Stream imageStream, double widthPoints, double heightPoints, uint id,
        PartTypeInfo? imageType = null)
    {
        var part = main.AddImagePart(imageType ?? ImagePartType.Png);
        part.FeedData(imageStream);
        var relation = main.GetIdOfPart(part);
        var cx = (long)Math.Max(1, Math.Round(widthPoints * 12700));
        var cy = (long)Math.Max(1, Math.Round(heightPoints * 12700));
        var picture = new PIC.Picture(
            new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = id, Name = $"Page image {id}" },
                new PIC.NonVisualPictureDrawingProperties()),
            new PIC.BlipFill(new A.Blip { Embed = relation }, new A.Stretch(new A.FillRectangle())),
            new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }));
        var inline = new DW.Inline(new DW.Extent { Cx = cx, Cy = cy },
            new DW.DocProperties { Id = id, Name = $"Page image {id}" },
            new A.Graphic(new A.GraphicData(picture) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        { DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U };
        return new Drawing(inline);
    }

    private sealed record PageItem(double Top, double Left, object Value);
    private sealed record StyleKey(string Font, double Size, string? Color);
    private sealed record LineItem(Word[] Words, PdfRectangle Bounds, BoxItem? Container);
    private sealed record ImageItem(byte[] Png, PdfRectangle Bounds);
    private sealed record BoxItem(PdfRectangle Bounds, PdfPath Path);
    private sealed record CellItem(BoxItem Box, Word[] Words);
    private sealed record TableItem(double Top, double Bottom, double Left, List<List<CellItem>> Rows)
    {
        public IEnumerable<CellItem> Cells => Rows.SelectMany(row => row);
    }
}
