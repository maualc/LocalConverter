using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using LocalConverter.Core;

namespace LocalConverter.App;

public partial class MainWindow : Window
{
    public ObservableCollection<FileEntry> Files { get; } = [];
    private bool _busy;
    private bool _allowClose;
    private CancellationTokenSource? _cancellation;
    private Task? _conversionTask;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        HomeNavigation.Content = PdfUiText.Home;
        PdfNavigation.Content = PdfUiText.PdfTools;
        ImageFormat.ItemsSource = ConversionCatalog.ImageTargets.Select(target => target.ToUpperInvariant()).ToArray();
        ImageFormat.SelectedIndex = 0;
        DocumentFormat.ItemsSource = ConversionCatalog.DocumentTargets.Select(target => target.ToUpperInvariant()).ToArray();
        DocumentFormat.SelectedIndex = 0;
        PdfDocxModeSelector.SelectedIndex = 0;
        MediaFormat.ItemsSource = ConversionCatalog.MediaTargets.Select(target => target.ToUpperInvariant()).ToArray();
        MediaFormat.SelectedIndex = 0;
        Files.CollectionChanged += (_, _) => UpdateSummary();
        Loaded += (_, _) => LoadStartupSelection();
        Closing += Window_Closing;
        UpdateSummary();
    }

    private void LoadStartupSelection()
    {
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (args.Length == 2 && args[0] == "--selection-file")
        {
            try { AddPaths(JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[1])) ?? []); }
            catch (Exception) { MessageBox.Show(this, AppText.SelectionReadFailed, "LocalConverter", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { try { File.Delete(args[1]); } catch { } }
        }
        else AddPaths(args);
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
        HomeNavigation.IsEnabled = PdfNavigation.IsEnabled = !_busy;
        ImageFormat.IsEnabled = DocumentFormat.IsEnabled = MediaFormat.IsEnabled = PdfDocxModeSelector.IsEnabled = !_busy;
        ImageQuality.IsEnabled = ImageLossless.IsEnabled = ImageKeepMetadata.IsEnabled = ImageKeepDepth.IsEnabled = ImageBackground.IsEnabled = !_busy;
        CancelButton.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = $"{AppText.CompatibleFiles}|{ConversionCatalog.FileDialogFilter}|{AppText.AllFiles}|*.*" };
        if (dialog.ShowDialog(this) == true) AddPaths(dialog.FileNames);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        foreach (FileEntry item in FilesGrid.SelectedItems.Cast<FileEntry>().ToArray()) Files.Remove(item);
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => Files.Clear();

    private void RowTarget_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { DataContext: FileEntry item, SelectedItem: FileTargetOption selected }
            && item.IsTargetEditable)
            item.SelectedTarget = selected;
    }

    private void PdfDocxMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PdfDocxModeHint is not null)
            PdfDocxModeHint.Text = PdfDocxModeSelector.SelectedIndex == 1
                ? AppText.PdfDocxVisualHint : AppText.PdfDocxEditableHint;
    }

    private void Window_DragOver(object sender, DragEventArgs e) =>
        e.Effects = !_busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!_busy && e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddPaths(paths);
    }

    private void HomeNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var next = new HomeWindow();
        Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void PdfNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var next = new PdfToolsWindow();
        Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private async void Convert_Click(object sender, RoutedEventArgs e)
    {
        _conversionTask = ConvertFilesAsync();
        try { await _conversionTask; }
        finally { _conversionTask = null; }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => RequestCancellation();

    private void RequestCancellation()
    {
        if (_cancellation is null || _cancellation.IsCancellationRequested) return;
        _cancellation.Cancel();
        foreach (var item in Files.Where(file => file.State == FileState.Converting))
            item.Status = AppText.Cancelling;
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_busy || _allowClose) return;
        e.Cancel = true;
        RequestCancellation();
        if (_conversionTask is not null) await _conversionTask;
        _allowClose = true;
        Close();
    }

    private async Task ConvertFilesAsync()
    {
        if (_busy) return;
        _busy = true;
        _cancellation = new CancellationTokenSource();
        UpdateSummary();
        try
        {
        var target = ((string)ImageFormat.SelectedItem).ToLowerInvariant();
        var documentTarget = ((string)DocumentFormat.SelectedItem).ToLowerInvariant();
        var mediaTarget = ((string)MediaFormat.SelectedItem).ToLowerInvariant();
        var imageOptions = new ImageConversionOptions((int)ImageQuality.Value, ImageLossless.IsChecked == true,
            ImageKeepMetadata.IsChecked == true, ImageKeepDepth.IsChecked == true, ImageBackground.Text);
        var files = Files.ToArray();
        var pdfDocxMode = PdfDocxModeSelector.SelectedIndex == 1 ? PdfDocxMode.Visual : PdfDocxMode.Editable;
        var targets = files.ToDictionary(item => item, item => item.SelectedTarget.Target ??
            (ConversionService.Classify(item.Path) switch
            {
                InputKind.Document or InputKind.Pdf => documentTarget,
                InputKind.Media => mediaTarget,
                _ => target
            }));
        foreach (var item in files) item.IsTargetEditable = false;
        Progress.Maximum = files.Length;
        Progress.Value = 0;
        foreach (var item in files)
        {
            if (_cancellation.IsCancellationRequested)
            {
                item.State = FileState.Cancelled;
                item.Status = AppText.Cancelled;
                Progress.Value++;
                continue;
            }
            var kind = ConversionService.Classify(item.Path);
            var selectedTarget = targets[item];
            if (!ConversionCatalog.CanConvert(item.Path, selectedTarget))
            {
                item.State = FileState.Skipped;
                var sameFormat = System.IO.Path.GetExtension(item.Path).TrimStart('.').Equals(selectedTarget, StringComparison.OrdinalIgnoreCase)
                    || kind == InputKind.Image && selectedTarget == "jpg" && System.IO.Path.GetExtension(item.Path).Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                    || kind == InputKind.Image && selectedTarget == "tiff" && System.IO.Path.GetExtension(item.Path).Equals(".tif", StringComparison.OrdinalIgnoreCase);
                item.Status = sameFormat ? AppText.SkippedSameFormat : AppText.SkippedUnavailable;
                Progress.Value++;
                continue;
            }
            item.ProgressPercent = 0;
            item.State = FileState.Converting;
            item.Status = AppText.Converting;
            try
            {
                var fileProgress = new Progress<double>(fraction =>
                {
                    if (item.State != FileState.Converting || _cancellation.IsCancellationRequested) return;
                    item.ProgressPercent = Math.Max(item.ProgressPercent, Math.Clamp(fraction * 100, 0, 99));
                });
                var result = await ConversionService.ConvertDetailedAsync(item.Path, selectedTarget, _cancellation.Token,
                    progress: fileProgress, pdfDocxMode: pdfDocxMode, imageOptions: imageOptions);
                item.ProgressPercent = 100;
                item.State = FileState.Done;
                item.Status = string.Format(AppText.Done, System.IO.Path.GetFileName(result.Path));
                if (result.Warnings.Count > 0)
                    item.Status += " — " + AppText.Warning + ": " + string.Join("; ", result.Warnings.Select(w => w.Message));
            }
            catch (OperationCanceledException)
            {
                item.State = FileState.Cancelled;
                item.Status = AppText.Cancelled;
            }
            catch (Exception ex)
            {
                item.State = FileState.Error;
                item.Status = string.Format(AppText.Error, ExplorerConversionService.FriendlyError(ex));
            }
            Progress.Value++;
        }
        Summary.Text = AppText.Finished(files.Count(f => f.State == FileState.Done),
            files.Count(f => f.State is FileState.Skipped or FileState.Cancelled), files.Count(f => f.State == FileState.Error));
        }
        finally
        {
            _busy = false;
            _cancellation?.Dispose();
            _cancellation = null;
            foreach (var item in Files) item.IsTargetEditable = true;
            UpdateSummary();
        }
    }
}

public enum FileState { Pending, Converting, Done, Skipped, Error, Cancelled }

public sealed record FileTargetOption(string? Target, string Label);

public sealed class FileEntry : INotifyPropertyChanged
{
    private string _status = AppText.Pending;
    private FileState _state = FileState.Pending;
    private double _progressPercent;
    private bool _isTargetEditable = true;
    private FileTargetOption _selectedTarget;

    public FileEntry(string path)
    {
        Path = path;
        var targets = ConversionCatalog.TargetsFor(path);
        TargetOptions = [new(null, AppText.UseGeneralSetting), .. targets.Select(target => new FileTargetOption(target, target.ToUpperInvariant()))];
        _selectedTarget = ConversionService.Classify(path) == InputKind.Media
            ? TargetOptions.First(option => option.Target == "mp3")
            : TargetOptions[0];
    }

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string TypeLabel => ConversionService.Classify(Path) is InputKind.Document or InputKind.Pdf or InputKind.Media ? System.IO.Path.GetExtension(Path)[1..].ToUpperInvariant() : AppText.Image;
    public IReadOnlyList<FileTargetOption> TargetOptions { get; }
    public FileTargetOption SelectedTarget
    {
        get => _selectedTarget;
        set { _selectedTarget = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedTarget))); }
    }
    public bool IsTargetEditable
    {
        get => _isTargetEditable;
        set { _isTargetEditable = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsTargetEditable))); }
    }
    public FileState State
    {
        get => _state;
        set
        {
            if (_state == value) return;
            _state = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ProgressVisibility)));
        }
    }
    public Visibility ProgressVisibility => State is FileState.Converting or FileState.Done ? Visibility.Visible : Visibility.Collapsed;
    public double ProgressPercent
    {
        get => _progressPercent;
        set
        {
            _progressPercent = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ProgressPercent)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ProgressLabel)));
        }
    }
    public string ProgressLabel => $"{Math.Floor(ProgressPercent)}%";
    public string Status
    {
        get => _status;
        set { _status = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}
