using System.Globalization;
using System.Text.Json;

namespace LocalConverter.Core;

internal static class MediaConverter
{
    private static readonly HashSet<string> AudioTargets = new(StringComparer.OrdinalIgnoreCase)
        { "mp3", "wav", "flac", "m4a", "ogg" };

    private static readonly HashSet<string> VideoTargets = new(StringComparer.OrdinalIgnoreCase)
        { "mp4", "webm", "mkv", "gif" };

    // Codecs each container can carry unchanged. Copying a compatible stream is lossless and avoids re-encoding,
    // which turns e.g. MOV/MKV (H.264 + AAC) to MP4 into a remux that finishes in a fraction of a second.
    private static readonly Dictionary<string, HashSet<string>> CopyableVideo = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mp4"] = new(StringComparer.OrdinalIgnoreCase) { "h264", "hevc", "av1" },
        ["mkv"] = new(StringComparer.OrdinalIgnoreCase) { "h264", "hevc", "av1", "vp8", "vp9" },
        ["webm"] = new(StringComparer.OrdinalIgnoreCase) { "vp8", "vp9", "av1" }
    };

    private static readonly Dictionary<string, HashSet<string>> CopyableAudio = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mp4"] = new(StringComparer.OrdinalIgnoreCase) { "aac", "mp3" },
        ["mkv"] = new(StringComparer.OrdinalIgnoreCase) { "aac", "mp3", "opus", "vorbis", "flac", "ac3", "eac3" },
        ["webm"] = new(StringComparer.OrdinalIgnoreCase) { "opus", "vorbis" },
        ["mp3"] = new(StringComparer.OrdinalIgnoreCase) { "mp3" },
        ["m4a"] = new(StringComparer.OrdinalIgnoreCase) { "aac" },
        ["ogg"] = new(StringComparer.OrdinalIgnoreCase) { "opus", "vorbis" },
        ["flac"] = new(StringComparer.OrdinalIgnoreCase) { "flac" }
    };

    internal sealed record MediaProbe(bool HasAudio, bool HasVideo, string? VideoCodec, string? AudioCodec,
        int Width, int Height, double FrameRate, double Duration, int VideoIndex = -1, string? PixelFormat = null)
    {
        /// <summary>Maps the first real video track, skipping cover art that may precede it.</summary>
        internal string VideoMap => VideoIndex >= 0 ? "0:" + VideoIndex.ToString(CultureInfo.InvariantCulture) : "0:v:0";
    }

    internal static async Task<string> ConvertAsync(string source, string target, CancellationToken cancellationToken,
        IProgress<double>? progress,
        Func<string, string, string> temporarySibling,
        Func<string, string, string, string> moveToAvailableName,
        Action<string> tryDelete)
    {
        target = target.ToLowerInvariant();
        if (!AudioTargets.Contains(target) && !VideoTargets.Contains(target))
            throw new NotSupportedException(AppText.UnsupportedFormat);

        var ffmpeg = Environment.GetEnvironmentVariable("LOCALCONVERTER_FFMPEG");
        if (string.IsNullOrWhiteSpace(ffmpeg))
            ffmpeg = Path.Combine(AppContext.BaseDirectory, "engine", "ffmpeg", "bin", "ffmpeg.exe");
        var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");
        if (!File.Exists(ffmpeg)) throw new FileNotFoundException(AppText.MediaEngineMissing, ffmpeg);
        if (!File.Exists(ffprobe)) throw new FileNotFoundException(AppText.MediaEngineMissing, ffprobe);

        var probeResult = await ExternalProcess.RunAsync(ffprobe,
            ["-v", "error", "-show_entries",
                "stream=index,codec_type,codec_name,width,height,avg_frame_rate,pix_fmt:stream_disposition=attached_pic:format=duration",
                "-of", "json", source],
            cancellationToken, timeout: TimeSpan.FromSeconds(30));
        if (probeResult.ExitCode != 0) throw new InvalidOperationException(AppText.MediaFailed);
        var probe = ParseProbe(probeResult.StandardOutput);
        if (AudioTargets.Contains(target) && !probe.HasAudio)
            throw new InvalidOperationException(AppText.MediaNoAudio);
        if (VideoTargets.Contains(target) && !probe.HasVideo)
            throw new InvalidOperationException(AppText.MediaFailed);
        progress?.Report(0.05);

        var extension = "." + target;
        var temp = temporarySibling(source, extension);
        try
        {
            var attempts = BuildAttempts(source, target, probe, temp);
            ProcessResult? result = null;
            foreach (var args in attempts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                tryDelete(temp);
                result = await RunFfmpegAsync(ffmpeg, args, probe.Duration, cancellationToken, progress);
                if (result.ExitCode == 0 && File.Exists(temp) && new FileInfo(temp).Length > 0) break;
            }

            if (result is null || result.ExitCode != 0 || !File.Exists(temp) || new FileInfo(temp).Length == 0)
                throw new InvalidOperationException(AppText.MediaFailed);
            progress?.Report(0.98);
            cancellationToken.ThrowIfCancellationRequested();
            var output = moveToAvailableName(temp, source, extension);
            progress?.Report(1);
            return output;
        }
        finally { tryDelete(temp); }
    }

    internal static MediaProbe ParseProbe(string json)
    {
        using var probeJson = JsonDocument.Parse(json);
        var hasAudio = false;
        var hasVideo = false;
        var mainVideo = false;
        string? videoCodec = null, audioCodec = null, pixelFormat = null;
        int width = 0, height = 0, videoIndex = -1;
        double frameRate = 0;
        if (probeJson.RootElement.TryGetProperty("streams", out var streams))
        {
            foreach (var stream in streams.EnumerateArray())
            {
                if (!stream.TryGetProperty("codec_type", out var type)) continue;
                var kind = type.GetString();
                var codec = stream.TryGetProperty("codec_name", out var name) ? name.GetString() : null;
                if (kind == "audio")
                {
                    if (!hasAudio) audioCodec = codec;
                    hasAudio = true;
                }
                else if (kind == "video")
                {
                    // Cover art (attached pictures) is reported as a video stream but is not a playable track.
                    var isCover = stream.TryGetProperty("disposition", out var disposition)
                        && disposition.TryGetProperty("attached_pic", out var attached)
                        && attached.ValueKind == JsonValueKind.Number && attached.GetInt32() == 1;
                    if (!mainVideo && !isCover)
                    {
                        mainVideo = true;
                        videoCodec = codec;
                        pixelFormat = stream.TryGetProperty("pix_fmt", out var pix) ? pix.GetString() : null;
                        videoIndex = stream.TryGetProperty("index", out var index) && index.ValueKind == JsonValueKind.Number ? index.GetInt32() : -1;
                        width = stream.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetInt32() : 0;
                        height = stream.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetInt32() : 0;
                        frameRate = stream.TryGetProperty("avg_frame_rate", out var rate) ? ParseRate(rate.GetString()) : 0;
                    }
                    // Keep the original behaviour: any video stream (cover art included) counts as video.
                    hasVideo = true;
                }
            }
        }
        double duration = 0;
        if (probeJson.RootElement.TryGetProperty("format", out var format)
            && format.TryGetProperty("duration", out var durationText))
            double.TryParse(durationText.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration);
        return new MediaProbe(hasAudio, hasVideo, videoCodec, audioCodec, width, height, frameRate, duration, videoIndex, pixelFormat);
    }

    private static double ParseRate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return 0;
        var parts = value.Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator)
            && denominator > 0)
            return numerator / denominator;
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain) ? plain : 0;
    }

    private static Task<ProcessResult> RunFfmpegAsync(string ffmpeg, string[] args, double duration,
        CancellationToken cancellationToken, IProgress<double>? progress) =>
        ExternalProcess.RunAsync(ffmpeg, args, cancellationToken,
            inactivityTimeout: TimeSpan.FromMinutes(3),
            onOutputLine: line =>
            {
                if (duration > 0 && line.StartsWith("out_time_us=", StringComparison.Ordinal)
                    && long.TryParse(line.AsSpan("out_time_us=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds))
                    progress?.Report(Math.Clamp(0.05 + microseconds / (duration * 1_000_000) * 0.9, 0.05, 0.95));
            });

    /// <summary>
    /// Ordered ffmpeg invocations: a lossless stream copy when the source codecs fit the target container, then the
    /// regular encode (MediaFoundation H.264 for MP4/MKV), then a software H.264 encode for hosts without MF support.
    /// </summary>
    internal static List<string[]> BuildAttempts(string source, string target, MediaProbe probe, string destination)
    {
        var attempts = new List<string[]>();
        var copyVideo = probe.VideoCodec is not null && CopyableVideo.TryGetValue(target, out var videos)
            && videos.Contains(probe.VideoCodec) && IsWidelyPlayable(probe);
        var copyAudio = probe.AudioCodec is not null && CopyableAudio.TryGetValue(target, out var audios)
            && audios.Contains(probe.AudioCodec);

        if (AudioTargets.Contains(target))
        {
            if (copyAudio) attempts.Add(BuildAudioCopy(source, target, destination));
            attempts.Add(BuildArguments(source, target, probe, destination, copyAudio: false));
            return attempts;
        }

        if (copyVideo || copyAudio)
            attempts.Add(BuildArguments(source, target, probe, destination, copyVideo, copyAudio));
        attempts.Add(BuildArguments(source, target, probe, destination));
        if (target is "mp4" or "mkv")
            attempts.Add(BuildSoftwareVideoFallback(source, target, probe, destination));
        return attempts;
    }

    /// <summary>
    /// H.264 in 4:2:2/4:4:4 or 10-bit (camera and screen-capture footage) does not play in Windows' built-in decoder,
    /// so those streams are re-encoded to 8-bit 4:2:0 as before instead of being copied.
    /// </summary>
    private static bool IsWidelyPlayable(MediaProbe probe) =>
        !string.Equals(probe.VideoCodec, "h264", StringComparison.OrdinalIgnoreCase)
        || probe.PixelFormat is null or "yuv420p" or "yuvj420p";

    private static string[] BuildAudioCopy(string source, string target, string destination)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "error", "-i", source,
            "-map", "0:a:0", "-vn", "-c:a", "copy" };
        if (target == "m4a") args.AddRange(["-movflags", "+faststart"]);
        args.AddRange(["-progress", "pipe:1", "-nostats", "-y", destination]);
        return [.. args];
    }

    /// <summary>
    /// H.264 bitrate scaled to resolution and frame rate (about 0.1 bits per pixel, i.e. ~6 Mb/s for 1080p30)
    /// instead of a fixed 4 Mb/s, which starved 4K sources and wasted space on small clips.
    /// </summary>
    internal static string VideoBitrate(MediaProbe probe)
    {
        if (probe.Width <= 0 || probe.Height <= 0) return "4M";
        var fps = probe.FrameRate is > 1 and < 240 ? probe.FrameRate : 30;
        var bitsPerSecond = probe.Width * (double)probe.Height * fps * 0.1;
        var kbps = (int)Math.Clamp(bitsPerSecond / 1000, 1000, 20000);
        return kbps.ToString(CultureInfo.InvariantCulture) + "k";
    }

    private static string[] BuildArguments(string source, string target, MediaProbe probe, string destination,
        bool copyVideo = false, bool copyAudio = false)
    {
        var hasAudio = probe.HasAudio;
        var args = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "error", "-i", source };
        switch (target)
        {
            case "mp3":
                args.AddRange(["-map", "0:a:0", "-vn", "-c:a", "libmp3lame", "-q:a", "2"]);
                break;
            case "wav":
                args.AddRange(["-map", "0:a:0", "-vn", "-c:a", "pcm_s16le"]);
                break;
            case "flac":
                args.AddRange(["-map", "0:a:0", "-vn", "-c:a", "flac", "-compression_level", "5"]);
                break;
            case "m4a":
                args.AddRange(["-map", "0:a:0", "-vn", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart"]);
                break;
            case "ogg":
                args.AddRange(["-map", "0:a:0", "-vn", "-c:a", "libopus", "-b:a", "160k"]);
                break;
            case "mp4":
            case "mkv":
                args.AddRange(["-map", probe.VideoMap]);
                if (hasAudio) args.AddRange(["-map", "0:a:0"]);
                if (copyVideo)
                {
                    args.AddRange(["-c:v", "copy"]);
                    // Tag HEVC as hvc1 so Windows and Apple players recognise the remuxed MP4.
                    if (target == "mp4" && string.Equals(probe.VideoCodec, "hevc", StringComparison.OrdinalIgnoreCase))
                        args.AddRange(["-tag:v", "hvc1"]);
                }
                else args.AddRange(["-c:v", "h264_mf", "-b:v", VideoBitrate(probe), "-pix_fmt", "yuv420p"]);
                if (hasAudio) args.AddRange(copyAudio ? ["-c:a", "copy"] : ["-c:a", "aac", "-b:a", "192k"]);
                if (target == "mp4") args.AddRange(["-movflags", "+faststart"]);
                break;
            case "webm":
                args.AddRange(["-map", probe.VideoMap]);
                if (hasAudio) args.AddRange(["-map", "0:a:0"]);
                // -row-mt lets libvpx use every core; without it VP9 encodes about 1.5x slower at the same size.
                if (copyVideo) args.AddRange(["-c:v", "copy"]);
                else args.AddRange(["-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0", "-deadline", "good", "-cpu-used", "4",
                    "-row-mt", "1"]);
                if (hasAudio) args.AddRange(copyAudio ? ["-c:a", "copy"] : ["-c:a", "libopus", "-b:a", "128k"]);
                break;
            case "gif":
                args.AddRange([
                    "-vf", "fps=12,scale=min(640\\,iw):-1:flags=lanczos,split[s0][s1];[s0]palettegen=max_colors=128[p];[s1][p]paletteuse=dither=bayer",
                    "-loop", "0"
                ]);
                break;
            default:
                throw new NotSupportedException(AppText.UnsupportedFormat);
        }
        args.AddRange(["-progress", "pipe:1", "-nostats", "-y", destination]);
        return [.. args];
    }

    private static string[] BuildSoftwareVideoFallback(string source, string target, MediaProbe probe, string destination)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "error", "-i", source, "-map", probe.VideoMap };
        if (probe.HasAudio) args.AddRange(["-map", "0:a:0"]);
        args.AddRange(["-c:v", "libopenh264", "-b:v", VideoBitrate(probe), "-pix_fmt", "yuv420p"]);
        if (probe.HasAudio) args.AddRange(["-c:a", "aac", "-b:a", "192k"]);
        if (target == "mp4") args.AddRange(["-movflags", "+faststart"]);
        args.AddRange(["-progress", "pipe:1", "-nostats", "-y", destination]);
        return [.. args];
    }
}
