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

    // Gui CONG VIEC vao hang doi (chuong 6): viec chinh, that bai thi bao loi cho nguoi dung
    public async Task PublishAsync(EnrollmentRequestMessage message, CancellationToken ct)
    {
        try
        {
            await PublishCoreAsync(
                string.Empty, MessagingNames.EnrollmentQueue,
                message.RequestId.ToString(), nameof(EnrollmentRequestMessage), message, ct);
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

    // Phat SU KIEN len topic exchange (chuong 7): viec phu, loi chi ghi log de khong lam hong yeu cau da vao hang doi.
    // (He thong that can transactional outbox de hai viec nay nhat quan.)
    public async Task PublishRequestedEventAsync(EnrollmentRequestedEvent evt, CancellationToken ct)
    {
        try
        {
            await PublishCoreAsync(
                MessagingNames.EventsExchange, EventRoutingKeys.EnrollmentRequested,
                evt.EventId.ToString(), nameof(EnrollmentRequestedEvent), evt, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Khong phat duoc su kien enrollment.requested cho yeu cau {RequestId}", evt.RequestId);
            await ResetConnectionAsync();
        }
    }
    // Kiem tra ket noi toi RabbitMQ (dung cho /health/ready)
    public async Task CheckAsync(CancellationToken ct)
    {
        await GetConnectionAsync(ct);
    }
    private async Task PublishCoreAsync<T>(
        string exchange, string routingKey, string messageId, string typeName, T payload, CancellationToken ct)
    {
        var connection = await GetConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        var properties = new BasicProperties
        {
            ContentType = "application/json",
            MessageId = messageId,
            Type = typeName,
            Persistent = true
        };

        await channel.BasicPublishAsync(
            exchange: exchange,
            routingKey: routingKey,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: ct);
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

            // Khai bao hang doi va exchange (idempotent): ben gui khong can cho ben nhan khoi dong truoc
            await using var channel = await _connection.CreateChannelAsync(cancellationToken: ct);
            await channel.QueueDeclareAsync(
                queue: MessagingNames.EnrollmentQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: ct);
            await channel.ExchangeDeclareAsync(
                exchange: MessagingNames.EventsExchange,
                type: ExchangeType.Topic,
                durable: true,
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