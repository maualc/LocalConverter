using System.Runtime.ExceptionServices;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LocalConverter.App;

namespace LocalConverter.UiTests;

public sealed class NavigationTests
{
    [Fact]
    public void HomeAndPdfCatalogRender()
    {
        RunSta(() =>
        {
            var home = new HomeWindow();
            var pdf = new PdfToolsWindow();
            try
            {
                home.Show();
                pdf.Show();
                home.UpdateLayout();
                pdf.UpdateLayout();
                Assert.NotNull(home.FindName("ConvertCard"));
                Assert.NotNull(home.FindName("PdfCard"));
                var panel = Assert.IsType<WrapPanel>(pdf.FindName("ToolsPanel"));
                Assert.Equal(17, panel.Children.Count);
                SaveCapture(home, Environment.GetEnvironmentVariable("LOCALCONVERTER_HOME_CAPTURE"));
                SaveCapture(pdf, Environment.GetEnvironmentVariable("LOCALCONVERTER_UI_CAPTURE"));
            }
            finally { pdf.Close(); home.Close(); }
        });
    }

    private static void SaveCapture(Window window, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
