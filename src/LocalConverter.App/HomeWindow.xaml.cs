using System.Windows;

namespace LocalConverter.App;

public partial class HomeWindow : Window
{
    public HomeWindow()
    {
        InitializeComponent();
        Subtitle.Text = PdfUiText.HomeSubtitle;
        ConvertTitle.Text = PdfUiText.Convert;
        ConvertDescription.Text = PdfUiText.ConvertDescription;
        PdfTitle.Text = PdfUiText.PdfTools;
        PdfDescription.Text = PdfUiText.PdfDescription;
    }

    private void Convert_Click(object sender, RoutedEventArgs e)
    {
        var next = new MainWindow();
        AppSettings.CopyWindowBounds(this, next);
        Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void Pdf_Click(object sender, RoutedEventArgs e)
    {
        var next = new PdfToolsWindow();
        AppSettings.CopyWindowBounds(this, next);
        Application.Current.MainWindow = next;
        next.Show();
        Close();
    }
}
