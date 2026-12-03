using System.Security.Cryptography;
using System.Text;

namespace LocalConverter.Core;

/// <summary>
/// Reuses initialized LibreOffice user profiles between conversions. Creating a fresh profile costs
/// roughly 1.5 s per soffice start, so each slot keeps its profile on disk and is guarded by an
/// exclusive lock file that also works across processes (the app and the Explorer command).
/// </summary>
internal static class LibreOfficeProfilePool
{
    private const int MaxSlots = 8;
    private static int _staleCleanupDone;

    internal static ProfileLease Acquire(string sofficeExecutable)
    {
        var root = PoolRoot(sofficeExecutable);
        if (root is null) return ProfileLease.Temporary();
        CleanupStaleVersions(root);
        return AcquireFrom(root);
    }

    /// <summary>Leases the first free slot under <paramref name="root"/>, or a throwaway profile when all are busy.</summary>
    internal static ProfileLease AcquireFrom(string root)
    {
        for (var slot = 0; slot < MaxSlots; slot++)
        {
            var lease = TryAcquireSlot(root, slot);
            if (lease is not null) return lease;
        }
        return ProfileLease.Temporary();
    }

    private static ProfileLease? TryAcquireSlot(string root, int slot)
    {
        try
        {
            Directory.CreateDirectory(root);
            var lockPath = Path.Combine(root, $"slot-{slot}.lock");
            var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                1, FileOptions.DeleteOnClose);
            var profile = Path.Combine(root, $"slot-{slot}");
            var reused = File.Exists(Path.Combine(profile, "user", "registrymodifications.xcu"));
            if (!reused)
            {
                // A partially created profile (e.g. a killed first start) is discarded before use.
                TryDeleteDirectory(profile);
            }
            Directory.CreateDirectory(profile);
            return new ProfileLease(profile, stream, reused);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static string? PoolRoot(string sofficeExecutable)
    {
        var configured = Environment.GetEnvironmentVariable("LOCALCONVERTER_PROFILE_POOL");
        if (string.Equals(configured, "off", StringComparison.OrdinalIgnoreCase)) return null;
        var baseFolder = !string.IsNullOrWhiteSpace(configured)
            ? configured
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseFolder)) return null;
        // Key the pool by engine location and build so an upgraded LibreOffice never reuses an old profile.
        string version;
        try
        {
            var full = Path.GetFullPath(sofficeExecutable);
            var stamp = File.GetLastWriteTimeUtc(full).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToLowerInvariant() + "|" + stamp)))[..16];
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(baseFolder, "LocalConverter", "libreoffice-profiles", version)
            : Path.Combine(baseFolder, version);
    }

    private static void CleanupStaleVersions(string root)
    {
        if (Interlocked.Exchange(ref _staleCleanupDone, 1) != 0) return;
        try
        {
            var parent = Path.GetDirectoryName(root);
            if (parent is null || !Directory.Exists(parent)) return;
            foreach (var folder in Directory.EnumerateDirectories(parent))
            {
                if (string.Equals(folder, root, StringComparison.OrdinalIgnoreCase)) continue;
                // Only folders created by this pool (hex version names) are removed; locked slots stay.
                if (Path.GetFileName(folder).Length != 16) continue;
                TryDeleteDirectory(folder);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal sealed class ProfileLease : IDisposable
    {
        private readonly FileStream? _lock;
        private readonly bool _temporary;
        private bool _discard;

        internal ProfileLease(string directory, FileStream? lockStream, bool reused, bool temporary = false)
        {
            Directory = directory;
            _lock = lockStream;
            Reused = reused;
            _temporary = temporary;
        }

        internal static ProfileLease Temporary()
        {
            var directory = Path.Combine(Path.GetTempPath(), "LocalConverter", "profile-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            return new ProfileLease(directory, null, reused: false, temporary: true);
        }

        /// <summary>Profile folder passed to soffice through -env:UserInstallation.</summary>
        internal string Directory { get; }

        /// <summary>True when the profile was already initialized by an earlier conversion.</summary>
        internal bool Reused { get; }

        internal bool IsPooled => !_temporary;

        /// <summary>Deletes the profile on release, e.g. after a crash or timeout that may have corrupted it.</summary>
        internal void Discard() => _discard = true;

        public void Dispose()
        {
            if (_temporary || _discard) TryDeleteDirectory(Directory);
            _lock?.Dispose();
        }
    }
}
