namespace Media.Api.Models;

public sealed class Video
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = "";
    public string StoredPath { get; set; } = "";
    public long SizeBytes { get; set; }
    public DateTime UploadedAtUtc { get; set; }
    public List<VideoJob> Jobs { get; set; } = [];
}
