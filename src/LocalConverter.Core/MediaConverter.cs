using System.Globalization;
using System.Text.Json;

namespace LocalConverter.Core;

internal static class MediaConverter
{
    private static readonly HashSet<string> AudioTargets = new(StringComparer.OrdinalIgnoreCase)
        { "mp3", "wav", "flac", "m4a", "ogg" };

    private static readonly HashSet<string> VideoTargets = new(StringComparer.OrdinalIgnoreCase)
        { "mp4", "webm", "mkv", "gif" };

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

        var probe = await ExternalProcess.RunAsync(ffprobe,
            ["-v", "error", "-show_entries", "stream=index,codec_type,codec_name:format=duration", "-of", "json", source],
            cancellationToken, timeout: TimeSpan.FromSeconds(30));
        if (probe.ExitCode != 0) throw new InvalidOperationException(AppText.MediaFailed);

        using var probeJson = JsonDocument.Parse(probe.StandardOutput);
        var hasAudio = false;
        var hasVideo = false;
        if (probeJson.RootElement.TryGetProperty("streams", out var streams))
        {
            foreach (var stream in streams.EnumerateArray())
            {
                if (!stream.TryGetProperty("codec_type", out var type)) continue;
                var kind = type.GetString();
                if (kind == "audio") hasAudio = true;
                else if (kind == "video") hasVideo = true;
            }
        }
        if (AudioTargets.Contains(target) && !hasAudio)
            throw new InvalidOperationException(AppText.MediaNoAudio);
        if (VideoTargets.Contains(target) && !hasVideo)
            throw new InvalidOperationException(AppText.MediaFailed);

        double duration = 0;
        if (probeJson.RootElement.TryGetProperty("format", out var format)
            && format.TryGetProperty("duration", out var durationText))
            double.TryParse(durationText.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration);
        progress?.Report(0.05);

        var extension = "." + target;
        var temp = temporarySibling(source, extension);
        try
        {
            var args = BuildArguments(source, target, hasAudio, temp);
            var result = await RunFfmpegAsync(ffmpeg, args, duration, cancellationToken, progress);

            // If hardware/MediaFoundation H.264 fails on a host without HW codec support, fall back to software mpeg4/libopenh264.
            if (result.ExitCode != 0 && target is "mp4" or "mkv")
            {
                tryDelete(temp);
                var fallbackArgs = BuildSoftwareVideoFallback(source, target, hasAudio, temp);
                result = await RunFfmpegAsync(ffmpeg, fallbackArgs, duration, cancellationToken, progress);
            }

            if (result.ExitCode != 0 || !File.Exists(temp) || new FileInfo(temp).Length == 0)
                throw new InvalidOperationException(AppText.MediaFailed);
            progress?.Report(0.98);
            cancellationToken.ThrowIfCancellationRequested();
            var output = moveToAvailableName(temp, source, extension);
            progress?.Report(1);
            return output;
        }
        finally { tryDelete(temp); }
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

    private static string[] BuildArguments(string source, string target, bool hasAudio, string destination)
    {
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
                args.AddRange(["-map", "0:v:0"]);
                if (hasAudio) args.AddRange(["-map", "0:a:0"]);
                args.AddRange(["-c:v", "h264_mf", "-b:v", "4M", "-pix_fmt", "yuv420p"]);
                if (hasAudio) args.AddRange(["-c:a", "aac", "-b:a", "192k"]);
                args.AddRange(["-movflags", "+faststart"]);
                break;
            case "mkv":
                args.AddRange(["-map", "0:v:0"]);
                if (hasAudio) args.AddRange(["-map", "0:a:0"]);
                args.AddRange(["-c:v", "h264_mf", "-b:v", "4M", "-pix_fmt", "yuv420p"]);
                if (hasAudio) args.AddRange(["-c:a", "aac", "-b:a", "192k"]);
                break;
            case "webm":
                args.AddRange(["-map", "0:v:0"]);
                if (hasAudio) args.AddRange(["-map", "0:a:0"]);
                args.AddRange(["-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0", "-deadline", "good", "-cpu-used", "4"]);
                if (hasAudio) args.AddRange(["-c:a", "libopus", "-b:a", "128k"]);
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

    private static string[] BuildSoftwareVideoFallback(string source, string target, bool hasAudio, string destination)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "error", "-i", source, "-map", "0:v:0" };
        if (hasAudio) args.AddRange(["-map", "0:a:0"]);
        args.AddRange(["-c:v", "libopenh264", "-b:v", "4M", "-pix_fmt", "yuv420p"]);
        if (hasAudio) args.AddRange(["-c:a", "aac", "-b:a", "192k"]);
        if (target == "mp4") args.AddRange(["-movflags", "+faststart"]);
        args.AddRange(["-progress", "pipe:1", "-nostats", "-y", destination]);
        return [.. args];
    }
}
