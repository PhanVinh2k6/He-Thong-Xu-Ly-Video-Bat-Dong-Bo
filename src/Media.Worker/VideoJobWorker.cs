using System.Text;
using System.Text.Json;
using Media.Contracts;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Media.Worker;

public sealed class VideoJobWorker(IConfiguration configuration, IDbContextFactory<WorkerDbContext> dbFactory, ILogger<VideoJobWorker> logger) : BackgroundService
{
    private IConnection? _connection;
    private IModel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                Connect();
                var consumer = new AsyncEventingBasicConsumer(_channel!);
                consumer.Received += async (_, ea) =>
                {
                    try
                    {
                        var message = JsonSerializer.Deserialize<VideoJobMessage>(ea.Body.ToArray())
                            ?? throw new InvalidDataException("RabbitMQ message không hợp lệ.");
                        await ProcessAsync(message, stoppingToken);
                        _channel!.BasicAck(ea.DeliveryTag, multiple: false);
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Lỗi xử lý message {Tag}", ea.DeliveryTag);
                        _channel!.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
                    }
                };
                _channel!.BasicQos(0, prefetchCount: 1, global: false);
                _channel.BasicConsume("video-jobs", autoAck: false, consumer);
                logger.LogInformation("Worker đang chờ video-jobs");
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "RabbitMQ unavailable; retry in 5 seconds");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private void Connect()
    {
        if (_connection?.IsOpen == true && _channel?.IsOpen == true) return;
        _channel?.Dispose(); _connection?.Dispose();
        var factory = new ConnectionFactory
        {
            HostName = configuration["RabbitMq:Host"] ?? "rabbitmq",
            UserName = configuration["RabbitMq:User"] ?? "guest",
            Password = configuration["RabbitMq:Password"] ?? "guest",
            DispatchConsumersAsync = true
        };
        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        _channel.QueueDeclare("video-jobs", durable: true, exclusive: false, autoDelete: false);
    }

    private async Task ProcessAsync(VideoJobMessage message, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var job = await db.Jobs.FirstOrDefaultAsync(x => x.Id == message.JobId, ct);
        if (job is null) { logger.LogWarning("Job {JobId} not found", message.JobId); return; }
        if (job.Status == "Completed") return;
        job.Status = "Processing"; job.StartedAtUtc = DateTime.UtcNow; job.Error = null;
        await db.SaveChangesAsync(ct);
        try
        {
            if (!File.Exists(message.SourcePath)) throw new FileNotFoundException("Không tìm thấy file video", message.SourcePath);
            var info = new FileInfo(message.SourcePath);
            object result = new
            {
                taskType = message.TaskType,
                fileName = info.Name,
                sizeBytes = info.Length,
                extension = info.Extension,
                processedAtUtc = DateTime.UtcNow,
                note = message.TaskType == "transcode-simulation" ? "Mô phỏng chuyển đổi; cần FFmpeg để transcode thật." : "Đã xử lý metadata."
            };
            if (message.TaskType == "thumbnail")
                result = new { taskType = message.TaskType, fileName = info.Name, sizeBytes = info.Length, extension = info.Extension, processedAtUtc = DateTime.UtcNow, note = "Tạo thumbnail thật cần FFmpeg; đây là kết quả mô phỏng." };
            job.ResultJson = JsonSerializer.Serialize(result);
            job.Status = "Completed";
            job.CompletedAtUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            job.Status = "Failed"; job.Error = ex.Message; job.CompletedAtUtc = DateTime.UtcNow;
            logger.LogError(ex, "Job {JobId} failed", message.JobId);
        }
        await db.SaveChangesAsync(ct);
    }

    public override void Dispose() { _channel?.Dispose(); _connection?.Dispose(); base.Dispose(); }
}
