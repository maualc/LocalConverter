using ImageMagick;

namespace LocalConverter.Core;

internal static class MagickResourceScope
{
    private static readonly object Gate = new();
    private static readonly string IdleDirectory = Path.Combine(Path.GetTempPath(), "LocalConverter", "magick");
    private static bool _limitsConfigured;

    internal static IDisposable Enter(string workspace)
    {
        Monitor.Enter(Gate);
        try
        {
            Directory.CreateDirectory(workspace);
            MagickNET.SetTempDirectory(workspace);
            if (!_limitsConfigured)
            {
                var limits = new ImageMagick.Factories.MagickFactory().ResourceLimits;
                limits.Memory = 512UL * 1024 * 1024;
                limits.Disk = 2UL * 1024 * 1024 * 1024;
                _limitsConfigured = true;
            }
            return new Scope(workspace);
        }
        catch
        {
            try { if (Directory.Exists(workspace)) Directory.Delete(workspace, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Monitor.Exit(Gate);
            throw;
        }
    }

    private sealed class Scope(string workspace) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                Directory.CreateDirectory(IdleDirectory);
                MagickNET.SetTempDirectory(IdleDirectory);
                try { Directory.Delete(workspace, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            finally { Monitor.Exit(Gate); }
        }
    }
}
