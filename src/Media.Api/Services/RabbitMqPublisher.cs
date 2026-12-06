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
            _channel.BasicPublish(exchange: "", routingKey: "video-jobs", basicProperties: properties, body: body);
        }
        return Task.CompletedTask;
    }

    private void EnsureConnected()
    {
        if (_connection?.IsOpen == true && _channel?.IsOpen == true) return;
        _channel?.Dispose(); _connection?.Dispose();
        var factory = new ConnectionFactory
        {
            HostName = configuration["RabbitMq:Host"] ?? "localhost",
            UserName = configuration["RabbitMq:User"] ?? "guest",
            Password = configuration["RabbitMq:Password"] ?? "guest",
            DispatchConsumersAsync = true
        };
        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        _channel.QueueDeclare("video-jobs", durable: true, exclusive: false, autoDelete: false);
        logger.LogInformation("Connected to RabbitMQ and declared video-jobs queue");
    }

    public void Dispose() { _channel?.Dispose(); _connection?.Dispose(); }
}
