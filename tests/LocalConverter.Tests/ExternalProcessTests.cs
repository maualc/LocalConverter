using LocalConverter.Core;
using System.Diagnostics;

namespace LocalConverter.Tests;

public sealed class ExternalProcessTests
{
    [Fact]
    public async Task DrainsBothPipesWithoutDeadlockAndBoundsDiagnostics()
    {
        if (!OperatingSystem.IsWindows()) return;
        var result = await ExternalProcess.RunAsync("powershell.exe",
            ["-NoProfile", "-Command", "[Console]::Out.Write('a'*1000000); [Console]::Error.Write('b'*1000000)"],
            CancellationToken.None, TimeSpan.FromSeconds(30));
        Assert.Equal(0, result.ExitCode);
        Assert.True(result.StandardOutput.Length <= 65_536);
        Assert.True(result.StandardError.Length <= 65_536);
    }

    [Fact]
    public async Task TimeoutStopsAnUnresponsiveEngine()
    {
        if (!OperatingSystem.IsWindows()) return;
        await Assert.ThrowsAsync<TimeoutException>(() => ExternalProcess.RunAsync("powershell.exe",
            ["-NoProfile", "-Command", "Start-Sleep -Seconds 30"], CancellationToken.None,
            TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task TimeoutStopsChildProcesses()
    {
        if (!OperatingSystem.IsWindows()) throw Xunit.Sdk.SkipException.ForSkip("Windows process tree test.");
        var marker = Path.Combine(Path.GetTempPath(), "localconverter-child-" + Guid.NewGuid().ToString("N"));
        try
        {
            var command = "$child=Start-Process powershell.exe -ArgumentList '-NoProfile -Command Start-Sleep -Seconds 30' -PassThru; " +
                          "[IO.File]::WriteAllText('" + marker.Replace("'", "''") + "', $child.Id); Start-Sleep -Seconds 30";
            await Assert.ThrowsAsync<TimeoutException>(() => ExternalProcess.RunAsync("powershell.exe",
                ["-NoProfile", "-Command", command], CancellationToken.None, TimeSpan.FromSeconds(2)));
            Assert.True(File.Exists(marker));
            var id = int.Parse(File.ReadAllText(marker));
            Process? child = null;
            try { child = Process.GetProcessById(id); } catch (ArgumentException) { }
            if (child is not null)
            {
                using (child)
                {
                    for (var attempt = 0; attempt < 30 && !child.HasExited; attempt++)
                        await Task.Delay(100);
                    Assert.True(child.HasExited, "The cancelled engine left a child process running.");
                }
            }
        }
        finally { if (File.Exists(marker)) File.Delete(marker); }
    }
}
