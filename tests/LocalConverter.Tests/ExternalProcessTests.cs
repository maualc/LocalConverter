using LocalConverter.Core;
using System.Diagnostics;

namespace LocalConverter.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows process test.";
    }
}

[Trait("Category", "Process")]
public sealed class ExternalProcessTests
{
    [WindowsFact]
    public async Task DrainsBothPipesWithoutDeadlockAndBoundsDiagnostics()
    {
        var result = await ExternalProcess.RunAsync("powershell.exe",
            ["-NoProfile", "-Command", "[Console]::Out.Write('a'*1000000); [Console]::Error.Write('b'*1000000)"],
            CancellationToken.None, TimeSpan.FromSeconds(30));
        Assert.Equal(0, result.ExitCode);
        Assert.True(result.StandardOutput.Length <= 65_536);
        Assert.True(result.StandardError.Length <= 65_536);
    }

    [WindowsFact]
    public async Task TimeoutStopsAnUnresponsiveEngine()
    {
        await Assert.ThrowsAsync<TimeoutException>(() => ExternalProcess.RunAsync("powershell.exe",
            ["-NoProfile", "-Command", "Start-Sleep -Seconds 30"], CancellationToken.None,
            TimeSpan.FromMilliseconds(300)));
    }

    [WindowsFact]
    public async Task TimeoutStopsChildProcesses()
    {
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
