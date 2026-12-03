using System.Runtime.ExceptionServices;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LocalConverter.App;

namespace LocalConverter.UiTests;

public sealed class MainWindowTests
{
    [Fact]
    public void IndividualTargetsOverrideTheImageDefault()
    {
        RunOnSta(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "LocalConverterUiTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            MainWindow? window = null;
            try
            {
                var first = Path.Combine(folder, "first.jpg");
                var second = Path.Combine(folder, "second.jpg");
                WriteJpeg(first);
                WriteJpeg(second);

                window = new MainWindow();
                var firstEntry = new FileEntry(first);
                var secondEntry = new FileEntry(second);
                window.Files.Add(firstEntry);
                window.Files.Add(secondEntry);
                window.Show();
                var grid = Assert.IsType<DataGrid>(window.FindName("FilesGrid"));
                grid.UpdateLayout();

                var imageDefault = Assert.IsType<ComboBox>(window.FindName("ImageFormat"));
                imageDefault.SelectedItem = "PNG";
                SelectTarget(grid, firstEntry, "webp");
                SelectTarget(grid, secondEntry, "tiff");
                Assert.Equal("webp", firstEntry.SelectedTarget.Target);
                Assert.Equal("tiff", secondEntry.SelectedTarget.Target);

                var button = Assert.IsType<Button>(window.FindName("ConvertButton"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForConversion(firstEntry, secondEntry);

                Assert.Equal(FileState.Done, firstEntry.State);
                Assert.Equal(FileState.Done, secondEntry.State);
                Assert.True(File.Exists(Path.Combine(folder, "first.webp")));
                Assert.True(File.Exists(Path.Combine(folder, "second.tiff")));
                Assert.False(File.Exists(Path.Combine(folder, "first.png")));
                Assert.False(File.Exists(Path.Combine(folder, "second.png")));
                Assert.Equal(40, grid.RowHeight);
            }
            finally
            {
                window?.Close();
                Directory.Delete(folder, recursive: true);
            }
        });
    }

    [Fact]
    public void MediaRowsStartWithMp3Selected()
    {
        var entry = new FileEntry("sample.avi");
        Assert.Equal("mp3", entry.SelectedTarget.Target);
    }

    [Fact]
    public void FilesGridAllowsColumnResizingAndSeparatesOutputFromStatus()
    {
        RunOnSta(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "LocalConverterUiTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            MainWindow? window = null;
            try
            {
                var sample = Path.Combine(folder, "sample.jpg");
                WriteJpeg(sample);

                window = new MainWindow();
                var entry = new FileEntry(sample);
                window.Files.Add(entry);
                window.Show();
                var grid = Assert.IsType<DataGrid>(window.FindName("FilesGrid"));
                grid.UpdateLayout();

                Assert.True(grid.CanUserResizeColumns);
                Assert.All(grid.Columns, column =>
                {
                    Assert.True(column.CanUserResize);
                    Assert.True(column.MinWidth >= 60);
                });

                var row = Assert.IsType<DataGridRow>(grid.ItemContainerGenerator.ContainerFromItem(entry));
                var combo = Assert.IsType<ComboBox>(FindDescendant<ComboBox>(row));
                var statusText = FindDescendants<TextBlock>(row)
                    .First(tb => string.Equals(tb.Text, entry.Status, StringComparison.Ordinal));

                var comboRight = combo.TranslatePoint(new Point(combo.ActualWidth, 0), row).X;
                var statusLeft = statusText.TranslatePoint(new Point(0, 0), row).X;
                Assert.True(statusLeft - comboRight >= 16,
                    $"Expected horizontal spacing between Output ComboBox ({comboRight:F1}) and Status text ({statusLeft:F1}).");
            }
            finally
            {
                window?.Close();
                Directory.Delete(folder, recursive: true);
            }
        });
    }

    [EngineFact("LOCALCONVERTER_SOFFICE")]
    public void DocumentTargetOverridesThePdfDefault()
    {
        RunOnSta(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "LocalConverterUiTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            MainWindow? window = null;
            try
            {
                var source = Path.Combine(folder, "note.rtf");
                File.WriteAllText(source, @"{\rtf1\ansi Individual output test}");
                window = new MainWindow();
                var entry = new FileEntry(source);
                window.Files.Add(entry);
                window.Show();
                var grid = Assert.IsType<DataGrid>(window.FindName("FilesGrid"));
                grid.UpdateLayout();

                var documentDefault = Assert.IsType<ComboBox>(window.FindName("DocumentFormat"));
                documentDefault.SelectedItem = "PDF";
                SelectTarget(grid, entry, "txt");
                var button = Assert.IsType<Button>(window.FindName("ConvertButton"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForConversion(entry);

                Assert.Equal(FileState.Done, entry.State);
                Assert.Contains("Individual output test", File.ReadAllText(Path.Combine(folder, "note.txt")));
                Assert.False(File.Exists(Path.Combine(folder, "note.pdf")));
            }
            finally
            {
                window?.Close();
                Directory.Delete(folder, recursive: true);
            }
        });
    }

    private static void SelectTarget(DataGrid grid, FileEntry entry, string target)
    {
        grid.ScrollIntoView(entry);
        grid.UpdateLayout();
        var row = Assert.IsType<DataGridRow>(grid.ItemContainerGenerator.ContainerFromItem(entry));
        Assert.InRange(row.ActualHeight, 38, 42);
        var combo = FindDescendant<ComboBox>(row);
        Assert.NotNull(combo);
        combo.SelectedItem = Assert.Single(entry.TargetOptions, option => option.Target == target);
        grid.UpdateLayout();
    }

    private static T? FindDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } descendant) return descendant;
        }
        return null;
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) yield return match;
            foreach (var descendant in FindDescendants<T>(child)) yield return descendant;
        }
    }

    private static void WaitForConversion(params FileEntry[] entries)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        timer.Tick += (_, _) =>
        {
            if (entries.All(entry => entry.State is FileState.Done or FileState.Error or FileState.Skipped)
                || DateTime.UtcNow > deadline)
                frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static void WriteJpeg(string path)
    {
        var pixels = new byte[2 * 2 * 4];
        var image = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, pixels, 8);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
