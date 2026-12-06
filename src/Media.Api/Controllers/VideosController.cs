using System.Text.Json;
using Media.Api.Data;
using Media.Api.Models;
using Media.Api.Services;
using Media.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Media.Api.Controllers;

[ApiController]
[Route("")]
public sealed class VideosController(MediaDbContext db, IJobPublisher publisher, IWebHostEnvironment environment) : ControllerBase
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".mkv", ".webm", ".avi" };
    private const long MaxFileBytes = 500L * 1024 * 1024;

    [HttpPost("videos")]
    [RequestSizeLimit(MaxFileBytes)]
    public async Task<IActionResult> Upload([FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new { error = "Vui lòng chọn video không rỗng." });
        var extension = Path.GetExtension(Path.GetFileName(file.FileName));
        if (!AllowedExtensions.Contains(extension)) return BadRequest(new { error = "Định dạng video không được hỗ trợ." });
        if (file.Length > MaxFileBytes) return BadRequest(new { error = "Dung lượng tối đa là 500 MB." });

        var id = Guid.NewGuid();
        var folder = Path.Combine(environment.ContentRootPath, "storage", "videos");
        Directory.CreateDirectory(folder);
        var storedPath = Path.Combine(folder, $"{id}{extension.ToLowerInvariant()}");
        await using (var output = System.IO.File.Create(storedPath)) await file.CopyToAsync(output, ct);
        var video = new Video { Id = id, FileName = Path.GetFileName(file.FileName), StoredPath = storedPath, SizeBytes = file.Length, UploadedAtUtc = DateTime.UtcNow };
        db.Videos.Add(video);
        await db.SaveChangesAsync(ct);
        return Created($"/videos/{id}", new { video.Id, video.FileName, video.SizeBytes, video.UploadedAtUtc });
    }

    [HttpPost("videos/{id:guid}/jobs")]
    public async Task<IActionResult> CreateJob(Guid id, [FromBody] CreateJobRequest request, CancellationToken ct)
    {
        var video = await db.Videos.FindAsync([id], ct);
        if (video is null) return NotFound(new { error = "Không tìm thấy video." });
        var type = request.TaskType?.Trim().ToLowerInvariant();
        if (type is not ("metadata" or "thumbnail" or "transcode-simulation"))
            return BadRequest(new { error = "TaskType hợp lệ: metadata, thumbnail, transcode-simulation." });

        var job = new VideoJob { Id = Guid.NewGuid(), VideoId = id, TaskType = type, Status = "Queued", CreatedAtUtc = DateTime.UtcNow };
        db.Jobs.Add(job);
        await db.SaveChangesAsync(ct);
        try
        {
            await publisher.PublishAsync(new VideoJobMessage(job.Id, video.Id, video.StoredPath, type, job.CreatedAtUtc), ct);
        }
        catch (Exception ex)
        {
            job.Status = "Failed"; job.Error = "Không thể gửi tác vụ tới RabbitMQ: " + ex.Message;
            job.CompletedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return StatusCode(503, new { error = "Không thể đưa tác vụ vào hàng đợi.", jobId = job.Id });
        }
        return Accepted($"/jobs/{job.Id}", new { job.Id, job.VideoId, job.TaskType, job.Status, job.CreatedAtUtc });
    }

    [HttpGet("videos")]
    public async Task<IActionResult> ListVideos(CancellationToken ct)
    {
        var videos = await db.Videos.AsNoTracking().OrderByDescending(v => v.UploadedAtUtc)
            .Select(v => new { v.Id, v.FileName, v.SizeBytes, v.UploadedAtUtc, JobCount = v.Jobs.Count }).ToListAsync(ct);
        return Ok(videos);
    }

    [HttpGet("videos/{id:guid}")]
    public async Task<IActionResult> GetVideo(Guid id, CancellationToken ct)
    {
        var video = await db.Videos.AsNoTracking().Where(v => v.Id == id)
            .Select(v => new { v.Id, v.FileName, v.SizeBytes, v.UploadedAtUtc,
                Jobs = v.Jobs.OrderByDescending(j => j.CreatedAtUtc).Select(j => new { j.Id, j.TaskType, j.Status, j.CreatedAtUtc, j.CompletedAtUtc }) }).FirstOrDefaultAsync(ct);
        return video is null ? NotFound() : Ok(video);
    }

    [HttpGet("jobs/{id:guid}")]
    public async Task<IActionResult> GetJob(Guid id, CancellationToken ct)
    {
        var job = await db.Jobs.AsNoTracking().Where(j => j.Id == id)
            .Select(j => new { j.Id, j.VideoId, j.TaskType, j.Status, Result = j.ResultJson == null ? null : JsonSerializer.Deserialize<JsonElement>(j.ResultJson), j.Error, j.CreatedAtUtc, j.StartedAtUtc, j.CompletedAtUtc })
            .FirstOrDefaultAsync(ct);
        return job is null ? NotFound() : Ok(job);
    }
}

public sealed record CreateJobRequest(string? TaskType);
