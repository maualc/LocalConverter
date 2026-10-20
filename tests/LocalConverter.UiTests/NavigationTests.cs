using System.Runtime.ExceptionServices;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LocalConverter.App;
using PdfSharp.Pdf;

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
                Assert.Equal(15, panel.Children.Count);
                Assert.Equal(Visibility.Visible, ((FrameworkElement)pdf.FindName("CatalogHost")!).Visibility);
                ((Button)panel.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(Visibility.Visible, ((FrameworkElement)pdf.FindName("WorkspaceHost")!).Visibility);
                Assert.Equal(Visibility.Collapsed, ((FrameworkElement)pdf.FindName("CatalogHost")!).Visibility);
                pdf.UpdateLayout();
                SaveCapture(pdf, Environment.GetEnvironmentVariable("LOCALCONVERTER_PDF_WORKSPACE_CAPTURE"));
                ((Button)pdf.FindName("BackToToolsButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(Visibility.Visible, ((FrameworkElement)pdf.FindName("CatalogHost")!).Visibility);
                SaveCapture(home, Environment.GetEnvironmentVariable("LOCALCONVERTER_HOME_CAPTURE"));
                SaveCapture(pdf, Environment.GetEnvironmentVariable("LOCALCONVERTER_UI_CAPTURE"));
            }
            finally { pdf.Close(); home.Close(); }
        });
    }

    [Fact]
    public void PdfPageSelectionAndSplitRangesRender()
    {
        var path = Path.Combine(Path.GetTempPath(), "localconverter-ui-" + Guid.NewGuid().ToString("N") + ".pdf");
        var previousQpdf = Environment.GetEnvironmentVariable("LOCALCONVERTER_QPDF");
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        Environment.SetEnvironmentVariable("LOCALCONVERTER_QPDF", Path.Combine(root, "artifacts", "stage", "engine", "qpdf", "bin", "qpdf.exe"));
        try
        {
            using (var document = new PdfDocument())
            {
                for (var page = 0; page < 8; page++) document.AddPage();
                document.Save(path);
            }
            RunSta(() =>
            {
                var window = new PdfToolsWindow();
                try
                {
                    window.Show();
                    var tools = (WrapPanel)window.FindName("ToolsPanel")!;
                    ((Button)tools.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var add = typeof(PdfToolsWindow).GetMethod("AddFilesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var task = (Task)add.Invoke(window, [new[] { path }])!;
                    PumpUntil(window, () => task.IsCompleted);
                    task.GetAwaiter().GetResult();
                    var panel = (WrapPanel)window.FindName("PagesPanel")!;
                    PumpUntil(window, () => panel.Children.Count == 8);
                    Assert.Equal(8, panel.Children.Count);
                    ((Button)window.FindName("SelectEvenButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var pages = (TextBox)window.FindName("PagesBox")!;
                    Assert.Equal("2,4,6,8", pages.Text);
                    pages.Text = "1,3,5-8";
                    Assert.Equal(6, panel.Children.Cast<ToggleButton>().Count(tile => tile.IsChecked == true));
                    pages.Text = "1,9";
                    Assert.False(((Button)window.FindName("RunButton")!).IsEnabled);
                    Assert.Equal(Visibility.Visible, ((TextBlock)window.FindName("SelectionError")!).Visibility);
                    pages.Text = "1,3,5-8";
                    Assert.True(((Button)window.FindName("RunButton")!).IsEnabled);

                    ((Button)window.FindName("BackToToolsButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ((Button)tools.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ((RadioButton)window.FindName("SplitRangesRadio")!).IsChecked = true;
                    var ranges = (StackPanel)window.FindName("RangesPanel")!;
                    Assert.Single(ranges.Children);
                    ((Button)window.FindName("AddRangeButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(2, ranges.Children.Count);
                    var lastRow = (StackPanel)ranges.Children[1];
                    ((TextBox)lastRow.Children[2]).Text = "10";
                    Assert.False(((Button)window.FindName("RunButton")!).IsEnabled);
                    ((TextBox)lastRow.Children[2]).Text = "8";
                    Assert.True(((Button)window.FindName("RunButton")!).IsEnabled);
                    window.UpdateLayout();
                    SaveCapture(window, Environment.GetEnvironmentVariable("LOCALCONVERTER_PDF_PAGES_CAPTURE"));
                }
                finally { window.Close(); }
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALCONVERTER_QPDF", previousQpdf);
            File.Delete(path);
        }
    }

    private static void PumpUntil(Window window, Func<bool> done)
    {
        if (done()) return;
        var frame = new DispatcherFrame();
        var started = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            if (done() || DateTime.UtcNow - started > TimeSpan.FromSeconds(15))
            {
                timer.Stop();
                frame.Continue = false;
            }
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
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
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                action();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
