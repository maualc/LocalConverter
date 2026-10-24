using LocalConverter.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace LocalConverter.Tests;

public sealed class PdfPageLayoutTests
{
    [Fact]
    public void GeometricSpacesAndSeparateColumnsSurviveAnalysis()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Hello", 12, new PdfPoint(50, 700), font);
        page.AddText("world", 12, new PdfPoint(82, 700), font);
        page.AddText("Right column", 12, new PdfPoint(330, 700), font);
        using var pdf = PdfDocument.Open(builder.Build());
        var layout = PdfPageLayout.Analyze(pdf.GetPage(1), CancellationToken.None);

        Assert.Equal(["Hello world", "Right column"], layout.Lines.Select(line => line.Text));
        Assert.True(layout.Lines[1].Left > 300);
        Assert.False(PdfPageLayout.NeedsPositionedLayout(pdf.GetPage(1)));
    }
}
