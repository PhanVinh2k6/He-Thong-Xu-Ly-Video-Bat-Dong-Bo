using System.Diagnostics;
using System.Text.Json;

namespace Media.Worker;

public sealed class VideoProcessor(IConfiguration configuration, ILogger<VideoProcessor> logger)
{
    private readonly string _ffmpeg = configuration["VideoProcessing:FfmpegPath"] ?? "ffmpeg";
    private readonly string _ffprobe = configuration["VideoProcessing:FfprobePath"] ?? "ffprobe";
    private readonly TimeSpan _timeout = TimeSpan.FromMinutes(configuration.GetValue("VideoProcessing:TimeoutMinutes", 30));

    public async Task<JsonElement> ProcessAsync(string taskType, string sourcePath, Guid jobId, CancellationToken cancellationToken)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Không tìm thấy video nguồn.", sourcePath);
        var outputDirectory = Path.Combine(Path.GetDirectoryName(sourcePath)!, "results");
        Directory.CreateDirectory(outputDirectory);
        var input = Path.GetFullPath(sourcePath);

        return taskType switch
        {
            "metadata" => await ReadMetadataAsync(input, cancellationToken),
            "thumbnail" => await CreateThumbnailAsync(input, Path.Combine(outputDirectory, $"{jobId}.jpg"), cancellationToken),
            "transcode" => await TranscodeAsync(input, Path.Combine(outputDirectory, $"{jobId}.mp4"), cancellationToken),
            _ => throw new InvalidOperationException($"Loại tác vụ không được hỗ trợ: {taskType}")
        };
    }

    private async Task<JsonElement> ReadMetadataAsync(string input, CancellationToken ct)
    {
        var output = await RunAsync(_ffprobe, ["-v", "error", "-show_format", "-show_streams", "-of", "json", input], ct);
        using var document = JsonDocument.Parse(output);
        return document.RootElement.Clone();
    }

    private async Task<JsonElement> CreateThumbnailAsync(string input, string outputPath, CancellationToken ct)
    {
        await RunAsync(_ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-ss", "00:00:01", "-i", input, "-frames:v", "1", "-q:v", "2", outputPath], ct);
        if (!File.Exists(outputPath)) throw new InvalidOperationException("FFmpeg không tạo được thumbnail.");
        return JsonSerializer.SerializeToElement(new { outputPath, fileName = Path.GetFileName(outputPath), sizeBytes = new FileInfo(outputPath).Length });
    }

    private async Task<JsonElement> TranscodeAsync(string input, string outputPath, CancellationToken ct)
    {
        await RunAsync(_ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-i", input, "-c:v", "libx264", "-preset", "veryfast", "-crf", "28", "-c:a", "aac", "-movflags", "+faststart", outputPath], ct);
        if (!File.Exists(outputPath)) throw new InvalidOperationException("FFmpeg không tạo được video đầu ra.");
        return JsonSerializer.SerializeToElement(new { outputPath, fileName = Path.GetFileName(outputPath), sizeBytes = new FileInfo(outputPath).Length });
    }

    private async Task<string> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);
        var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var output = await stdout;
            var error = await stderr;
            if (process.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(executable)} thất bại ({process.ExitCode}): {error.Trim()}");
            return output;
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException($"Tác vụ video vượt quá thời gian giới hạn {_timeout}.");
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            logger.LogError(ex, "Không thể chạy công cụ video {Executable}", executable);
            throw;
        }
    }
}
