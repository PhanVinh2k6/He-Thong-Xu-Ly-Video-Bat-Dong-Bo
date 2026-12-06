namespace Media.Api.Models;

public sealed class VideoJob
{
    public Guid Id { get; set; }
    public Guid VideoId { get; set; }
    public Video? Video { get; set; }
    public string TaskType { get; set; } = "metadata";
    public string Status { get; set; } = "Queued";
    public string? ResultJson { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}
