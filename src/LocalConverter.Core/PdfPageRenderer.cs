using PDFtoImage;
using SkiaSharp;

namespace LocalConverter.Core;

internal static class PdfPageRenderer
{
    internal static IEnumerable<SKBitmap> Render(string source, IEnumerable<int> zeroBasedPages, int dpi,
        string? password = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("PDF rendering is supported on Windows.");
        using var stream = File.OpenRead(source);
        foreach (var bitmap in Conversion.ToImages(stream, zeroBasedPages, leaveOpen: true,
                     password: password, options: new RenderOptions(Dpi: dpi)))
            yield return bitmap;
    }

    internal static void Save(SKBitmap bitmap, string destination, bool jpeg)
    {
        using var encoded = bitmap.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png,
            jpeg ? 90 : 100);
        using var stream = File.Create(destination);
        encoded.SaveTo(stream);
    }
}
