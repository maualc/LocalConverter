using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LocalConverter.Core;
using Microsoft.Win32;

namespace LocalConverter.App;

public partial class PdfToolsWindow : Window
{
    private static readonly HashSet<string> PdfImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".avif", ".heic", ".heif", ".jxl" };

    private readonly ObservableCollection<PdfInput> _inputs = [];
    private readonly List<int> _pageOrder = [];
    private readonly HashSet<int> _selectedPages = [];
    private readonly Dictionary<int, ToggleButton> _pageButtons = [];
    private readonly List<(StackPanel Panel, TextBox First, TextBox Last)> _rangeRows = [];
    private readonly Dictionary<(string Path, long Modified, int Page, int Dpi), (byte[] Data, LinkedListNode<(string, long, int, int)> Node)> _previewCache = [];
    private readonly LinkedList<(string Path, long Modified, int Page, int Dpi)> _previewLru = [];
    private string? _lastResultPath;
    private CancellationTokenSource? _previewCancellation;
    private CancellationTokenSource? _cancellation;
    private Task? _operationTask;
    private readonly Dictionary<(string Path, long Modified), bool> _signatureCache = [];
    private bool _allowClose;
    private PdfAction _action = PdfAction.Merge;
    private bool _syncingSelection;
    private int _visiblePages;
    private int _pageGeneration;
    private int? _lastClickedPage;
    private Point _dragStart;
    private ToggleButton? _dragSource;
    private bool _renderingPages;
    private int _activeRangeRow;
    private bool _rangeAwaitingEnd;
    private bool _rangeValid = true;
    private bool _updatingLanguage;
    private string _activeCategory = "all";

    public PdfToolsWindow()
    {
        InitializeComponent();
        Closing += Window_Closing;
        Closed += (_, _) => { _cancellation?.Cancel(); _previewCancellation?.Cancel(); };
        TitleText.Text = PdfUiText.PdfTools;
        HomeButton.Content = PdfUiText.Home;
        ConvertButton.Content = PdfUiText.Convert;
        _updatingLanguage = true;
        try { AppLanguage.PopulateSelector(LanguageSelector); }
        finally { _updatingLanguage = false; }
        ChooseToolText.Text = PdfUiText.ChooseTool;
        CatalogSubtitle.Text = PdfUiText.T("Elige qué quieres hacer. Después añade tus archivos y guarda el resultado.", "Choose what to do. Then add your files and save the result.");
        BackToToolsButton.Content = PdfUiText.T("← Herramientas", "← Tools");
        InputTitle.Text = PdfUiText.InputFiles;
        PagesTitle.Text = PdfUiText.T("Vista previa", "Preview");
        AddButton.Content = PdfUiText.PickFiles;
        FileUpButton.Content = PageUpButton.Content = PdfUiText.MoveUp;
        FileDownButton.Content = PageDownButton.Content = PdfUiText.MoveDown;
        RemoveButton.Content = PdfUiText.Remove;
        MoreButton.Content = PdfUiText.T("Más páginas", "More pages");
        ForceOcrBox.Content = PdfUiText.T("Forzar reconocimiento de toda la página (conservar texto existente)",
            "Recognize the full page (keep existing text)");
        MoreButton.Visibility = Visibility.Collapsed;
        DropTitle.Text = PdfUiText.T("Arrastra aquí tus archivos", "Drop your files here");
        DropSubtitle.Text = PdfUiText.T("o pulsa «Añadir archivos»", "or choose Add files");
        SettingsTitle.Text = PdfUiText.T("Opciones", "Options");
        PagesLabel.Text = PdfUiText.T("Páginas", "Pages");
        RangesLabel.Text = PdfUiText.T("Un PDF por cada intervalo", "One PDF per range");
        RangeFromLabel.Text = PdfUiText.T("Desde", "From");
        RangeToLabel.Text = PdfUiText.T("Hasta", "To");
        RangeHelp.Text = PdfUiText.T("Escribe el inicio y el final, o pulsa dos miniaturas para definir el intervalo activo.", "Enter the first and last page, or click two thumbnails to set the active range.");
        SelectionHelp.Text = PdfUiText.T("Haz clic en las miniaturas o escribe, por ejemplo, 1,3,5-8. Mayús + clic selecciona un intervalo.", "Click thumbnails or enter, for example, 1,3,5-8. Shift-click selects a range.");
        SelectAllButton.Content = PdfUiText.T("Todas", "All");
        SelectNoneButton.Content = PdfUiText.T("Ninguna", "None");
        SelectOddButton.Content = PdfUiText.T("Impares", "Odd");
        SelectEvenButton.Content = PdfUiText.T("Pares", "Even");
        SplitModeLabel.Text = PdfUiText.T("Cómo separar", "How to split");
        SplitEveryPageRadio.Content = PdfUiText.T("Un PDF por página", "One PDF per page");
        SplitRangesRadio.Content = PdfUiText.T("Un PDF por intervalo", "One PDF per range");
        CompressLosslessRadio.Content = PdfUiText.T("Sin pérdida de calidad", "Lossless");
        CompressImagesRadio.Content = PdfUiText.T("Reducir imágenes", "Reduce images");
        ImageFormatLabel.Text = PdfUiText.T("Formato de imagen", "Image format");
        AddRangeButton.Content = PdfUiText.T("+ Añadir intervalo", "+ Add range");
        TextLabel.Text = PdfUiText.ExtraText;
        WatermarkOpacityLabel.Text = PdfUiText.T("Opacidad", "Opacity");
        WatermarkAngleLabel.Text = PdfUiText.T("Inclinación", "Angle");
        NumberFormatLabel.Text = PdfUiText.T("Formato de numeración", "Numbering format");
        OpenResultButton.Content = PdfUiText.T("Abrir resultado", "Show result");
        PasswordLabel.Text = PdfUiText.Password;
        NewPasswordLabel.Text = PdfUiText.NewPassword;
        RunButton.Content = PdfUiText.Run;
        CancelButton.Content = PdfUiText.Cancel;
        InputsList.ItemsSource = _inputs;
        RotationBox.SelectedIndex = 0;
        ImageFormatBox.SelectedIndex = 0;
        foreach (var category in new[] { "all", "organize", "edit", "optimize", "convert", "security" })
        {
            var button = new Button
            {
                Content = PdfUiText.Category(category), Tag = category,
                Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(13, 7, 13, 7),
                BorderThickness = new Thickness(1), FontWeight = FontWeights.SemiBold
            };
            button.Click += (_, _) => FilterCategory(category);
            CategoryPanel.Children.Add(button);
        }
        foreach (var action in PdfUiText.CatalogActions)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = PdfUiText.Label(action), FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = PdfUiText.Description(action), FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(84, 104, 117)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            var button = new Button
            {
                Content = content, Tag = action, Width = 215, Height = 116,
                Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(17, 14, 17, 14),
                HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top,
                BorderThickness = new Thickness(1)
            };
            button.Click += (_, _) => SelectAction((PdfAction)button.Tag);
            ToolsPanel.Children.Add(button);
        }
        FilterCategory("all");
        AddRangeRow("1", "1");
        StatusText.Text = PdfUiText.NoFiles;
        UpdateState();
    }

    private void SelectAction(PdfAction action)
    {
        _action = action;
        _selectedPages.Clear();
        _syncingSelection = true;
        foreach (var button in _pageButtons.Values) button.IsChecked = false;
        PagesBox.Text = "";
        _syncingSelection = false;
        SelectionError.Visibility = Visibility.Collapsed;
        UpdateSelectionSummary();
        CatalogHost.Visibility = Visibility.Collapsed;
        WorkspaceHost.Visibility = Visibility.Visible;
        OperationTitle.Text = PdfUiText.Label(action);
        OperationDescription.Text = PdfUiText.Description(action);
        SplitModePanel.Visibility = action == PdfAction.SplitPages ? Visibility.Visible : Visibility.Collapsed;
        CompressionModePanel.Visibility = action == PdfAction.CompressLossless ? Visibility.Visible : Visibility.Collapsed;
        ImageFormatPanel.Visibility = action == PdfAction.PdfToJpg ? Visibility.Visible : Visibility.Collapsed;
        ForceOcrBox.Visibility = action == PdfAction.Ocr ? Visibility.Visible : Visibility.Collapsed;
        UpdateOptions();
        if (action == PdfAction.ImagesToPdf && _inputs.Any(input => !input.IsImage)) _inputs.Clear();
        if (action != PdfAction.ImagesToPdf && _inputs.Any(input => input.IsImage)) _inputs.Clear();
        UpdateState();
    }

    private PdfAction ActiveAction => _action switch
    {
        PdfAction.SplitPages when SplitRangesRadio.IsChecked == true => PdfAction.SplitRanges,
        PdfAction.CompressLossless when CompressImagesRadio.IsChecked == true => PdfAction.CompressImages,
        PdfAction.PdfToJpg when ImageFormatBox.SelectedIndex == 1 => PdfAction.PdfToPng,
        _ => _action
    };

    private void UpdateOptions()
    {
        var action = ActiveAction;
        var pages = action is PdfAction.Extract or PdfAction.Delete or PdfAction.Rotate or PdfAction.Crop
            or PdfAction.Number or PdfAction.Watermark or PdfAction.PdfToJpg or PdfAction.PdfToPng;
        PagesLabel.Visibility = PagesBox.Visibility = SelectionHelp.Visibility = pages ? Visibility.Visible : Visibility.Collapsed;
        SelectionToolbar.Visibility = pages ? Visibility.Visible : Visibility.Collapsed;
        RangesHost.Visibility = action == PdfAction.SplitRanges ? Visibility.Visible : Visibility.Collapsed;
        if (action == PdfAction.SplitRanges) PreviewActiveRange();
        PagesLabel.Text = action == PdfAction.Delete ? PdfUiText.T("Páginas para eliminar", "Pages to remove")
            : action == PdfAction.Extract ? PdfUiText.T("Páginas para extraer", "Pages to extract")
            : PdfUiText.T("Páginas (vacío = todas)", "Pages (blank = all)");
        OptionsLabel.Visibility = RotationBox.Visibility = CropBox.Visibility = action is PdfAction.Rotate or PdfAction.Crop ? Visibility.Visible : Visibility.Collapsed;
        RotationBox.Visibility = action == PdfAction.Rotate ? Visibility.Visible : Visibility.Collapsed;
        CropBox.Visibility = action == PdfAction.Crop ? Visibility.Visible : Visibility.Collapsed;
        OptionsLabel.Text = action == PdfAction.Rotate ? PdfUiText.T("Giro", "Rotation") : PdfUiText.T("Margen en puntos", "Margin in points");
        TextLabel.Visibility = WatermarkBox.Visibility = WatermarkOptionsPanel.Visibility = action == PdfAction.Watermark ? Visibility.Visible : Visibility.Collapsed;
        NumberFormatPanel.Visibility = action == PdfAction.Number ? Visibility.Visible : Visibility.Collapsed;
        PasswordLabel.Visibility = PasswordBox.Visibility = action == PdfAction.Unlock ? Visibility.Visible : Visibility.Collapsed;
        NewPasswordLabel.Visibility = NewPasswordBox.Visibility = action == PdfAction.Protect ? Visibility.Visible : Visibility.Collapsed;
        HintText.Text = action == PdfAction.CompressImages ? PdfUiText.LossyWarning
            : action == PdfAction.Reorder ? PdfUiText.T("Arrastra las páginas para cambiar el orden, o usa las flechas. Se conservan todas.", "Drag pages to reorder, or use the arrows. All pages remain.")
            : action == PdfAction.Crop ? PdfUiText.T("Recorta el mismo margen de los cuatro lados sin alterar el contenido original.", "Crop the same margin on all four sides without changing the source.")
            : PdfUiText.T("El original no se modifica. Elige dónde guardar el resultado.", "The source is not changed. Choose where to save the result.");
        PagesTitle.Text = action == PdfAction.Reorder ? PdfUiText.T("Orden de páginas", "Page order")
            : action == PdfAction.ImagesToPdf ? PdfUiText.T("Vista previa de imagen", "Image preview")
            : PdfUiText.T("Vista previa", "Preview");
        RunButton.Content = PdfUiText.RunLabel(action);
        UpdateState();
    }

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) UpdateOptions();
    }

    private void FilterCategory(string category)
    {
        _activeCategory = category;
        foreach (Button button in CategoryPanel.Children)
        {
            var active = (string)button.Tag == category;
            button.Background = active ? new SolidColorBrush(Color.FromRgb(6, 125, 114)) : Brushes.White;
            button.Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(23, 43, 57));
        }
        foreach (Button button in ToolsPanel.Children)
            button.Visibility = category == "all" || PdfUiText.CategoryOf((PdfAction)button.Tag) == category ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BackToTools_Click(object sender, RoutedEventArgs e)
    {
        WorkspaceHost.Visibility = Visibility.Collapsed;
        CatalogHost.Visibility = Visibility.Visible;
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var images = _action == PdfAction.ImagesToPdf;
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = images ? "Images|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.tif;*.tiff;*.avif;*.heic;*.heif;*.jxl;*.gif" : "PDF|*.pdf"
        };
        if (dialog.ShowDialog(this) == true) await AddFilesAsync(dialog.FileNames);
    }

    private void EmptyDropZone_Click(object sender, MouseButtonEventArgs e) => Add_Click(sender, e);

    private async Task AddFilesAsync(IEnumerable<string> paths)
    {
        var expanded = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                try { expanded.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)); }
                catch { }
            }
            else expanded.Add(path);
        }
        var previousCount = _inputs.Count;
        foreach (var path in expanded)
        {
            if (!File.Exists(path) || _inputs.Any(input => input.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
            var image = _action == PdfAction.ImagesToPdf;
            if (image && !PdfImageExtensions.Contains(Path.GetExtension(path))) continue;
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
        if (_inputs.Count > previousCount)
            StatusText.Text = PdfUiText.T($"{_inputs.Count} archivo(s) listos.", $"{_inputs.Count} file(s) ready.");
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
            if (_rangeRows.Count == 1)
            {
                _rangeRows[0].First.Text = "1";
                _rangeRows[0].Last.Text = input.PageCount.ToString();
            }
            await ShowMorePagesAsync();
        }
        else if (InputsList.SelectedItem is PdfInput { IsImage: true } image)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(image.Path);
                bitmap.DecodePixelWidth = 320;
                bitmap.EndInit();
                bitmap.Freeze();
                PagesPanel.Children.Add(new Image { Source = bitmap, MaxWidth = 360, MaxHeight = 480, Stretch = Stretch.Uniform, Margin = new Thickness(8) });
            }
            catch (Exception ex) { StatusText.Text = ex.Message; }
        }
        UpdateState();
    }

    private void ClearPages()
    {
        _previewCancellation?.Cancel();
        _pageGeneration++;
        _pageOrder.Clear();
        _selectedPages.Clear();
        _pageButtons.Clear();
        _visiblePages = 0;
        _lastClickedPage = null;
        PagesPanel.Children.Clear();
        PagesBox.Text = "";
        MoreButton.IsEnabled = false;
        MoreButton.Visibility = Visibility.Collapsed;
        SelectionError.Visibility = Visibility.Collapsed;
        RangeError.Visibility = Visibility.Collapsed;
        _rangeValid = true;
        UpdateSelectionSummary();
    }

    private async Task ShowMorePagesAsync()
    {
        if (InputsList.SelectedItem is not PdfInput input || input.IsImage) return;
        if (_renderingPages) return;
        _renderingPages = true;
        var generation = _pageGeneration;
        var stop = Math.Min(_pageOrder.Count, _visiblePages + 12);
        var numbers = _pageOrder.Skip(_visiblePages).Take(stop - _visiblePages).ToArray();
        var modified = File.GetLastWriteTimeUtc(input.Path).Ticks;
        using var previewCancellation = new CancellationTokenSource();
        _previewCancellation = previewCancellation;
        try
        {
        var missing = numbers.Where(number => !_previewCache.ContainsKey((input.Path, modified, number, 72))).ToArray();
        if (missing.Length > 0)
        {
            var rendered = await Task.Run(() =>
            {
                var output = new List<(int Page, byte[] Bytes)>();
                using var pages = PdfPageRenderer.Render(input.Path, missing.Select(page => page - 1), 72,
                    input.Password).GetEnumerator();
                foreach (var number in missing)
                {
                    previewCancellation.Token.ThrowIfCancellationRequested();
                    if (!pages.MoveNext()) throw new InvalidDataException("PDF preview rendering stopped early.");
                    using var renderedPage = pages.Current;
                    using var encoded = renderedPage.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 80);
                    output.Add((number, encoded.ToArray()));
                }
                return output;
            }, previewCancellation.Token);
            if (generation != _pageGeneration || !Equals(InputsList.SelectedItem, input)) return;
            foreach (var item in rendered)
            {
                var key = (input.Path, modified, item.Page, 72);
                if (_previewCache.TryGetValue(key, out var existing))
                    _previewLru.Remove(existing.Node);
                else if (_previewCache.Count >= 64 && _previewLru.Last is { } oldest)
                {
                    _previewCache.Remove(oldest.Value);
                    _previewLru.RemoveLast();
                }
                var node = _previewLru.AddFirst(key);
                _previewCache[key] = (item.Bytes, node);
            }
        }
        while (_visiblePages < stop)
        {
            var number = _pageOrder[_visiblePages];
            try
            {
                previewCancellation.Token.ThrowIfCancellationRequested();
                if (generation != _pageGeneration || !Equals(InputsList.SelectedItem, input)) return;
                var cacheKey = (input.Path, modified, number, 72);
                var entry = _previewCache[cacheKey];
                _previewLru.Remove(entry.Node);
                _previewLru.AddFirst(entry.Node);
                var bitmap = new BitmapImage();
                using var previewStream = new MemoryStream(entry.Data);
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = previewStream;
                bitmap.DecodePixelWidth = 126;
                bitmap.EndInit();
                bitmap.Freeze();
                var content = new StackPanel();
                content.Children.Add(new Image { Source = bitmap, Width = 126, Height = 155, Stretch = Stretch.Uniform });
                content.Children.Add(new TextBlock { Text = PdfUiText.T($"Página {number}", $"Page {number}"), HorizontalAlignment = HorizontalAlignment.Center, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
                var button = new ToggleButton { Content = content, Tag = number, IsChecked = _selectedPages.Contains(number), Width = 158, Height = 205, Margin = new Thickness(0, 0, 10, 10), Style = (Style)FindResource("PageTileStyle"), AllowDrop = true };
                button.Checked += PageToggled;
                button.Unchecked += PageToggled;
                button.PreviewMouseLeftButtonDown += Page_PreviewMouseLeftButtonDown;
                button.MouseMove += Page_MouseMove;
                button.Drop += Page_Drop;
                _pageButtons[number] = button;
                PagesPanel.Children.Add(button);
                _visiblePages++;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
                break;
            }
        }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally
        {
            if (ReferenceEquals(_previewCancellation, previewCancellation)) _previewCancellation = null;
            _renderingPages = false;
            MoreButton.IsEnabled = _visiblePages < _pageOrder.Count;
            MoreButton.Visibility = MoreButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (IsLoaded && generation != _pageGeneration && InputsList.SelectedItem is PdfInput { IsImage: false })
                _ = ShowMorePagesAsync();
        }
    }

    private void PageToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingSelection) return;
        var button = (ToggleButton)sender;
        var number = (int)button.Tag;
        if (ActiveAction == PdfAction.SplitRanges)
        {
            PickRangeBoundary(number);
            return;
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && _lastClickedPage is int anchor)
        {
            for (var page = Math.Min(anchor, number); page <= Math.Max(anchor, number); page++) _selectedPages.Add(page);
        }
        else if (button.IsChecked == true) _selectedPages.Add(number);
        else _selectedPages.Remove(number);
        _lastClickedPage = number;
        SyncPageSelection();
    }

    private void SyncPageSelection()
    {
        _syncingSelection = true;
        foreach (var (number, button) in _pageButtons) button.IsChecked = _selectedPages.Contains(number);
        PagesBox.Text = PdfPageSelection.Format(_selectedPages);
        _syncingSelection = false;
        SelectionError.Visibility = Visibility.Collapsed;
        UpdateSelectionSummary();
        UpdateState();
    }

    private void UpdateSelectionSummary()
    {
        var total = (InputsList.SelectedItem as PdfInput)?.PageCount ?? 0;
        SelectionSummary.Text = PdfUiText.T($"{_selectedPages.Count} de {total} seleccionadas", $"{_selectedPages.Count} of {total} selected");
    }

    private void SelectPages(Func<int, bool> predicate)
    {
        if (InputsList.SelectedItem is not PdfInput input || input.IsImage) return;
        _selectedPages.Clear();
        foreach (var page in Enumerable.Range(1, input.PageCount).Where(predicate)) _selectedPages.Add(page);
        SyncPageSelection();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => SelectPages(_ => true);
    private void SelectNone_Click(object sender, RoutedEventArgs e) => SelectPages(_ => false);
    private void SelectOdd_Click(object sender, RoutedEventArgs e) => SelectPages(page => page % 2 == 1);
    private void SelectEven_Click(object sender, RoutedEventArgs e) => SelectPages(page => page % 2 == 0);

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
            SelectionError.Visibility = Visibility.Collapsed;
            UpdateSelectionSummary();
        }
        catch (ArgumentException ex)
        {
            _syncingSelection = false;
            SelectionError.Text = ex.Message;
            SelectionError.Visibility = Visibility.Visible;
        }
        UpdateState();
    }

    private async void More_Click(object sender, RoutedEventArgs e) => await ShowMorePagesAsync();

    private void Page_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragSource = (ToggleButton)sender;
        _dragStart = e.GetPosition(this);
    }

    private void Page_MouseMove(object sender, MouseEventArgs e)
    {
        if (ActiveAction != PdfAction.Reorder || _dragSource != sender || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(this);
        if (Math.Abs(point.X - _dragStart.X) + Math.Abs(point.Y - _dragStart.Y) < 10) return;
        DragDrop.DoDragDrop(_dragSource!, new DataObject("LocalConverterPdfPage", _dragSource.Tag), DragDropEffects.Move);
        _dragSource = null;
    }

    private void Page_Drop(object sender, DragEventArgs e)
    {
        if (ActiveAction != PdfAction.Reorder || !e.Data.GetDataPresent("LocalConverterPdfPage")) return;
        var source = (int)e.Data.GetData("LocalConverterPdfPage")!;
        var target = (int)((ToggleButton)sender).Tag;
        var from = _pageOrder.IndexOf(source);
        var to = _pageOrder.IndexOf(target);
        if (from < 0 || to < 0 || from == to) return;
        _pageOrder.RemoveAt(from);
        _pageOrder.Insert(to, source);
        RebuildPagePanel();
        e.Handled = true;
    }

    private void RebuildPagePanel()
    {
        PagesPanel.Children.Clear();
        foreach (var page in _pageOrder.Where(_pageButtons.ContainsKey)) PagesPanel.Children.Add(_pageButtons[page]);
    }

    private void AddRangeRow(string first, string last)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        var from = new TextBox { Text = first, Width = 69, ToolTip = PdfUiText.T("Primera página", "First page") };
        var to = new TextBox { Text = last, Width = 69, ToolTip = PdfUiText.T("Última página", "Last page") };
        row.Children.Add(from);
        row.Children.Add(new TextBlock { Text = "–", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 9, 0) });
        row.Children.Add(to);
        var remove = new Button { Content = "×", Width = 32, Margin = new Thickness(10, 0, 0, 0), ToolTip = PdfUiText.T("Quitar intervalo", "Remove range") };
        remove.Click += (_, _) =>
        {
            if (_rangeRows.Count == 1) return;
            var index = _rangeRows.FindIndex(item => item.Panel == row);
            _rangeRows.RemoveAt(index);
            RangesPanel.Children.Remove(row);
            _activeRangeRow = Math.Clamp(_activeRangeRow, 0, _rangeRows.Count - 1);
            PreviewActiveRange();
        };
        row.Children.Add(remove);
        from.GotFocus += (_, _) => ActivateRange(row);
        to.GotFocus += (_, _) => ActivateRange(row);
        from.TextChanged += (_, _) => { PreviewActiveRange(); ValidateRanges(); };
        to.TextChanged += (_, _) => { PreviewActiveRange(); ValidateRanges(); };
        _rangeRows.Add((row, from, to));
        RangesPanel.Children.Add(row);
        ValidateRanges();
    }

    private void ActivateRange(StackPanel panel)
    {
        _activeRangeRow = _rangeRows.FindIndex(row => row.Panel == panel);
        _rangeAwaitingEnd = false;
        PreviewActiveRange();
    }

    private void AddRange_Click(object sender, RoutedEventArgs e)
    {
        var last = _rangeRows.LastOrDefault().Last;
        var start = int.TryParse(last?.Text, out var number) ? number + 1 : 1;
        if (InputsList.SelectedItem is PdfInput input && start > input.PageCount) start = 1;
        AddRangeRow(start.ToString(), start.ToString());
        _activeRangeRow = _rangeRows.Count - 1;
        _rangeAwaitingEnd = false;
        _rangeRows[^1].First.Focus();
        ValidateRanges();
    }

    private void ValidateRanges()
    {
        if (InputsList is null || InputsList.SelectedItem is not PdfInput input || input.IsImage)
        {
            _rangeValid = true;
            RangeError.Visibility = Visibility.Collapsed;
            return;
        }
        try
        {
            ReadRanges(input.PageCount);
            _rangeValid = true;
            RangeError.Visibility = Visibility.Collapsed;
        }
        catch (ArgumentException ex)
        {
            _rangeValid = false;
            RangeError.Text = ex.Message;
            RangeError.Visibility = Visibility.Visible;
        }
        UpdateState();
    }

    private IReadOnlyList<IReadOnlyList<int>> ReadRanges(int pageCount)
    {
        var groups = new List<IReadOnlyList<int>>();
        foreach (var row in _rangeRows)
            groups.Add(PdfPageSelection.Parse($"{row.First.Text}-{row.Last.Text}", pageCount));
        return groups;
    }

    private void PickRangeBoundary(int number)
    {
        if (_rangeRows.Count == 0) return;
        var row = _rangeRows[_activeRangeRow];
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && _lastClickedPage is int anchor)
        {
            row.First.Text = Math.Min(anchor, number).ToString();
            row.Last.Text = Math.Max(anchor, number).ToString();
            _rangeAwaitingEnd = false;
        }
        else if (_rangeAwaitingEnd && int.TryParse(row.First.Text, out var first))
        {
            row.First.Text = Math.Min(first, number).ToString();
            row.Last.Text = Math.Max(first, number).ToString();
            _rangeAwaitingEnd = false;
        }
        else
        {
            row.First.Text = row.Last.Text = number.ToString();
            _rangeAwaitingEnd = true;
        }
        _lastClickedPage = number;
        PreviewActiveRange();
    }

    private void PreviewActiveRange()
    {
        if (_rangeRows.Count == 0 || _activeRangeRow < 0 || _activeRangeRow >= _rangeRows.Count) return;
        var row = _rangeRows[_activeRangeRow];
        _selectedPages.Clear();
        if (int.TryParse(row.First.Text, out var first) && int.TryParse(row.Last.Text, out var last))
            for (var page = Math.Max(1, first); page <= Math.Min(_pageOrder.Count, last); page++) _selectedPages.Add(page);
        _syncingSelection = true;
        foreach (var (number, button) in _pageButtons) button.IsChecked = _selectedPages.Contains(number);
        _syncingSelection = false;
        UpdateSelectionSummary();
        ValidateRanges();
    }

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
        if (_inputs.Count == 0) StatusText.Text = PdfUiText.NoFiles;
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
        RebuildPagePanel();
    }

    private void PageUp_Click(object sender, RoutedEventArgs e) => MovePage(-1);
    private void PageDown_Click(object sender, RoutedEventArgs e) => MovePage(1);

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_cancellation is not null || _inputs.Count == 0) return;
        try
        {
            var action = ActiveAction;
            var input = InputsList.SelectedItem as PdfInput ?? _inputs[0];
            var pages = PagesBox.Visibility != Visibility.Visible || string.IsNullOrWhiteSpace(PagesBox.Text) || input.IsImage
                ? null : PdfPageSelection.Parse(PagesBox.Text, input.PageCount);
            IReadOnlyList<IReadOnlyList<int>>? groups = null;
            if (action == PdfAction.SplitRanges) groups = ReadRanges(input.PageCount);
            if (action == PdfAction.Reorder)
            {
                pages = _pageOrder.ToArray();
                if (pages.Count != input.PageCount) throw new ArgumentException(PdfUiText.T("Deben permanecer todas las páginas.", "All pages must remain in the reordered PDF."));
            }
            if (action is PdfAction.Extract or PdfAction.Delete && pages is null)
                throw new ArgumentException(PdfUiText.T("Selecciona páginas.", "Select pages."));
            if (action == PdfAction.Merge && _inputs.Count < 2)
                throw new ArgumentException(PdfUiText.T("Añade al menos dos PDF.", "Add at least two PDFs."));
            var selectedInputs = action is PdfAction.Merge or PdfAction.ImagesToPdf ? _inputs.ToArray() : [input];
            var inputPasswords = selectedInputs.Select(file => file.Password).ToArray();
            var rotation = RotationBox.SelectedIndex switch { 1 => 180, 2 => 270, _ => 90 };
            if (!double.TryParse(CropBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var crop)) crop = -1;
            var password = action == PdfAction.Unlock && !string.IsNullOrEmpty(PasswordBox.Password) ? PasswordBox.Password : input.Password;
            var newPassword = NewPasswordBox.Password;
            var watermark = WatermarkBox.Text;
            var ocrOptions = action == PdfAction.Ocr
                ? new OcrOptions(ForceOcrBox.IsChecked == true ? OcrMode.Force : OcrMode.Automatic) : null;
            _cancellation = new CancellationTokenSource();
            UpdateState();
            StatusText.Text = PdfUiText.T("Analizando PDF…", "Analyzing PDF…");
            var signatureInputs = selectedInputs.Where(file => !file.IsImage)
                .Select(file => (file.Path, Modified: File.GetLastWriteTimeUtc(file.Path).Ticks)).ToArray();
            var unknown = signatureInputs.Where(item => !_signatureCache.ContainsKey(item)).ToArray();
            var scan = Task.Run(() => unknown.Select(item =>
            {
                _cancellation.Token.ThrowIfCancellationRequested();
                return (item, Signed: PdfOperationService.MightContainSignatures(item.Path));
            }).ToArray(), _cancellation.Token);
            _operationTask = scan;
            foreach (var result in await scan) _signatureCache[result.item] = result.Signed;
            _cancellation.Token.ThrowIfCancellationRequested();
            if (_allowClose) return;
            if (signatureInputs.Any(item => _signatureCache[item])
                && MessageBox.Show(this, PdfUiText.SignedWarning, PdfUiText.PdfTools, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            var multi = PdfOperationService.IsMultiOutput(action);
            string? destination;
            if (multi)
            {
                var picker = new OpenFolderDialog { Title = PdfUiText.Destination, InitialDirectory = Path.GetDirectoryName(input.Path) };
                destination = picker.ShowDialog(this) == true ? picker.FolderName : null;
            }
            else
            {
                var name = action == PdfAction.ImagesToPdf ? "images" : Path.GetFileNameWithoutExtension(input.Path) + "-" + action.ToString().ToLowerInvariant();
                var picker = new SaveFileDialog { Title = PdfUiText.Destination, Filter = "PDF|*.pdf", FileName = name + ".pdf", InitialDirectory = Path.GetDirectoryName(input.Path), OverwritePrompt = false };
                destination = picker.ShowDialog(this) == true ? picker.FileName : null;
            }
            if (destination is null) return;
            _cancellation.Token.ThrowIfCancellationRequested();
            if (!multi && File.Exists(destination))
            {
                MessageBox.Show(this, PdfUiText.Existing, PdfUiText.PdfTools, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var inputs = selectedInputs.Select(file => file.Path).ToArray();
            var watermarkOpacity = WatermarkOpacitySlider.Value / 100.0;
            var watermarkAngle = WatermarkAngleBox.SelectedItem is ComboBoxItem angleItem &&
                double.TryParse(angleItem.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedAngle)
                ? parsedAngle : -35;
            var numberFormat = (NumberFormatBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "{0}";
            var job = new PdfJob(action, inputs, destination, pages, groups, password, newPassword, rotation, crop, watermark,
                inputPasswords, ocrOptions, WatermarkOpacity: watermarkOpacity, WatermarkAngle: watermarkAngle, NumberFormat: numberFormat);
            _lastResultPath = null;
            OpenResultButton.Visibility = Visibility.Collapsed;
            BusyBar.Value = 0;
            BusyBar.Visibility = Visibility.Visible;
            StatusText.Text = PdfUiText.T("Procesando…", "Processing…");
            var progress = new Progress<double>(fraction =>
            {
                var pct = Math.Clamp(fraction * 100, 0, 100);
                BusyBar.Value = pct;
                StatusText.Text = PdfUiText.T($"Procesando… {Math.Floor(pct)}%", $"Processing… {Math.Floor(pct)}%");
            });
            var operation = PdfOperationService.ExecuteDetailedAsync(job, _cancellation.Token, progress);
            _operationTask = operation;
            var results = await operation;
            _lastResultPath = results.Paths.FirstOrDefault();
            OpenResultButton.Visibility = !string.IsNullOrEmpty(_lastResultPath) ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = PdfUiText.Success(results.Paths.Count) + Environment.NewLine +
                string.Join(Environment.NewLine, results.Paths.Take(3));
            if (results.Warnings.Count > 0)
                StatusText.Text += Environment.NewLine + AppText.Warning + ": " +
                    string.Join("; ", results.Warnings.Select(w => w.Message));
        }
        catch (OperationCanceledException) { StatusText.Text = PdfUiText.T("Cancelado.", "Cancelled."); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally
        {
            _operationTask = null;
            _cancellation?.Dispose();
            _cancellation = null;
            BusyBar.Visibility = Visibility.Collapsed;
            UpdateState();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cancellation?.Cancel();

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_cancellation is null || _allowClose) return;
        e.Cancel = true;
        _cancellation.Cancel();
        if (_operationTask is not null)
            try { await _operationTask; } catch (Exception) { }
        _allowClose = true;
        Close();
    }

    private void UpdateState()
    {
        var busy = _cancellation is not null;
        var action = ActiveAction;
        var needsSelection = action is PdfAction.Extract or PdfAction.Delete;
        RunButton.IsEnabled = !busy && _inputs.Count > 0 && !SelectionError.IsVisible
            && (!needsSelection || !string.IsNullOrWhiteSpace(PagesBox.Text))
            && (action != PdfAction.SplitRanges || _rangeValid)
            && (action != PdfAction.Merge || _inputs.Count > 1);
        RunButton.Background = RunButton.IsEnabled ? new SolidColorBrush(Color.FromRgb(6, 125, 114)) : new SolidColorBrush(Color.FromRgb(225, 232, 234));
        RunButton.Foreground = RunButton.IsEnabled ? Brushes.White : new SolidColorBrush(Color.FromRgb(84, 104, 117));
        AddButton.IsEnabled = !busy;
        RemoveButton.IsEnabled = !busy && _inputs.Count > 0;
        FileUpButton.IsEnabled = FileDownButton.IsEnabled = !busy && _inputs.Count > 1;
        FileUpButton.Visibility = FileDownButton.Visibility = _inputs.Count > 1 && (action is PdfAction.Merge or PdfAction.ImagesToPdf)
            ? Visibility.Visible : Visibility.Collapsed;
        PageUpButton.IsEnabled = PageDownButton.IsEnabled = !busy && _action == PdfAction.Reorder;
        PageUpButton.Visibility = PageDownButton.Visibility = _action == PdfAction.Reorder ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = busy;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        HomeButton.IsEnabled = ConvertButton.IsEnabled = LanguageSelector.IsEnabled = !busy;
        BackToToolsButton.IsEnabled = !busy;
        EmptyDropZone.Visibility = _inputs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        InputListHost.Visibility = _inputs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PageAreaHost.Visibility = _inputs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        InputsList.Height = Math.Min(3, _inputs.Count) * 32 + 4;
        if (_inputs.Count == 0 && string.IsNullOrWhiteSpace(StatusText.Text)) StatusText.Text = PdfUiText.NoFiles;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = _cancellation is not null ? DragDropEffects.None
            : ActiveAction == PdfAction.Reorder && e.Data.GetDataPresent("LocalConverterPdfPage") ? DragDropEffects.Move
            : e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (_cancellation is null && e.Data.GetData(DataFormats.FileDrop) is string[] paths) await AddFilesAsync(paths);
    }

    private void OpenResult_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastResultPath))
            WindowsNotifier.RevealInExplorer(_lastResultPath);
    }

    private void LanguageSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingLanguage || _cancellation is not null
            || LanguageSelector.SelectedItem is not LanguageOption option
            || option.Code == AppLanguage.CurrentCode)
            return;
        AppLanguage.SaveAndApply(option.Code);
        var inWorkspace = WorkspaceHost.Visibility == Visibility.Visible;
        var action = _action;
        var category = _activeCategory;
        var paths = _inputs.Select(i => i.Path).ToArray();
        var next = new PdfToolsWindow();
        AppSettings.CopyWindowBounds(this, next);
        if (inWorkspace)
        {
            next.SelectAction(action);
            if (paths.Length > 0) _ = next.AddFilesAsync(paths);
        }
        else
        {
            next.FilterCategory(category);
        }
        if (Application.Current is not null) Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void Home_Click(object sender, RoutedEventArgs e)
    {
        var next = new HomeWindow();
        AppSettings.CopyWindowBounds(this, next);
        if (Application.Current is not null) Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void Convert_Click(object sender, RoutedEventArgs e)
    {
        var next = new MainWindow();
        AppSettings.CopyWindowBounds(this, next);
        if (Application.Current is not null) Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private sealed record PdfInput(string Path, int PageCount, bool IsImage, string? Password)
    {
        public string Name => System.IO.Path.GetFileName(Path) + (IsImage ? "" : $"  ·  {PageCount}");
    }
}
