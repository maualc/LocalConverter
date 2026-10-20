using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using LocalConverter.Core;

namespace LocalConverter.App;

public partial class MainWindow : Window
{
    public ObservableCollection<FileEntry> Files { get; } = [];
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        Files.CollectionChanged += (_, _) => UpdateSummary();
        Loaded += async (_, _) => { if (LoadStartupSelection()) await ConvertFilesAsync(); };
        UpdateSummary();
    }

    private bool LoadStartupSelection()
    {
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (args.Length >= 2 && args[0] == "--selection-file")
        {
            try
            {
                var paths = JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[1])) ?? [];
                if (args.Length == 4 && args[2] == "--target")
                {
                    var target = args[3].ToLowerInvariant();
                    if (target == "pdf") AddPaths(paths.Where(path => ConversionService.Classify(path) == InputKind.Document));
                    else if (Enum.TryParse<ImageOutput>(target, true, out var imageTarget))
                    {
                        ImageFormat.SelectedIndex = (int)imageTarget;
                        AddPaths(paths.Where(path => ConversionService.Classify(path) == InputKind.Image));
                    }
                    return Files.Count > 0;
                }
                AddPaths(paths);
            }
            catch (Exception) { MessageBox.Show(this, AppText.SelectionReadFailed, "LocalConverter", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { try { File.Delete(args[1]); } catch { } }
        }
        else AddPaths(args);
        return false;
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        var known = Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (!File.Exists(path) || ConversionService.Classify(path) == InputKind.Unsupported || !known.Add(path)) continue;
            Files.Add(new FileEntry(path));
        }
    }

    private void UpdateSummary()
    {
        EmptyHint.Visibility = Files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = AppText.FileCount(Files.Count);
        ConvertButton.IsEnabled = !_busy && Files.Count > 0;
        RemoveButton.IsEnabled = !_busy && Files.Count > 0;
        ClearButton.IsEnabled = !_busy && Files.Count > 0;
        AddButton.IsEnabled = !_busy;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = $"{AppText.CompatibleFiles}|*.webp;*.png;*.jpg;*.jpeg;*.docx|{AppText.AllFiles}|*.*" };
        if (dialog.ShowDialog(this) == true) AddPaths(dialog.FileNames);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        foreach (FileEntry item in FilesGrid.SelectedItems.Cast<FileEntry>().ToArray()) Files.Remove(item);
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => Files.Clear();

    private void Window_DragOver(object sender, DragEventArgs e) =>
        e.Effects = !_busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!_busy && e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddPaths(paths);
    }

    private async void Convert_Click(object sender, RoutedEventArgs e) => await ConvertFilesAsync();

    private async Task ConvertFilesAsync()
    {
        if (_busy) return;
        _busy = true;
        UpdateSummary();
        var target = (ImageOutput)ImageFormat.SelectedIndex;
        var files = Files.ToArray();
        Progress.Maximum = files.Length;
        Progress.Value = 0;
        foreach (var item in files)
        {
            if (ConversionService.Classify(item.Path) == InputKind.Image && ConversionService.IsSameImageFormat(item.Path, target))
            {
                item.State = FileState.Skipped;
                item.Status = AppText.SkippedSameFormat;
                Progress.Value++;
                continue;
            }
            item.State = FileState.Converting;
            item.Status = AppText.Converting;
            try
            {
                var result = await ConversionService.ConvertAsync(item.Path, target);
                item.State = FileState.Done;
                item.Status = string.Format(AppText.Done, System.IO.Path.GetFileName(result));
            }
            catch (Exception ex)
            {
                item.State = FileState.Error;
                var message = ex switch
                {
                    FileNotFoundException missing when missing.FileName?.EndsWith("soffice.com", StringComparison.OrdinalIgnoreCase) == true
                        || missing.FileName?.EndsWith("soffice.exe", StringComparison.OrdinalIgnoreCase) == true => AppText.EngineMissing,
                    FileNotFoundException => AppText.FileNotFound,
                    NotSupportedException or TimeoutException or InvalidOperationException => ex.Message,
                    _ => AppText.ConversionFailed
                };
                item.Status = string.Format(AppText.Error, message);
            }
            Progress.Value++;
        }
        _busy = false;
        UpdateSummary();
        Summary.Text = AppText.Finished(files.Count(f => f.State == FileState.Done),
            files.Count(f => f.State == FileState.Skipped), files.Count(f => f.State == FileState.Error));
    }
}

public enum FileState { Pending, Converting, Done, Skipped, Error }

public sealed class FileEntry(string path) : INotifyPropertyChanged
{
    private string _status = AppText.Pending;
    public string Path { get; } = path;
    public string Name => System.IO.Path.GetFileName(Path);
    public string TypeLabel => ConversionService.Classify(Path) == InputKind.Document ? "DOCX" : AppText.Image;
    public FileState State { get; set; } = FileState.Pending;
    public string Status
    {
        get => _status;
        set { _status = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}
