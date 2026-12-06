using Media.Worker;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddDbContextFactory<WorkerDbContext>(options => options.UseSqlite(builder.Configuration.GetConnectionString("MediaDb") ?? "Data Source=/data/media.db"));
builder.Services.AddHostedService<VideoJobWorker>();
var host = builder.Build();
await host.RunAsync();
