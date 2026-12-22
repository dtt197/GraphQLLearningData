using System.Net;
using System.Text;
using System.Text.Json;
using GraphQL.Api.Clients;
using LearningData.Messaging;
using RabbitMQ.Client;

namespace GraphQL.Api.Services;

// Producer: giu MOT ket noi dung lau dai, tao kenh ngan han cho moi lan gui (giao trinh 6.2.6)
public sealed class RabbitMqPublisher(IConfiguration configuration, ILogger<RabbitMqPublisher> logger)
    : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public async Task PublishAsync(EnrollmentRequestMessage message, CancellationToken ct)
    {
        try
        {
            var connection = await GetConnectionAsync(ct);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
            var properties = new BasicProperties
            {
                ContentType = "application/json",
                MessageId = message.RequestId.ToString(),
                Persistent = true
            };

            // Exchange rong = default exchange: dinh tuyen thang toi hang doi co ten trung routingKey
            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: MessagingNames.EnrollmentQueue,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Khong gui duoc thong diep vao RabbitMQ");
            await ResetConnectionAsync();
            throw new ServiceException(
                "QUEUE_UNAVAILABLE",
                "Khong gui duoc yeu cau vao hang doi. Vui long thu lai sau.",
                HttpStatusCode.ServiceUnavailable,
                ex);
        }
    }

    private async Task<IConnection> GetConnectionAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            var factory = new ConnectionFactory
            {
                HostName = configuration["RabbitMq:HostName"] ?? "localhost",
                RequestedConnectionTimeout = TimeSpan.FromSeconds(3)
            };

            _connection = await factory.CreateConnectionAsync(ct);

            // Khai bao hang doi (idempotent): ben gui khong can cho worker khoi dong truoc
            await using var channel = await _connection.CreateChannelAsync(cancellationToken: ct);
            await channel.QueueDeclareAsync(
                queue: MessagingNames.EnrollmentQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: ct);

            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    // Khi loi: bo ket noi cu de lan gui sau tao ket noi moi (ket noi lai theo yeu cau)
    private async Task ResetConnectionAsync()
    {
        await _lock.WaitAsync();
        try
        {
            if (_connection is not null)
            {
                try
                {
                    await _connection.DisposeAsync();
                }
                catch
                {
                    // Ket noi da hong, khong can xu ly them
                }

                _connection = null;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await ResetConnectionAsync();
        _lock.Dispose();
    }
}