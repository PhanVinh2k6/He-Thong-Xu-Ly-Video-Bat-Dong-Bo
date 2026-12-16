using Media.Worker;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddDbContextFactory<WorkerDbContext>(options => options.UseSqlite(
    builder.Configuration.GetConnectionString("MediaDb") ?? "Data Source=media.db"));
builder.Services.AddSingleton<VideoProcessor>();
builder.Services.AddHostedService<VideoJobWorker>();
await builder.Build().RunAsync();
