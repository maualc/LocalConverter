using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace LocalConverter.Core;

internal static class DocxPackageParts
{
    private const string Word2010Namespace = "http://schemas.microsoft.com/office/word/2010/wordml";
    private const string WordprocessingDrawing2010Namespace = "http://schemas.microsoft.com/office/word/2010/wordprocessingDrawing";
    private const string MarkupCompatibilityNamespace = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    internal static MainDocumentPart Initialize(WordprocessingDocument docx, bool includeDrawingNamespaces = false)
    {
        var now = DateTime.UtcNow;
        docx.PackageProperties.Creator = "LocalConverter";
        docx.PackageProperties.LastModifiedBy = "LocalConverter";
        docx.PackageProperties.Created = now;
        docx.PackageProperties.Modified = now;

        var main = docx.AddMainDocumentPart();
        main.Document = new Document(new Body());
        if (includeDrawingNamespaces)
        {
            main.Document.AddNamespaceDeclaration("mc", MarkupCompatibilityNamespace);
            main.Document.AddNamespaceDeclaration("wps", DocxDrawing.ShapeNamespace);
            main.Document.AddNamespaceDeclaration("w14", Word2010Namespace);
            main.Document.AddNamespaceDeclaration("wp14", WordprocessingDrawing2010Namespace);
            main.Document.MCAttributes = new MarkupCompatibilityAttributes { Ignorable = "w14 wp14" };
        }

        AddStyles(main);
        AddSettings(main);
        AddFontTable(main);
        return main;
    }

    private static void AddStyles(MainDocumentPart main)
    {
        var part = main.AddNewPart<StyleDefinitionsPart>();
        var styles = new Styles(
            new DocDefaults(
                new RunPropertiesDefault(
                    new RunPropertiesBaseStyle(
                        new RunFonts { Ascii = "Arial", HighAnsi = "Arial", EastAsia = "Arial", ComplexScript = "Arial" },
                        new FontSize { Val = "22" },
                        new FontSizeComplexScript { Val = "22" },
                        new Languages { Val = "en-US", EastAsia = "en-US", Bidi = "ar-SA" })),
                new ParagraphPropertiesDefault(
                    new ParagraphPropertiesBaseStyle(
                        new SpacingBetweenLines { After = "0", Line = "240", LineRule = LineSpacingRuleValues.Auto }))),
            new Style(
                new StyleName { Val = "Normal" },
                new PrimaryStyle())
            {
                Type = StyleValues.Paragraph,
                StyleId = "Normal",
                Default = true
            },
            new Style(
                new StyleName { Val = "Default Paragraph Font" },
                new UIPriority { Val = 1 },
                new SemiHidden(),
                new UnhideWhenUsed())
            {
                Type = StyleValues.Character,
                StyleId = "DefaultParagraphFont",
                Default = true
            },
            new Style(
                new StyleName { Val = "Normal Table" },
                new UIPriority { Val = 99 },
                new SemiHidden(),
                new UnhideWhenUsed(),
                new StyleTableProperties(
                    new TableIndentation { Width = 0, Type = TableWidthUnitValues.Dxa },
                    new TableCellMarginDefault(
                        new TopMargin { Width = "0", Type = TableWidthUnitValues.Dxa },
                        new TableCellLeftMargin { Width = 108, Type = TableWidthValues.Dxa },
                        new BottomMargin { Width = "0", Type = TableWidthUnitValues.Dxa },
                        new TableCellRightMargin { Width = 108, Type = TableWidthValues.Dxa })))
            {
                Type = StyleValues.Table,
                StyleId = "TableNormal",
                Default = true
            });
        part.Styles = styles;
        part.Styles.Save();
    }

    private static void AddSettings(MainDocumentPart main)
    {
        var part = main.AddNewPart<DocumentSettingsPart>();
        var compat = new Compatibility(
            new CompatibilitySetting
            {
                Name = CompatSettingNameValues.CompatibilityMode,
                Uri = "http://schemas.microsoft.com/office/word",
                Val = "15"
            },
            new CompatibilitySetting
            {
                Name = CompatSettingNameValues.OverrideTableStyleFontSizeAndJustification,
                Uri = "http://schemas.microsoft.com/office/word",
                Val = "1"
            },
            new CompatibilitySetting
            {
                Name = CompatSettingNameValues.EnableOpenTypeFeatures,
                Uri = "http://schemas.microsoft.com/office/word",
                Val = "1"
            },
            new CompatibilitySetting
            {
                Name = CompatSettingNameValues.DoNotFlipMirrorIndents,
                Uri = "http://schemas.microsoft.com/office/word",
                Val = "1"
            });
        part.Settings = new Settings(
            new Zoom { Percent = "100" },
            new DefaultTabStop { Val = 720 },
            compat);
        part.Settings.Save();
    }

    private static void AddFontTable(MainDocumentPart main)
    {
        var part = main.AddNewPart<FontTablePart>();
        part.Fonts = new Fonts(
            CreateFont("Arial", FontFamilyValues.Swiss, FontPitchValues.Variable),
            CreateFont("Calibri", FontFamilyValues.Swiss, FontPitchValues.Variable),
            CreateFont("Segoe UI", FontFamilyValues.Swiss, FontPitchValues.Variable),
            CreateFont("Times New Roman", FontFamilyValues.Roman, FontPitchValues.Variable),
            CreateFont("Courier New", FontFamilyValues.Modern, FontPitchValues.Fixed));
        part.Fonts.Save();
    }

    private static Font CreateFont(string name, FontFamilyValues family, FontPitchValues pitch) =>
        new(new FontCharSet { Val = "00" }, new FontFamily { Val = family }, new Pitch { Val = pitch }) { Name = name };
}
