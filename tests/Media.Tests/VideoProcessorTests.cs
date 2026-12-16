using Media.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;
using System.Text.Json;

namespace Media.Tests;

public sealed class VideoProcessorTests
{
    [Fact]
    public async Task ProcessesMetadataThumbnailAndTranscodeWithFfmpeg()
    {
        var root = Path.Combine(Path.GetTempPath(), "media-worker-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var input = Path.Combine(root, "fixture.mp4");
        try
        {
            await RunFfmpegAsync([
                "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=c=blue:s=160x120:d=2",
                "-c:v", "mpeg4", "-q:v", "5", input
            ]);

            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["VideoProcessing:FfmpegPath"] = "ffmpeg",
                ["VideoProcessing:FfprobePath"] = "ffprobe",
                ["VideoProcessing:TimeoutMinutes"] = "1"
            }).Build();
            var processor = new VideoProcessor(configuration, NullLogger<VideoProcessor>.Instance);
            var metadata = await processor.ProcessAsync("metadata", input, Guid.NewGuid(), CancellationToken.None);
            Assert.True(metadata.GetProperty("streams").GetArrayLength() > 0);

            var thumbnailId = Guid.NewGuid();
            var thumbnail = await processor.ProcessAsync("thumbnail", input, thumbnailId, CancellationToken.None);
            var thumbnailPath = thumbnail.GetProperty("outputPath").GetString();
            Assert.NotNull(thumbnailPath);
            Assert.True(File.Exists(thumbnailPath));
            Assert.Equal(".jpg", Path.GetExtension(thumbnailPath));

            var transcodeId = Guid.NewGuid();
            var transcode = await processor.ProcessAsync("transcode", input, transcodeId, CancellationToken.None);
            var transcodePath = transcode.GetProperty("outputPath").GetString();
            Assert.NotNull(transcodePath);
            Assert.True(File.Exists(transcodePath));
            Assert.Equal(".mp4", Path.GetExtension(transcodePath));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task RunFfmpegAsync(IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Không khởi chạy được ffmpeg.");
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"FFmpeg fixture generation failed: {error}");
    }
}
