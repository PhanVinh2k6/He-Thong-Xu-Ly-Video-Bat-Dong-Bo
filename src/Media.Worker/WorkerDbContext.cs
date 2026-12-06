using Microsoft.EntityFrameworkCore;

namespace Media.Worker;

public sealed class WorkerDbContext(DbContextOptions<WorkerDbContext> options) : DbContext(options)
{
    public DbSet<WorkerJob> Jobs => Set<WorkerJob>();
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<WorkerJob>().HasKey(x => x.Id);
}

public sealed class WorkerJob
{
    public Guid Id { get; set; }
    public string Status { get; set; } = "Queued";
    public string? ResultJson { get; set; }
    public string? Error { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}
