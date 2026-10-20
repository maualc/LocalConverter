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
        Loaded += (_, _) => LoadStartupSelection();
        UpdateSummary();
    }

    private void LoadStartupSelection()
    {
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (args.Length == 2 && args[0] == "--selection-file")
        {
            try { AddPaths(JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[1])) ?? []); }
            catch (Exception ex) { MessageBox.Show(this, "No se pudo leer la selección: " + ex.Message, "LocalConverter", MessageBoxButton.OK, MessageBoxImage.Warning); }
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
        Summary.Text = Files.Count == 1 ? "1 archivo" : $"{Files.Count} archivos";
        ConvertButton.IsEnabled = !_busy && Files.Count > 0;
        RemoveButton.IsEnabled = !_busy && Files.Count > 0;
        ClearButton.IsEnabled = !_busy && Files.Count > 0;
        AddButton.IsEnabled = !_busy;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = "Archivos compatibles|*.webp;*.png;*.jpg;*.jpeg;*.docx|Todos los archivos|*.*" };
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

    private async void Convert_Click(object sender, RoutedEventArgs e)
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
                item.Status = "Omitido: ya tiene ese formato";
                Progress.Value++;
                continue;
            }
            item.Status = "Convirtiendo…";
            try
            {
                var result = await ConversionService.ConvertAsync(item.Path, target);
                item.Status = "Hecho: " + System.IO.Path.GetFileName(result);
            }
            catch (Exception ex) { item.Status = "Error: " + ex.Message; }
            Progress.Value++;
        }
        _busy = false;
        UpdateSummary();
        Summary.Text = $"Terminado: {files.Count(f => f.Status.StartsWith("Hecho:"))} convertidos, {files.Count(f => f.Status.StartsWith("Omitido:"))} omitidos, {files.Count(f => f.Status.StartsWith("Error:"))} errores";
    }
}

public sealed class FileEntry(string path) : INotifyPropertyChanged
{
    private string _status = "Pendiente";
    public string Path { get; } = path;
    public string Name => System.IO.Path.GetFileName(Path);
    public string TypeLabel => ConversionService.Classify(Path) == InputKind.Document ? "DOCX" : "Imagen";
    public string Status
    {
        get => _status;
        set { _status = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}
