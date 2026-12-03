using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using LocalConverter.Core;

namespace LocalConverter.App;

public partial class MainWindow : Window
{
    private static readonly Regex HexColorRegex = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    public ObservableCollection<FileEntry> Files { get; } = [];
    private bool _busy;
    private bool _allowClose;
    private bool _backgroundValid = true;
    private bool _updatingLanguage;
    private string? _outputDirectory;
    private CancellationTokenSource? _cancellation;
    private Task? _conversionTask;

    public MainWindow() : this(loadStartupSelection: true) { }

    internal MainWindow(bool loadStartupSelection)
    {
        InitializeComponent();
        DataContext = this;
        HomeNavigation.Content = PdfUiText.Home;
        PdfNavigation.Content = PdfUiText.PdfTools;
        _updatingLanguage = true;
        try { AppLanguage.PopulateSelector(LanguageSelector); }
        finally { _updatingLanguage = false; }
        ImageFormat.ItemsSource = ConversionCatalog.ImageTargets.Select(target => target.ToUpperInvariant()).ToArray();
        DocumentFormat.ItemsSource = ConversionCatalog.DocumentTargets.Select(target => target.ToUpperInvariant()).ToArray();
        MediaFormat.ItemsSource = ConversionCatalog.MediaTargets.Select(target => target.ToUpperInvariant()).ToArray();

        ApplySettings(AppSettings.Load());
        UpdateOutputFolderLabel();
        Files.CollectionChanged += (_, _) => UpdateSummary();
        if (loadStartupSelection) Loaded += (_, _) => LoadStartupSelection();
        Closing += Window_Closing;
        UpdateSummary();
    }

    private void ApplySettings(AppSettings settings)
    {
        ImageFormat.SelectedItem = ConversionCatalog.ImageTargets
            .Select(t => t.ToUpperInvariant()).FirstOrDefault(t => t == settings.ImageFormat) ?? "JPG";
        DocumentFormat.SelectedItem = ConversionCatalog.DocumentTargets
            .Select(t => t.ToUpperInvariant()).FirstOrDefault(t => t == settings.DocumentFormat) ?? "PDF";
        MediaFormat.SelectedItem = ConversionCatalog.MediaTargets
            .Select(t => t.ToUpperInvariant()).FirstOrDefault(t => t == settings.MediaFormat) ?? "MP3";
        PdfDocxModeSelector.SelectedIndex = Math.Clamp(settings.PdfDocxModeIndex, 0, 1);
        ImageQuality.Value = Math.Clamp(settings.ImageQuality, 1, 100);
        ImageLossless.IsChecked = settings.ImageLossless;
        ImageKeepMetadata.IsChecked = settings.ImageKeepMetadata;
        ImageKeepDepth.IsChecked = settings.ImageKeepDepth;
        ImageBackground.Text = HexColorRegex.IsMatch(settings.JpegBackground ?? "") ? settings.JpegBackground : "#FFFFFF";
        _outputDirectory = !string.IsNullOrWhiteSpace(settings.OutputDirectory) && Directory.Exists(settings.OutputDirectory)
            ? settings.OutputDirectory : null;
    }

    private void SaveCurrentSettings()
    {
        new AppSettings
        {
            ImageFormat = ImageFormat.SelectedItem as string ?? "JPG",
            DocumentFormat = DocumentFormat.SelectedItem as string ?? "PDF",
            MediaFormat = MediaFormat.SelectedItem as string ?? "MP3",
            PdfDocxModeIndex = PdfDocxModeSelector.SelectedIndex,
            ImageQuality = (int)ImageQuality.Value,
            ImageLossless = ImageLossless.IsChecked == true,
            ImageKeepMetadata = ImageKeepMetadata.IsChecked == true,
            ImageKeepDepth = ImageKeepDepth.IsChecked == true,
            JpegBackground = _backgroundValid ? ImageBackground.Text : "#FFFFFF",
            OutputDirectory = _outputDirectory,
            Language = AppLanguage.CurrentCode
        }.Save();
    }

    private void UpdateOutputFolderLabel()
    {
        ResetOutputFolderButton.ToolTip = PdfUiText.T("Guardar junto al original", "Save beside source");
        if (string.IsNullOrWhiteSpace(_outputDirectory))
        {
            OutputFolderButton.Content = PdfUiText.T("Destino: junto al original", "Output: beside source");
            OutputFolderButton.ToolTip = PdfUiText.T("Elegir una carpeta de salida común", "Choose a shared output folder");
            ResetOutputFolderButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            var folderName = Path.GetFileName(_outputDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            OutputFolderButton.Content = PdfUiText.T($"Destino: {folderName}", $"Output: {folderName}");
            OutputFolderButton.ToolTip = _outputDirectory;
            ResetOutputFolderButton.Visibility = Visibility.Visible;
        }
    }

    private void OutputFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = PdfUiText.Destination,
            InitialDirectory = _outputDirectory ?? (Files.FirstOrDefault()?.Path is { } first ? Path.GetDirectoryName(first) : null)
        };
        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            _outputDirectory = dialog.FolderName;
            UpdateOutputFolderLabel();
            SaveCurrentSettings();
        }
    }

    private void ResetOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        _outputDirectory = null;
        UpdateOutputFolderLabel();
        SaveCurrentSettings();
    }

    private void ImageBackground_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ImageBackground is null) return;
        _backgroundValid = HexColorRegex.IsMatch(ImageBackground.Text ?? "");
        ImageBackground.BorderBrush = _backgroundValid
            ? new SolidColorBrush(Color.FromRgb(175, 194, 199))
            : new SolidColorBrush(Color.FromRgb(185, 45, 45));
        UpdateSummary();
    }

    private void FilesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FilesGrid.SelectedItem is FileEntry { OutputPath: { Length: > 0 } outputPath } && File.Exists(outputPath))
            WindowsNotifier.RevealInExplorer(outputPath);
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
            if (Directory.Exists(path))
            {
                try
                {
                    foreach (var nested in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    {
                        if (ConversionService.Classify(nested) != InputKind.Unsupported && known.Add(nested))
                            Files.Add(new FileEntry(nested));
                    }
                }
                catch { }
                continue;
            }
            if (!File.Exists(path) || ConversionService.Classify(path) == InputKind.Unsupported || !known.Add(path)) continue;
            Files.Add(new FileEntry(path));
        }
    }

    private void UpdateSummary()
    {
        if (EmptyHint is null || ConvertButton is null) return;
        EmptyHint.Visibility = Files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = AppText.FileCount(Files.Count);
        ConvertButton.IsEnabled = !_busy && Files.Count > 0 && _backgroundValid;
        RemoveButton.IsEnabled = !_busy && Files.Count > 0;
        ClearButton.IsEnabled = !_busy && Files.Count > 0;
        AddButton.IsEnabled = !_busy;
        OutputFolderButton.IsEnabled = ResetOutputFolderButton.IsEnabled = !_busy;
        HomeNavigation.IsEnabled = PdfNavigation.IsEnabled = LanguageSelector.IsEnabled = !_busy;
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

    private void LanguageSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingLanguage || _busy || LanguageSelector.SelectedItem is not LanguageOption option
            || option.Code == AppLanguage.CurrentCode)
            return;
        AppLanguage.Apply(option.Code);
        SaveCurrentSettings();
        var existingFiles = Files.Select(f => (f.Path, f.SelectedTarget.Target)).ToArray();
        var next = new MainWindow(loadStartupSelection: false);
        foreach (var (path, target) in existingFiles)
        {
            var entry = new FileEntry(path);
            if (target is not null && entry.TargetOptions.FirstOrDefault(o => o.Target == target) is { } match)
                entry.SelectedTarget = match;
            next.Files.Add(entry);
        }
        AppSettings.CopyWindowBounds(this, next);
        if (Application.Current is not null) Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void HomeNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SaveCurrentSettings();
        var next = new HomeWindow();
        AppSettings.CopyWindowBounds(this, next);
        if (Application.Current is not null) Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void PdfNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SaveCurrentSettings();
        var next = new PdfToolsWindow();
        AppSettings.CopyWindowBounds(this, next);
        if (Application.Current is not null) Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private async void Convert_Click(object sender, RoutedEventArgs e)
    {
        SaveCurrentSettings();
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
        SaveCurrentSettings();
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
            var outputDirectory = _outputDirectory;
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

            var runnable = new List<FileEntry>();
            foreach (var item in files)
            {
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
                runnable.Add(item);
            }

            // Batch multiple LibreOffice documents sharing the same target format to avoid repeated cold starts.
            var docGroups = runnable
                .Where(item => ConversionService.Classify(item.Path) == InputKind.Document)
                .GroupBy(item => targets[item], StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .ToArray();
            var batchedSet = docGroups.SelectMany(group => group).ToHashSet();
            var individualItems = runnable.Where(item => !batchedSet.Contains(item)).ToArray();

            var token = _cancellation.Token;
            var batchTasks = docGroups.Select(async group =>
            {
                var groupItems = group.ToArray();
                await Dispatcher.InvokeAsync(() =>
                {
                    foreach (var item in groupItems)
                    {
                        item.ProgressPercent = 15;
                        item.State = FileState.Converting;
                        item.Status = AppText.Converting;
                    }
                });
                try
                {
                    var results = await ConversionService.ConvertDocumentBatchAsync(
                        groupItems.Select(item => item.Path).ToArray(), group.Key, token, outputDirectory);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        foreach (var item in groupItems)
                        {
                            if (results.TryGetValue(item.Path, out var result))
                            {
                                item.OutputPath = result.Path;
                                item.ProgressPercent = 100;
                                item.State = FileState.Done;
                                item.Status = string.Format(AppText.Done, System.IO.Path.GetFileName(result.Path));
                            }
                            else
                            {
                                item.State = FileState.Error;
                                item.Status = string.Format(AppText.Error, AppText.DocumentFailed);
                            }
                            Progress.Value++;
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        foreach (var item in groupItems)
                        {
                            item.State = FileState.Cancelled;
                            item.Status = AppText.Cancelled;
                            Progress.Value++;
                        }
                    });
                }
                catch (Exception ex)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        foreach (var item in groupItems)
                        {
                            item.State = FileState.Error;
                            item.Status = string.Format(AppText.Error, ExplorerConversionService.FriendlyError(ex));
                            Progress.Value++;
                        }
                    });
                }
            }).ToList();

            var maxParallel = Math.Clamp(Environment.ProcessorCount, 2, 6);
            var parallelTask = Parallel.ForEachAsync(individualItems, new ParallelOptions
            {
                MaxDegreeOfParallelism = maxParallel,
                CancellationToken = CancellationToken.None
            }, async (item, parallelCt) =>
            {
                if (token.IsCancellationRequested)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        item.State = FileState.Cancelled;
                        item.Status = AppText.Cancelled;
                        Progress.Value++;
                    });
                    return;
                }
                await Dispatcher.InvokeAsync(() =>
                {
                    item.ProgressPercent = 0;
                    item.State = FileState.Converting;
                    item.Status = AppText.Converting;
                });
                try
                {
                    var fileProgress = new Progress<double>(fraction =>
                    {
                        _ = Dispatcher.InvokeAsync(() =>
                        {
                            if (item.State != FileState.Converting || token.IsCancellationRequested) return;
                            item.ProgressPercent = Math.Max(item.ProgressPercent, Math.Clamp(fraction * 100, 0, 99));
                        });
                    });
                    var result = await ConversionService.ConvertDetailedAsync(item.Path, targets[item], token,
                        progress: fileProgress, pdfDocxMode: pdfDocxMode, imageOptions: imageOptions,
                        outputDirectory: outputDirectory);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        item.OutputPath = result.Path;
                        item.ProgressPercent = 100;
                        item.State = FileState.Done;
                        item.Status = string.Format(AppText.Done, System.IO.Path.GetFileName(result.Path));
                        if (result.Warnings.Count > 0)
                            item.Status += " — " + AppText.Warning + ": " + string.Join("; ", result.Warnings.Select(w => w.Message));
                        Progress.Value++;
                    });
                }
                catch (OperationCanceledException)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        item.State = FileState.Cancelled;
                        item.Status = AppText.Cancelled;
                        Progress.Value++;
                    });
                }
                catch (Exception ex)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        item.State = FileState.Error;
                        item.Status = string.Format(AppText.Error, ExplorerConversionService.FriendlyError(ex));
                        Progress.Value++;
                    });
                }
            });

            batchTasks.Add(parallelTask);
            await Task.WhenAll(batchTasks);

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
            ? TargetOptions.FirstOrDefault(option => option.Target == "mp3") ?? TargetOptions[0]
            : TargetOptions[0];
    }

    public string Path { get; }
    public string? OutputPath { get; set; }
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
