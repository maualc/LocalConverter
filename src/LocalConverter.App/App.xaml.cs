using System.Windows;
using LocalConverter.Core;

namespace LocalConverter.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppLanguage.ApplySaved();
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
            if (result.Failures.Count > 0 || result.Warnings.Count > 0)
            {
                var details = string.Join(Environment.NewLine,
                    result.Failures.Take(10).Select(f => $"{f.FileName}: {f.Message}"));
                if (result.Failures.Count > 10)
                    details += Environment.NewLine + string.Format(AppText.MoreErrors, result.Failures.Count - 10);
                if (result.Warnings.Count > 0)
                    details += Environment.NewLine + string.Join(Environment.NewLine,
                        result.Warnings.Take(10).Select(w => AppText.Warning + ": " + w.Message));
                MessageBox.Show((result.Failures.Count > 0 ? AppText.BatchErrors : AppText.Warning) +
                    Environment.NewLine + Environment.NewLine + details.Trim(),
                    "LocalConverter", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else if (result.Converted > 0)
            {
                var message = result.Converted == 1
                    ? PdfUiText.T($"Convertido a {target.ToUpperInvariant()}: {System.IO.Path.GetFileName(result.OutputPaths.FirstOrDefault() ?? "")}",
                        $"Converted to {target.ToUpperInvariant()}: {System.IO.Path.GetFileName(result.OutputPaths.FirstOrDefault() ?? "")}")
                    : PdfUiText.T($"Se convirtieron {result.Converted} archivos a {target.ToUpperInvariant()}.",
                        $"Converted {result.Converted} files to {target.ToUpperInvariant()}.");
                await WindowsNotifier.ShowNotificationAsync("LocalConverter", message);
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
