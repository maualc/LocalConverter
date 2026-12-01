using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using LocalConverter.Core;

internal static class WordWebProbe
{
    internal static int WriteControl(string destination)
    {
        if (File.Exists(destination)) throw new IOException("The probe already exists.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        using var docx = WordprocessingDocument.Create(destination, WordprocessingDocumentType.Document);
        var main = DocxPackageParts.Initialize(docx);
        main.Document!.Body!.Append(
            new Paragraph(new Run(new Text("CONTROL DE EDICIÓN"))),
            new Paragraph(new Run(new Text("Este documento solo contiene párrafos normales. Cambia esta frase, guarda y vuelve a abrir."))),
            new SectionProperties(new PageSize { Width = 11906, Height = 16838 },
                new PageMargin { Top = 1440, Bottom = 1440, Left = 1440U, Right = 1440U,
                    Header = 720U, Footer = 720U, Gutter = 0U }));
        main.Document.Save();
        var errors = new OpenXmlValidator().Validate(docx).ToArray();
        foreach (var error in errors) Console.WriteLine(error.Description);
        return errors.Length == 0 ? 0 : 1;
    }

    // Independent fallback probe. Ordinary Word cells must remain editable even when
    // a viewer cannot display floating DrawingML text boxes.
    internal static int WriteNative(string destination)
    {
        if (File.Exists(destination)) throw new IOException("The probe already exists.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        using var docx = WordprocessingDocument.Create(destination, WordprocessingDocumentType.Document);
        var main = DocxPackageParts.Initialize(docx);
        var body = main.Document!.Body!;
        var table = new Table(new TableProperties(
            new TableWidth { Width = "10000", Type = TableWidthUnitValues.Dxa },
            new TableLayout { Type = TableLayoutValues.Fixed }),
            new TableGrid(new GridColumn { Width = "3333" }, new GridColumn { Width = "3334" },
                new GridColumn { Width = "3333" }));
        var labels = new[] { "ARRIBA IZQUIERDA", "CENTRO", "ABAJO DERECHA" };
        for (var rowIndex = 0; rowIndex < 3; rowIndex++)
        {
            var row = new TableRow(new TableRowProperties(new CantSplit(),
                new TableRowHeight { Val = 4200, HeightType = HeightRuleValues.AtLeast }));
            for (var column = 0; column < 3; column++)
            {
                var selected = column == rowIndex;
                row.Append(new TableCell(new TableCellProperties(
                        new TableCellWidth { Width = column == 1 ? "3334" : "3333", Type = TableWidthUnitValues.Dxa },
                        new Shading { Fill = selected ? "E3F2EF" : "FFFFFF", Val = ShadingPatternValues.Clear },
                        new TableCellVerticalAlignment { Val = rowIndex == 0 ? TableVerticalAlignmentValues.Top
                            : rowIndex == 1 ? TableVerticalAlignmentValues.Center : TableVerticalAlignmentValues.Bottom }),
                    new Paragraph(new ParagraphProperties(new SpacingBetweenLines { Before = "0", After = "0" }),
                        new Run(new RunProperties(new RunFonts { Ascii = "Arial", HighAnsi = "Arial" },
                                new FontSize { Val = "24" }),
                            new Text(selected ? labels[rowIndex] + " — edita este texto y el color de la celda" : "")))));
            }
            table.Append(row);
        }
        body.Append(table, DocxPagination.AnchorParagraph(), new SectionProperties(
            new PageSize { Width = 11906, Height = 16838 },
            new PageMargin { Top = 1000, Bottom = 1000, Left = 953U, Right = 953U,
                Header = 0U, Footer = 0U, Gutter = 0U }));
        main.Document.Save();
        var errors = new OpenXmlValidator().Validate(docx).ToArray();
        foreach (var error in errors) Console.WriteLine(error.Description);
        Console.WriteLine($"Native probe: {destination}; Open XML errors: {errors.Length}");
        return errors.Length == 0 ? 0 : 1;
    }

    internal static int Write(string destination)
    {
        if (File.Exists(destination)) throw new IOException("The probe already exists.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        using var docx = WordprocessingDocument.Create(destination, WordprocessingDocumentType.Document);
        var main = DocxPackageParts.Initialize(docx, includeDrawingNamespaces: true);
        var body = main.Document!.Body!;
        var anchor = new Paragraph(new ParagraphProperties(new SpacingBetweenLines
            { Before = "0", After = "0", Line = "1", LineRule = LineSpacingRuleValues.Exact }));
        body.Append(anchor);
        var boxes = new[]
        {
            (Text: "ARRIBA IZQUIERDA — cambia este texto", Left: 50d, Top: 80d),
            (Text: "CENTRO — este párrafo debe poder editarse", Left: 180d, Top: 380d),
            (Text: "ABAJO DERECHA — guardar y volver a abrir", Left: 300d, Top: 700d)
        };
        uint id = 1;
        foreach (var box in boxes)
        {
            var paragraph = new Paragraph(new ParagraphProperties(new SpacingBetweenLines { Before = "0", After = "0" }),
                new Run(new RunProperties(new RunFonts { Ascii = "Arial", HighAnsi = "Arial" }, new FontSize { Val = "24" }),
                    new Text(box.Text)));
            anchor.Append(new Run(DocxDrawing.PositionedTextWithFallback(new TextBoxContent(paragraph),
                box.Left, box.Top, 240, 60, id++)));
        }
        body.Append(new SectionProperties(new PageSize { Width = 11906, Height = 16838 },
            new PageMargin { Top = 0, Bottom = 0, Left = 0U, Right = 0U, Header = 0U, Footer = 0U, Gutter = 0U }));
        main.Document.Save();
        var errors = new OpenXmlValidator(FileFormatVersions.Office2010).Validate(docx).ToArray();
        foreach (var error in errors) Console.WriteLine(error.Description);
        Console.WriteLine($"Probe: {destination}; Open XML errors: {errors.Length}");
        return errors.Length == 0 ? 0 : 1;
    }
}
