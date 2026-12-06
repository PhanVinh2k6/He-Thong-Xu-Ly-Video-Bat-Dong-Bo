using Media.Api.Data;
using Media.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http.Features;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = 500L * 1024 * 1024);
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddDbContext<MediaDbContext>(options => options.UseSqlite(builder.Configuration.GetConnectionString("MediaDb") ?? "Data Source=media.db"));
builder.Services.AddSingleton<IJobPublisher, RabbitMqPublisher>();
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
    await db.Database.EnsureCreatedAsync();
}
app.UseSwagger();
app.UseSwaggerUI();
app.MapGet("/health", () => Results.Ok(new { status = "healthy", service = "media-api" }));
app.MapControllers();
app.Run();
