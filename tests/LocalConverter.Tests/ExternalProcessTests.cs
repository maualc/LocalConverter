using LocalConverter.Core;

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
}
