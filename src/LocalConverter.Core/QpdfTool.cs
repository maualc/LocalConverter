using System.Text;

namespace LocalConverter.Core;

internal sealed record QpdfResult(string Output, string? Warning);

internal static class QpdfTool
{
    private static readonly AsyncLocal<string?> CurrentWorkspace = new();

    internal static IDisposable UseWorkspace(string path)
    {
        var previous = CurrentWorkspace.Value;
        CurrentWorkspace.Value = path;
        return new WorkspaceScope(previous);
    }

    internal static bool IsSuccessfulExitCode(int code) => code is 0 or 3;

    internal static async Task<QpdfResult> RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var args = arguments.ToArray();
        var executable = Environment.GetEnvironmentVariable("LOCALCONVERTER_QPDF");
        if (string.IsNullOrWhiteSpace(executable))
            executable = Path.Combine(AppContext.BaseDirectory, "engine", "qpdf", "bin", "qpdf.exe");
        if (!File.Exists(executable)) throw new FileNotFoundException(
            PdfText.T("Falta el motor local de PDF. Reinstala LocalConverter.", "The local PDF engine is missing. Reinstall LocalConverter."), executable);

        var useResponseFile = args.Any(argument => argument.StartsWith("--password=", StringComparison.Ordinal)
            || argument.StartsWith("--encryption-file-password=", StringComparison.Ordinal) || argument == "--encrypt")
            || args.Sum(argument => argument.Length + 3) > 20_000;
        string? responseFile = null;
        string? ownedDirectory = null;
        try
        {
            if (useResponseFile)
            {
                if (args.Any(argument => argument.Contains('\n') || argument.Contains('\r')))
                    throw new ArgumentException(PdfText.T("Los argumentos PDF no pueden contener saltos de línea.",
                        "PDF arguments cannot contain line breaks."));
                var folder = CurrentWorkspace.Value;
                if (folder is null)
                    folder = ownedDirectory = Path.Combine(Path.GetTempPath(), "LocalConverter", "qpdf-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                responseFile = Path.Combine(folder, "qpdf-" + Guid.NewGuid().ToString("N") + ".args");
                await File.WriteAllLinesAsync(responseFile, args, new UTF8Encoding(false), cancellationToken);
            }
            var result = await ExternalProcess.RunAsync(executable,
                responseFile is null ? args : ["@" + responseFile], cancellationToken);
            if (!IsSuccessfulExitCode(result.ExitCode))
            {
                var passwordError = result.StandardError.Contains("password", StringComparison.OrdinalIgnoreCase);
                throw new InvalidDataException(passwordError
                    ? PdfText.T("La contraseña es incorrecta o falta.", "The password is missing or incorrect.")
                    : PdfText.T("No se pudo procesar el PDF. Comprueba que el archivo no esté dañado.",
                        "The PDF could not be processed. Check whether the file is damaged."));
            }
            if (result.ExitCode == 3)
                WarningScope.Add("QPDF_WARNING", PdfText.T("qpdf procesó el PDF con advertencias; revisa el resultado.",
                    "qpdf processed the PDF with warnings; review the result."));
            return new QpdfResult(result.StandardOutput,
                result.ExitCode == 3 ? "QPDF_WARNING" : null);
        }
        finally
        {
            if (responseFile is not null) { try { File.Delete(responseFile); } catch { } }
            if (ownedDirectory is not null) { try { Directory.Delete(ownedDirectory); } catch { } }
        }
    }

    private sealed class WorkspaceScope(string? previous) : IDisposable
    {
        public void Dispose() => CurrentWorkspace.Value = previous;
    }
}
