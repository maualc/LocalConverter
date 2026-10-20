using System.Windows;
using LocalConverter.Core;

namespace LocalConverter.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 4 && e.Args[0] == "--convert-selection-file" && e.Args[2] == "--target")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = ConvertFromExplorerAsync(e.Args[1], e.Args[3]);
            return;
        }

        MainWindow = e.Args.Length == 0 ? new HomeWindow() : new MainWindow();
        MainWindow.Show();
    }

    private async Task ConvertFromExplorerAsync(string selectionFile, string target)
    {
        try
        {
            var result = await ExplorerConversionService.ConvertAsync(selectionFile, target);
            if (result.Failures.Count > 0)
            {
                var details = string.Join(Environment.NewLine,
                    result.Failures.Take(10).Select(f => $"{f.FileName}: {f.Message}"));
                if (result.Failures.Count > 10)
                    details += Environment.NewLine + string.Format(AppText.MoreErrors, result.Failures.Count - 10);
                MessageBox.Show(AppText.BatchErrors + Environment.NewLine + Environment.NewLine + details,
                    "LocalConverter", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception)
        {
            MessageBox.Show(AppText.SelectionReadFailed, "LocalConverter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            try { System.IO.File.Delete(selectionFile); } catch { }
            Shutdown();
        }
    }
}
