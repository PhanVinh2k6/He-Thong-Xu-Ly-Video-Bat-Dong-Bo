using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Media.Api.Data;
using Media.Api.Models;
using Media.Api.Services;
using Media.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Media.Tests;

public sealed class ApiWorkflowTests : IClassFixture<TestApiFactory>
{
    private readonly HttpClient _client;
    private readonly TestApiFactory _factory;

    public ApiWorkflowTests(TestApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Health_ReturnsHealthy()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("healthy", json.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task UploadAndCreateJob_PersistsVideoAndPublishesMessage()
    {
        using var form = new MultipartFormDataContent();
        var payload = new ByteArrayContent([0, 1, 2, 3, 4]);
        payload.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
        form.Add(payload, "file", "demo.mp4");
        var upload = await _client.PostAsync("/videos", form);
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        using var uploadJson = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var videoId = uploadJson.RootElement.GetProperty("id").GetGuid();

        var create = await _client.PostAsJsonAsync($"/videos/{videoId}/jobs", new { taskType = "metadata" });
        Assert.Equal(HttpStatusCode.Accepted, create.StatusCode);
        using var jobJson = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var jobId = jobJson.RootElement.GetProperty("id").GetGuid();
        Assert.Equal("Queued", jobJson.RootElement.GetProperty("status").GetString());
        Assert.Contains(_factory.Publisher.Messages, message => message.JobId == jobId && message.VideoId == videoId);

        var getJob = await _client.GetAsync($"/jobs/{jobId}");
        Assert.Equal(HttpStatusCode.OK, getJob.StatusCode);
        using var result = JsonDocument.Parse(await getJob.Content.ReadAsStringAsync());
        Assert.Equal("metadata", result.RootElement.GetProperty("taskType").GetString());
        Assert.Equal("Queued", result.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task UploadRejectsUnsupportedExtension()
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([1, 2, 3]), "file", "notes.txt");
        var response = await _client.PostAsync("/videos", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateJobForMissingVideoReturnsNotFound()
    {
        var response = await _client.PostAsJsonAsync($"/videos/{Guid.NewGuid()}/jobs", new { taskType = "metadata" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateJobRejectsUnsupportedTask()
    {
        var videoId = await UploadTestVideoAsync();
        var response = await _client.PostAsJsonAsync($"/videos/{videoId}/jobs", new { taskType = "unknown-task" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task MissingJobReturnsNotFound()
    {
        var response = await _client.GetAsync($"/jobs/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CompletedOutputCanBeDownloaded()
    {
        var videoId = await UploadTestVideoAsync();
        var create = await _client.PostAsJsonAsync($"/videos/{videoId}/jobs", new { taskType = "thumbnail" });
        using var jobJson = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var jobId = jobJson.RootElement.GetProperty("id").GetGuid();
        var outputPath = Path.Combine(_factory.RootPath, "storage", "videos", "results", "test-thumbnail.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        var expected = new byte[] { 10, 20, 30, 40 };
        await File.WriteAllBytesAsync(outputPath, expected);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
            var job = await db.Jobs.SingleAsync(x => x.Id == jobId);
            job.Status = "Completed";
            job.ResultJson = JsonSerializer.Serialize(new { taskType = "thumbnail", processedAtUtc = DateTime.UtcNow, result = new { outputPath } });
            job.CompletedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        var response = await _client.GetAsync($"/jobs/{jobId}/output");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(expected, await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task OutputDownloadRejectsPathOutsideResultsDirectory()
    {
        var videoId = await UploadTestVideoAsync();
        var create = await _client.PostAsJsonAsync($"/videos/{videoId}/jobs", new { taskType = "transcode" });
        using var jobJson = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var jobId = jobJson.RootElement.GetProperty("id").GetGuid();
        var outsidePath = Path.Combine(_factory.RootPath, "secret.mp4");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
            var job = await db.Jobs.SingleAsync(x => x.Id == jobId);
            job.Status = "Completed";
            job.ResultJson = JsonSerializer.Serialize(new { taskType = "transcode", result = new { outputPath = outsidePath } });
            job.CompletedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        var response = await _client.GetAsync($"/jobs/{jobId}/output");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<Guid> UploadTestVideoAsync()
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([1, 2, 3]), "file", "sample.mkv");
        var response = await _client.PostAsync("/videos", form);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }
}

public sealed class TestApiFactory : WebApplicationFactory<Program>
{
    private readonly string _testRoot = Path.Combine(Path.GetTempPath(), "media-api-tests", Guid.NewGuid().ToString("N"));
    public string RootPath => _testRoot;
    public RecordingJobPublisher Publisher { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_testRoot);
        builder.UseContentRoot(_testRoot);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<MediaDbContext>>();
            services.AddDbContext<MediaDbContext>(options => options.UseSqlite($"Data Source={Path.Combine(_testRoot, "test.db")}"));
            services.RemoveAll<IJobPublisher>();
            services.AddSingleton<IJobPublisher>(Publisher);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_testRoot)) Directory.Delete(_testRoot, recursive: true);
    }
}

public sealed class RecordingJobPublisher : IJobPublisher
{
    private readonly List<VideoJobMessage> _messages = [];
    public IReadOnlyList<VideoJobMessage> Messages { get { lock (_messages) return _messages.ToArray(); } }
    public Task PublishAsync(VideoJobMessage message, CancellationToken cancellationToken = default)
    {
        lock (_messages) _messages.Add(message);
        return Task.CompletedTask;
    }
}
