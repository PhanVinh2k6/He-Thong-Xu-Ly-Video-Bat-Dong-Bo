using System.Text.Json;
using Media.Contracts;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Media.Worker;

public sealed class VideoJobWorker(
    IConfiguration configuration,
    IDbContextFactory<WorkerDbContext> dbFactory,
    VideoProcessor processor,
    ILogger<VideoJobWorker> logger) : BackgroundService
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
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        _channel?.BasicNack(ea.DeliveryTag, multiple: false, requeue: true);
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Lỗi xử lý message {Tag}; message được chuyển vào dead-letter queue", ea.DeliveryTag);
                        _channel?.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
                    }
                };
                _channel!.BasicQos(0, prefetchCount: 1, global: false);
                _channel.BasicConsume("video-jobs", autoAck: false, consumer);
                logger.LogInformation("Worker đang chờ queue video-jobs");
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "RabbitMQ không sẵn sàng; thử kết nối lại sau 5 giây");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private void Connect()
    {
        if (_connection?.IsOpen == true && _channel?.IsOpen == true) return;
        _channel?.Dispose();
        _connection?.Dispose();
        var factory = new ConnectionFactory
        {
            HostName = configuration["RabbitMq:Host"] ?? "localhost",
            UserName = configuration["RabbitMq:User"] ?? "guest",
            Password = configuration["RabbitMq:Password"] ?? "guest",
            DispatchConsumersAsync = true,
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
        };
        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        var deadLetter = new Dictionary<string, object> { ["x-dead-letter-exchange"] = "", ["x-dead-letter-routing-key"] = "video-jobs-dead" };
        _channel.QueueDeclare("video-jobs-dead", durable: true, exclusive: false, autoDelete: false);
        _channel.QueueDeclare("video-jobs", durable: true, exclusive: false, autoDelete: false, arguments: deadLetter);
    }

    private async Task ProcessAsync(VideoJobMessage message, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var job = await db.Jobs.FirstOrDefaultAsync(x => x.Id == message.JobId, ct);
        if (job is null)
        {
            logger.LogWarning("Job {JobId} không tồn tại trong database; bỏ message", message.JobId);
            return;
        }
        if (job.Status == "Completed") return;

        job.Status = "Processing";
        job.StartedAtUtc ??= DateTime.UtcNow;
        job.Error = null;
        await db.SaveChangesAsync(ct);
        try
        {
            var result = await processor.ProcessAsync(message.TaskType, message.SourcePath, message.JobId, ct);
            job.ResultJson = JsonSerializer.Serialize(new { taskType = message.TaskType, processedAtUtc = DateTime.UtcNow, result });
            job.Status = "Completed";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            job.Status = "Failed";
            job.Error = ex.Message;
            logger.LogError(ex, "Job {JobId} thất bại", message.JobId);
        }
        job.CompletedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public override void Dispose()
    {
        _channel?.Dispose();
        _connection?.Dispose();
        base.Dispose();
    }
}
