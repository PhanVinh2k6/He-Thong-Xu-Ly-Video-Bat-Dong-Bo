using Media.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Media.Api.Data;

public sealed class MediaDbContext(DbContextOptions<MediaDbContext> options) : DbContext(options)
{
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<VideoJob> Jobs => Set<VideoJob>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Video>().HasKey(x => x.Id);
        modelBuilder.Entity<Video>().HasMany(x => x.Jobs).WithOne(x => x.Video).HasForeignKey(x => x.VideoId);
        modelBuilder.Entity<VideoJob>().HasKey(x => x.Id);
        modelBuilder.Entity<VideoJob>().HasIndex(x => x.Status);
    }
}
