using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using LocalConverter.Core;
using Microsoft.Win32;

namespace LocalConverter.App;

public partial class PdfToolsWindow : Window
{
    private readonly ObservableCollection<PdfInput> _inputs = [];
    private readonly List<int> _pageOrder = [];
    private readonly HashSet<int> _selectedPages = [];
    private readonly Dictionary<int, ToggleButton> _pageButtons = [];
    private readonly string _previewDirectory = Path.Combine(Path.GetTempPath(), "LocalConverter", "preview-" + Guid.NewGuid().ToString("N"));
    private CancellationTokenSource? _cancellation;
    private PdfAction _action = PdfAction.Merge;
    private bool _syncingSelection;
    private int _visiblePages;

    public PdfToolsWindow()
    {
        InitializeComponent();
        Directory.CreateDirectory(_previewDirectory);
        Closed += (_, _) => { _cancellation?.Cancel(); try { Directory.Delete(_previewDirectory, true); } catch { } };
        TitleText.Text = PdfUiText.PdfTools;
        HomeButton.Content = PdfUiText.Home;
        ConvertButton.Content = PdfUiText.Convert;
        ChooseToolText.Text = PdfUiText.ChooseTool;
        InputTitle.Text = PdfUiText.InputFiles;
        PagesTitle.Text = PdfUiText.Pages;
        AddButton.Content = PdfUiText.PickFiles;
        FileUpButton.Content = PageUpButton.Content = PdfUiText.MoveUp;
        FileDownButton.Content = PageDownButton.Content = PdfUiText.MoveDown;
        RemoveButton.Content = PdfUiText.Remove;
        MoreButton.Content = PdfUiText.T("Más páginas", "More pages");
        PagesLabel.Text = PdfUiText.Pages;
        RangesLabel.Text = PdfUiText.Ranges;
        TextLabel.Text = PdfUiText.ExtraText;
        PasswordLabel.Text = PdfUiText.Password;
        NewPasswordLabel.Text = PdfUiText.NewPassword;
        RunButton.Content = PdfUiText.Run;
        CancelButton.Content = PdfUiText.Cancel;
        InputsList.ItemsSource = _inputs;
        RotationBox.SelectedIndex = 0;
        foreach (var action in Enum.GetValues<PdfAction>())
        {
            var button = new Button
            {
                Content = PdfUiText.Label(action), Tag = action, Width = 180,
                Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(13, 11, 13, 11),
                FontWeight = FontWeights.SemiBold
            };
            button.Click += (_, _) => SelectAction((PdfAction)button.Tag);
            ToolsPanel.Children.Add(button);
        }
        SelectAction(PdfAction.Merge);
        StatusText.Text = PdfUiText.NoFiles;
        UpdateState();
    }

    private void SelectAction(PdfAction action)
    {
        _action = action;
        OperationTitle.Text = PdfUiText.Label(action);
        foreach (Button button in ToolsPanel.Children)
        {
            var selected = (PdfAction)button.Tag == action;
            button.Background = selected ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(6, 125, 114)) : System.Windows.Media.Brushes.White;
            button.Foreground = selected ? System.Windows.Media.Brushes.White : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(23, 43, 57));
        }
        var pages = action is PdfAction.Extract or PdfAction.Delete or PdfAction.Reorder or PdfAction.Rotate or PdfAction.Crop
            or PdfAction.Number or PdfAction.Watermark or PdfAction.PdfToJpg or PdfAction.PdfToPng;
        PagesLabel.Visibility = PagesBox.Visibility = pages ? Visibility.Visible : Visibility.Collapsed;
        RangesLabel.Visibility = RangesBox.Visibility = action == PdfAction.SplitRanges ? Visibility.Visible : Visibility.Collapsed;
        OptionsLabel.Visibility = RotationBox.Visibility = CropBox.Visibility = action is PdfAction.Rotate or PdfAction.Crop ? Visibility.Visible : Visibility.Collapsed;
        RotationBox.Visibility = action == PdfAction.Rotate ? Visibility.Visible : Visibility.Collapsed;
        CropBox.Visibility = action == PdfAction.Crop ? Visibility.Visible : Visibility.Collapsed;
        OptionsLabel.Text = action == PdfAction.Rotate ? PdfUiText.T("Giro", "Rotation") : PdfUiText.T("Margen en puntos", "Margin in points");
        TextLabel.Visibility = WatermarkBox.Visibility = action == PdfAction.Watermark ? Visibility.Visible : Visibility.Collapsed;
        PasswordLabel.Visibility = PasswordBox.Visibility = action == PdfAction.ImagesToPdf ? Visibility.Collapsed : Visibility.Visible;
        NewPasswordLabel.Visibility = NewPasswordBox.Visibility = action == PdfAction.Protect ? Visibility.Visible : Visibility.Collapsed;
        HintText.Text = action == PdfAction.CompressImages ? PdfUiText.LossyWarning
            : action == PdfAction.Reorder ? PdfUiText.T("Mueve las miniaturas con las flechas; deben permanecer todas las páginas.", "Move thumbnails with the arrows; all pages must remain.")
            : action == PdfAction.Crop ? PdfUiText.T("Recorta el mismo margen de los cuatro lados sin alterar el contenido original.", "Crop the same margin on all four sides without changing the source.")
            : PdfUiText.T("El original no se modifica. Elige dónde guardar el resultado.", "The source is not changed. Choose where to save the result.");
        if (action == PdfAction.ImagesToPdf && _inputs.Any(input => !input.IsImage)) _inputs.Clear();
        if (action != PdfAction.ImagesToPdf && _inputs.Any(input => input.IsImage)) _inputs.Clear();
        UpdateState();
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var images = _action == PdfAction.ImagesToPdf;
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = images ? "JPG / PNG|*.jpg;*.jpeg;*.png" : "PDF|*.pdf"
        };
        if (dialog.ShowDialog(this) == true) await AddFilesAsync(dialog.FileNames);
    }

    private async Task AddFilesAsync(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (!File.Exists(path) || _inputs.Any(input => input.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
            var image = _action == PdfAction.ImagesToPdf;
            if (image && Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png")) continue;
            if (!image && !Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var password = image ? null : PasswordBox.Password;
                int count;
                for (var attempt = 0; ; attempt++)
                {
                    try { count = image ? 1 : await PdfOperationService.GetPageCountAsync(path, password); break; }
                    catch (InvalidDataException ex) when (!image && attempt < 3 && IsPasswordError(ex))
                    {
                        password = AskPassword(Path.GetFileName(path));
                        if (password is null) throw new OperationCanceledException();
                    }
                }
                _inputs.Add(new PdfInput(path, count, image, password));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                StatusText.Text = $"{Path.GetFileName(path)}: {ex.Message}";
            }
        }
        if (InputsList.SelectedIndex < 0 && _inputs.Count > 0) InputsList.SelectedIndex = 0;
        UpdateState();
    }

    private static bool IsPasswordError(Exception error) => error.Message.Contains("password", StringComparison.OrdinalIgnoreCase)
        || error.Message.Contains("contraseña", StringComparison.OrdinalIgnoreCase);

    private string? AskPassword(string name)
    {
        var dialog = new Window
        {
            Title = PdfUiText.Password, Owner = this, Width = 390, Height = 190,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Background = System.Windows.Media.Brushes.White
        };
        var layout = new StackPanel { Margin = new Thickness(22) };
        layout.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        layout.Children.Add(new TextBlock { Text = PdfUiText.Password, Margin = new Thickness(0, 12, 0, 5) });
        var field = new PasswordBox { Padding = new Thickness(8, 5, 8, 5) };
        layout.Children.Add(field);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var okay = new Button { Content = "OK", MinWidth = 75 };
        okay.Click += (_, _) => dialog.DialogResult = true;
        var cancel = new Button { Content = PdfUiText.Cancel, MinWidth = 75 };
        cancel.Click += (_, _) => dialog.DialogResult = false;
        actions.Children.Add(okay);
        actions.Children.Add(cancel);
        layout.Children.Add(actions);
        dialog.Content = layout;
        return dialog.ShowDialog() == true ? field.Password : null;
    }

    private async void InputsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ClearPages();
        if (InputsList.SelectedItem is PdfInput { IsImage: false } input)
        {
            PasswordBox.Password = input.Password ?? "";
            _pageOrder.AddRange(Enumerable.Range(1, input.PageCount));
            await ShowMorePagesAsync();
        }
        UpdateState();
    }

    private void ClearPages()
    {
        _pageOrder.Clear();
        _selectedPages.Clear();
        _pageButtons.Clear();
        _visiblePages = 0;
        PagesPanel.Children.Clear();
        PagesBox.Text = "";
        MoreButton.IsEnabled = false;
    }

    private async Task ShowMorePagesAsync()
    {
        if (InputsList.SelectedItem is not PdfInput input || input.IsImage) return;
        var stop = Math.Min(_pageOrder.Count, _visiblePages + 8);
        while (_visiblePages < stop)
        {
            var number = _pageOrder[_visiblePages];
            var preview = Path.Combine(_previewDirectory, $"{Guid.NewGuid():N}.png");
            try
            {
                await PdfOperationService.RenderPreviewAsync(input.Path, number, preview, input.Password);
                if (!Equals(InputsList.SelectedItem, input)) return;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(preview);
                bitmap.DecodePixelWidth = 115;
                bitmap.EndInit();
                bitmap.Freeze();
                var content = new StackPanel();
                content.Children.Add(new Image { Source = bitmap, Width = 115, Height = 145, Stretch = System.Windows.Media.Stretch.Uniform });
                content.Children.Add(new TextBlock { Text = number.ToString(), HorizontalAlignment = HorizontalAlignment.Center });
                var button = new ToggleButton { Content = content, Tag = number, IsChecked = _selectedPages.Contains(number), Width = 140, Height = 178, Margin = new Thickness(0, 0, 8, 8) };
                button.Checked += PageToggled;
                button.Unchecked += PageToggled;
                _pageButtons[number] = button;
                PagesPanel.Children.Add(button);
                _visiblePages++;
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
                break;
            }
        }
        MoreButton.IsEnabled = _visiblePages < _pageOrder.Count;
    }

    private void PageToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingSelection) return;
        var button = (ToggleButton)sender;
        var number = (int)button.Tag;
        if (button.IsChecked == true) _selectedPages.Add(number);
        else _selectedPages.Remove(number);
        _syncingSelection = true;
        PagesBox.Text = string.Join(',', _pageOrder.Where(_selectedPages.Contains));
        _syncingSelection = false;
    }

    private void PagesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingSelection || InputsList.SelectedItem is not PdfInput input || input.IsImage) return;
        try
        {
            var selected = string.IsNullOrWhiteSpace(PagesBox.Text) ? [] : PdfPageSelection.Parse(PagesBox.Text, input.PageCount).ToHashSet();
            _syncingSelection = true;
            _selectedPages.Clear();
            _selectedPages.UnionWith(selected);
            foreach (var (number, button) in _pageButtons) button.IsChecked = selected.Contains(number);
            _syncingSelection = false;
        }
        catch (ArgumentException) { _syncingSelection = false; }
    }

    private async void More_Click(object sender, RoutedEventArgs e) => await ShowMorePagesAsync();

    private void MoveFile(int offset)
    {
        var index = InputsList.SelectedIndex;
        var next = index + offset;
        if (index < 0 || next < 0 || next >= _inputs.Count) return;
        _inputs.Move(index, next);
        InputsList.SelectedIndex = next;
    }

    private void FileUp_Click(object sender, RoutedEventArgs e) => MoveFile(-1);
    private void FileDown_Click(object sender, RoutedEventArgs e) => MoveFile(1);
    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (InputsList.SelectedItem is PdfInput input) _inputs.Remove(input);
        UpdateState();
    }

    private void MovePage(int offset)
    {
        if (_action != PdfAction.Reorder) return;
        var selected = _pageOrder.FirstOrDefault(page => _pageButtons.TryGetValue(page, out var button) && button.IsChecked == true);
        if (selected == 0) return;
        var index = _pageOrder.IndexOf(selected);
        var next = index + offset;
        if (next < 0 || next >= _pageOrder.Count) return;
        if (next >= _visiblePages)
        {
            StatusText.Text = PdfUiText.T("Carga más páginas para mover esta miniatura.", "Load more pages to move this thumbnail.");
            return;
        }
        _pageOrder.RemoveAt(index);
        _pageOrder.Insert(next, selected);
        PagesPanel.Children.Clear();
        foreach (var page in _pageOrder.Where(page => _pageButtons.ContainsKey(page))) PagesPanel.Children.Add(_pageButtons[page]);
    }

    private void PageUp_Click(object sender, RoutedEventArgs e) => MovePage(-1);
    private void PageDown_Click(object sender, RoutedEventArgs e) => MovePage(1);

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_cancellation is not null || _inputs.Count == 0) return;
        try
        {
            var input = InputsList.SelectedItem as PdfInput ?? _inputs[0];
            var pages = string.IsNullOrWhiteSpace(PagesBox.Text) || input.IsImage
                ? null : PdfPageSelection.Parse(PagesBox.Text, input.PageCount);
            IReadOnlyList<IReadOnlyList<int>>? groups = null;
            if (_action == PdfAction.SplitRanges)
                groups = RangesBox.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(part => PdfPageSelection.Parse(part, input.PageCount)).ToArray();
            if (_action == PdfAction.Reorder)
            {
                pages = _pageOrder.ToArray();
                if (pages.Count != input.PageCount) throw new ArgumentException(PdfUiText.T("Deben permanecer todas las páginas.", "All pages must remain in the reordered PDF."));
            }
            if (_action is PdfAction.Extract or PdfAction.Delete && pages is null)
                throw new ArgumentException(PdfUiText.T("Selecciona páginas.", "Select pages."));
            if (_action == PdfAction.Merge && _inputs.Count < 2)
                throw new ArgumentException(PdfUiText.T("Añade al menos dos PDF.", "Add at least two PDFs."));
            if (_inputs.Where(file => !file.IsImage).Any(file => PdfOperationService.MightContainSignatures(file.Path))
                && MessageBox.Show(this, PdfUiText.SignedWarning, PdfUiText.PdfTools, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            var multi = PdfOperationService.IsMultiOutput(_action);
            string? destination;
            if (multi)
            {
                var picker = new OpenFolderDialog { Title = PdfUiText.Destination, InitialDirectory = Path.GetDirectoryName(input.Path) };
                destination = picker.ShowDialog(this) == true ? picker.FolderName : null;
            }
            else
            {
                var name = _action == PdfAction.ImagesToPdf ? "images" : Path.GetFileNameWithoutExtension(input.Path) + "-" + _action.ToString().ToLowerInvariant();
                var picker = new SaveFileDialog { Title = PdfUiText.Destination, Filter = "PDF|*.pdf", FileName = name + ".pdf", InitialDirectory = Path.GetDirectoryName(input.Path), OverwritePrompt = false };
                destination = picker.ShowDialog(this) == true ? picker.FileName : null;
            }
            if (destination is null) return;
            if (!multi && File.Exists(destination))
            {
                MessageBox.Show(this, PdfUiText.Existing, PdfUiText.PdfTools, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var rotation = RotationBox.SelectedIndex switch { 1 => 180, 2 => 270, _ => 90 };
            if (!double.TryParse(CropBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var crop)) crop = -1;
            var selectedInputs = _action is PdfAction.Merge or PdfAction.ImagesToPdf ? _inputs.ToArray() : [input];
            var inputs = selectedInputs.Select(file => file.Path).ToArray();
            var job = new PdfJob(_action, inputs, destination, pages, groups, input.Password, NewPasswordBox.Password, rotation, crop, WatermarkBox.Text,
                selectedInputs.Select(file => file.Password).ToArray());
            _cancellation = new CancellationTokenSource();
            UpdateState();
            BusyBar.Visibility = Visibility.Visible;
            StatusText.Text = PdfUiText.T("Procesando…", "Processing…");
            var results = await PdfOperationService.ExecuteAsync(job, _cancellation.Token);
            StatusText.Text = PdfUiText.Success(results.Count) + Environment.NewLine + string.Join(Environment.NewLine, results.Take(3));
        }
        catch (OperationCanceledException) { StatusText.Text = PdfUiText.T("Cancelado.", "Cancelled."); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally
        {
            _cancellation?.Dispose();
            _cancellation = null;
            BusyBar.Visibility = Visibility.Collapsed;
            UpdateState();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cancellation?.Cancel();

    private void UpdateState()
    {
        var busy = _cancellation is not null;
        RunButton.IsEnabled = !busy && _inputs.Count > 0;
        AddButton.IsEnabled = !busy;
        RemoveButton.IsEnabled = !busy && _inputs.Count > 0;
        FileUpButton.IsEnabled = FileDownButton.IsEnabled = !busy && _inputs.Count > 1;
        PageUpButton.IsEnabled = PageDownButton.IsEnabled = !busy && _action == PdfAction.Reorder;
        CancelButton.IsEnabled = busy;
        HomeButton.IsEnabled = ConvertButton.IsEnabled = !busy;
        if (_inputs.Count == 0 && string.IsNullOrWhiteSpace(StatusText.Text)) StatusText.Text = PdfUiText.NoFiles;
    }

    private void Window_DragOver(object sender, DragEventArgs e) =>
        e.Effects = _cancellation is null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (_cancellation is null && e.Data.GetData(DataFormats.FileDrop) is string[] paths) await AddFilesAsync(paths);
    }

    private void Home_Click(object sender, RoutedEventArgs e)
    {
        var next = new HomeWindow();
        Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void Convert_Click(object sender, RoutedEventArgs e)
    {
        var next = new MainWindow();
        Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private sealed record PdfInput(string Path, int PageCount, bool IsImage, string? Password)
    {
        public string Name => System.IO.Path.GetFileName(Path) + (IsImage ? "" : $"  ·  {PageCount}");
    }
}
