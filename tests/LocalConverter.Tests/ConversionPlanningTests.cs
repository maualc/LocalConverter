using LocalConverter.Core;

namespace LocalConverter.Tests;

/// <summary>Engine-free checks for how conversions are planned: ffmpeg attempts, bitrates, batch splits and profile reuse.</summary>
public sealed class ConversionPlanningTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LocalConverterPlanningTests", Guid.NewGuid().ToString("N"));
    public ConversionPlanningTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch { } }

    [Fact]
    public void ProbeSkipsCoverArtAndReadsTheRealVideoTrack()
    {
        const string json = """
        {
          "streams": [
            { "index": 0, "codec_type": "video", "codec_name": "mjpeg", "width": 600, "height": 600,
              "avg_frame_rate": "0/0", "disposition": { "attached_pic": 1 } },
            { "index": 1, "codec_type": "audio", "codec_name": "aac" },
            { "index": 2, "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080,
              "avg_frame_rate": "30000/1001", "pix_fmt": "yuv420p", "disposition": { "attached_pic": 0 } }
          ],
          "format": { "duration": "12.5" }
        }
        """;
        var probe = MediaConverter.ParseProbe(json);
        Assert.True(probe.HasAudio);
        Assert.True(probe.HasVideo);
        Assert.Equal("h264", probe.VideoCodec);
        Assert.Equal("aac", probe.AudioCodec);
        Assert.Equal("0:2", probe.VideoMap);
        Assert.Equal(1920, probe.Width);
        Assert.Equal(29.97, probe.FrameRate, 2);
        Assert.Equal(12.5, probe.Duration, 3);
        Assert.Equal("yuv420p", probe.PixelFormat);
    }

    [Fact]
    public void CompatibleStreamsAreRemuxedBeforeReencoding()
    {
        var probe = new MediaConverter.MediaProbe(true, true, "h264", "aac", 1920, 1080, 30, 10, 0, "yuv420p");
        var attempts = MediaConverter.BuildAttempts("in.mov", "mp4", probe, "out.mp4");
        Assert.Equal(3, attempts.Count);
        Assert.Contains("copy", Pair(attempts[0], "-c:v"));
        Assert.Contains("copy", Pair(attempts[0], "-c:a"));
        Assert.Equal(["h264_mf"], Pair(attempts[1], "-c:v"));
        Assert.Equal(["libopenh264"], Pair(attempts[2], "-c:v"));
    }

    [Fact]
    public void HevcRemuxIsTaggedForWindowsPlayers()
    {
        var probe = new MediaConverter.MediaProbe(false, true, "hevc", null, 3840, 2160, 60, 10, 0, "yuv420p10le");
        var attempts = MediaConverter.BuildAttempts("in.mkv", "mp4", probe, "out.mp4");
        Assert.Equal(["copy"], Pair(attempts[0], "-c:v"));
        Assert.Equal(["hvc1"], Pair(attempts[0], "-tag:v"));
    }

    [Theory]
    [InlineData("yuv422p10le")]
    [InlineData("yuv444p")]
    public void UncommonH264PixelFormatsAreReencoded(string pixelFormat)
    {
        var probe = new MediaConverter.MediaProbe(true, true, "h264", "pcm_s16le", 1920, 1080, 25, 10, 0, pixelFormat);
        var attempts = MediaConverter.BuildAttempts("in.mov", "mp4", probe, "out.mp4");
        Assert.All(attempts, args => Assert.DoesNotContain("copy", Pair(args, "-c:v")));
    }

    [Fact]
    public void AudioCopyIsTriedFirstWhenTheCodecAlreadyMatches()
    {
        var probe = new MediaConverter.MediaProbe(true, false, null, "aac", 0, 0, 0, 60);
        var attempts = MediaConverter.BuildAttempts("in.mp4", "m4a", probe, "out.m4a");
        Assert.Equal(2, attempts.Count);
        Assert.Equal(["copy"], Pair(attempts[0], "-c:a"));
        Assert.DoesNotContain("copy", Pair(attempts[1], "-c:a"));
    }

    [Theory]
    [InlineData(1920, 1080, 30, "6220k")]
    [InlineData(640, 360, 30, "1000k")]
    [InlineData(7680, 4320, 60, "20000k")]
    [InlineData(0, 0, 0, "4M")]
    public void VideoBitrateScalesWithResolution(int width, int height, double fps, string expected)
    {
        var probe = new MediaConverter.MediaProbe(false, true, "prores", null, width, height, fps, 10);
        Assert.Equal(expected, MediaConverter.VideoBitrate(probe));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(12)]
    [InlineData(80)]
    public void OfficeBatchSplitKeepsEveryFileInOrderAndShortCommandLines(int count)
    {
        var files = Enumerable.Range(0, count).Select(i => $"doc{i}.docx").ToArray();
        var chunks = ConversionService.SplitForParallelOffice(files).ToArray();
        Assert.Equal(files, chunks.SelectMany(chunk => chunk));
        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, 25));
        if (count < 6) Assert.Single(chunks);
    }

    [Fact]
    public void ProfilePoolHandsOutExclusiveSlotsAndReusesInitializedOnes()
    {
        string first;
        using (var a = LibreOfficeProfilePool.AcquireFrom(_folder))
        using (var b = LibreOfficeProfilePool.AcquireFrom(_folder))
        {
            Assert.True(a.IsPooled);
            Assert.True(b.IsPooled);
            Assert.NotEqual(a.Directory, b.Directory);
            Assert.False(a.Reused);
            first = a.Directory;
            // Simulate soffice having initialized the profile.
            Directory.CreateDirectory(Path.Combine(first, "user"));
            File.WriteAllText(Path.Combine(first, "user", "registrymodifications.xcu"), "<items/>");
        }

        using (var again = LibreOfficeProfilePool.AcquireFrom(_folder))
        {
            Assert.Equal(first, again.Directory);
            Assert.True(again.Reused);
            again.Discard();
        }
        Assert.False(Directory.Exists(first));
    }

    private static string[] Pair(string[] args, string option)
    {
        var values = new List<string>();
        for (var i = 0; i < args.Length - 1; i++)
            if (args[i] == option) values.Add(args[i + 1]);
        return [.. values];
    }
}
