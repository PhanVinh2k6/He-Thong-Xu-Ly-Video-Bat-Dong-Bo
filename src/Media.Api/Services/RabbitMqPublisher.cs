using System.Text;
using System.Text.Json;
using Media.Contracts;
using RabbitMQ.Client;

namespace Media.Api.Services;

public interface IJobPublisher
{
    Task PublishAsync(VideoJobMessage message, CancellationToken cancellationToken = default);
}

public sealed class RabbitMqPublisher(IConfiguration configuration, ILogger<RabbitMqPublisher> logger) : IJobPublisher, IDisposable
{
    private IConnection? _connection;
    private IModel? _channel;
    private readonly object _gate = new();

    public Task PublishAsync(VideoJobMessage message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            EnsureConnected();
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
            var properties = _channel!.CreateBasicProperties();
            properties.Persistent = true;
            properties.ContentType = "application/json";
            properties.MessageId = message.JobId.ToString();
            _channel.BasicPublish(exchange: "", routingKey: "video-jobs", mandatory: true, basicProperties: properties, body: body);
            _channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
        }
        return Task.CompletedTask;
    }

    private void EnsureConnected()
    {
        if (_connection?.IsOpen == true && _channel?.IsOpen == true) return;
        _channel?.Dispose();
        _connection?.Dispose();
        var factory = new ConnectionFactory
        {
            HostName = configuration["RabbitMq:Host"] ?? "localhost",
            UserName = configuration["RabbitMq:User"] ?? "guest",
            Password = configuration["RabbitMq:Password"] ?? "guest",
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
        };
        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        var deadLetter = new Dictionary<string, object> { ["x-dead-letter-exchange"] = "", ["x-dead-letter-routing-key"] = "video-jobs-dead" };
        _channel.QueueDeclare("video-jobs-dead", durable: true, exclusive: false, autoDelete: false);
        _channel.QueueDeclare("video-jobs", durable: true, exclusive: false, autoDelete: false, arguments: deadLetter);
        _channel.ConfirmSelect();
        logger.LogInformation("Connected to RabbitMQ; durable video-jobs and dead-letter queues are ready");
    }

    public void Dispose()
    {
        _channel?.Dispose();
        _connection?.Dispose();
    }
}
