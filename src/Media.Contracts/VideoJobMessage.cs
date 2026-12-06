namespace Media.Contracts;

public sealed record VideoJobMessage(Guid JobId, Guid VideoId, string SourcePath, string TaskType, DateTime CreatedAtUtc);
