using System.Windows;
using System.Windows.Controls;

namespace LocalConverter.App;

public partial class HomeWindow : Window
{
    private bool _updatingLanguage;

    public HomeWindow()
    {
        InitializeComponent();
        RefreshLocalizedText();
    }

    private void RefreshLocalizedText()
    {
        Subtitle.Text = PdfUiText.HomeSubtitle;
        ConvertTitle.Text = PdfUiText.Convert;
        ConvertDescription.Text = PdfUiText.ConvertDescription;
        PdfTitle.Text = PdfUiText.PdfTools;
        PdfDescription.Text = PdfUiText.PdfDescription;
        _updatingLanguage = true;
        try { AppLanguage.PopulateSelector(LanguageSelector); }
        finally { _updatingLanguage = false; }
    }

    private void LanguageSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingLanguage || LanguageSelector.SelectedItem is not LanguageOption option
            || option.Code == AppLanguage.CurrentCode)
            return;
        AppLanguage.SaveAndApply(option.Code);
        RefreshLocalizedText();
    }

    private void Convert_Click(object sender, RoutedEventArgs e)
    {
        var next = new MainWindow();
        AppSettings.CopyWindowBounds(this, next);
        if (Application.Current is not null) Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void Pdf_Click(object sender, RoutedEventArgs e)
    {
        var next = new PdfToolsWindow();
        AppSettings.CopyWindowBounds(this, next);
        if (Application.Current is not null) Application.Current.MainWindow = next;
        next.Show();
        Close();
    }
}
