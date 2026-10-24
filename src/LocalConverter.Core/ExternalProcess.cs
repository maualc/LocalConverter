using System.Diagnostics;
using System.Text;

namespace LocalConverter.Core;

internal sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

internal static class ExternalProcess
{
    private const int MaxDiagnosticCharacters = 64 * 1024;

    internal static async Task<ProcessResult> RunAsync(string executable, IEnumerable<string> arguments,
        CancellationToken cancellationToken, TimeSpan? timeout = null, TimeSpan? inactivityTimeout = null,
        Action<string>? onOutputLine = null)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(executable))!
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException("Could not start the conversion engine.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout is not null) linked.CancelAfter(timeout.Value);
        var lastActivity = Stopwatch.GetTimestamp();

        async Task<string> ReadAsync(StreamReader reader, Action<string>? onLine)
        {
            var captured = new StringBuilder();
            while (await reader.ReadLineAsync() is { } line)
            {
                Interlocked.Exchange(ref lastActivity, Stopwatch.GetTimestamp());
                onLine?.Invoke(line);
                if (captured.Length < MaxDiagnosticCharacters)
                {
                    captured.Append(line[..Math.Min(line.Length, MaxDiagnosticCharacters - captured.Length)]);
                    if (captured.Length < MaxDiagnosticCharacters) captured.AppendLine();
                }
            }
            return captured.ToString();
        }

        var stdout = ReadAsync(process.StandardOutput, onOutputLine);
        var stderr = ReadAsync(process.StandardError, null);
        try
        {
            var exit = process.WaitForExitAsync(linked.Token);
            while (!exit.IsCompleted)
            {
                var completed = await Task.WhenAny(exit,
                    Task.Delay(TimeSpan.FromSeconds(1), linked.Token));
                await completed;
                if (inactivityTimeout is not null &&
                    Stopwatch.GetElapsedTime(Interlocked.Read(ref lastActivity)) >= inactivityTimeout.Value)
                    throw new TimeoutException("The conversion engine stopped responding.");
            }
            await exit;
            return new ProcessResult(process.ExitCode, await stdout, await stderr);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await StopAsync(process, stdout, stderr);
            throw new TimeoutException("The conversion engine timed out.");
        }
        catch
        {
            await StopAsync(process, stdout, stderr);
            throw;
        }
    }

    private static async Task StopAsync(Process process, Task stdout, Task stderr)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        try { await process.WaitForExitAsync(); } catch (InvalidOperationException) { }
        try { await Task.WhenAll(stdout, stderr); } catch (IOException) { }
    }
}
