using LocalConverter.Core;

namespace LocalConverter.Tests;

public sealed class MagickResourceScopeTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void ScratchDirectoryIsRemovedAfterTheJob()
    {
        var scratch = Path.Combine(Path.GetTempPath(), "LocalConverter", "magick", Guid.NewGuid().ToString("N"));

        using (MagickResourceScope.Enter(scratch))
        {
            Assert.True(Directory.Exists(scratch));
            File.WriteAllText(Path.Combine(scratch, "probe.txt"), "temporary");
        }

        Assert.False(Directory.Exists(scratch));
    }
}
