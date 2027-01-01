using System.Collections.Concurrent;
using System.Text.Json;
using LearningData.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace LearningData.Workers;

// Subscriber thu hai: dem va ghi log moi su kien enrollment.*. Queue rieng => nhan BAN SAO cua moi su kien,
// khong canh tranh voi gateway (khac competing consumers o chuong 6).
public sealed class AnalyticsWorker(IConfiguration configuration, ILogger<AnalyticsWorker> logger)
    : BackgroundService
{
    private const string QueueName = "learning.analytics.enrollment-events";

    private readonly string _hostName = configuration["RabbitMq:HostName"] ?? "localhost";

    // "enrollment.*": * khop dung mot cap => requested, completed, failed (giao trinh 7.2.2)
    private readonly string _bindingPattern = configuration["Analytics:BindingPattern"] ?? "enrollment.*";

    private readonly ConcurrentDictionary<Guid, byte> _processed = new();
    private readonly ConcurrentDictionary<string, int> _counters = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var factory = new ConnectionFactory
            {
                HostName = _hostName,
                AutomaticRecoveryEnabled = true,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
            };

            await using var connection = await ConnectWithRetryAsync(factory, stoppingToken);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

            await channel.ExchangeDeclareAsync(
                exchange: MessagingNames.EventsExchange,
                type: ExchangeType.Topic,
                durable: true,
                autoDelete: false,
                arguments: null,
                cancellationToken: stoppingToken);

            await channel.QueueDeclareAsync(
                queue: QueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: stoppingToken);

            await channel.QueueBindAsync(
                queue: QueueName,
                exchange: MessagingNames.EventsExchange,
                routingKey: _bindingPattern,
                arguments: null,
                cancellationToken: stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, eventArgs) => HandleAsync(channel, eventArgs, stoppingToken);

            await channel.BasicConsumeAsync(
                queue: QueueName,
                autoAck: false,
                consumer: consumer,
                cancellationToken: stoppingToken);

            logger.LogInformation(
                "Analytics.Worker dang subscribe {Exchange} voi mau {Pattern}, queue {Queue}",
                MessagingNames.EventsExchange, _bindingPattern, QueueName);

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Analytics.Worker dang dung.");
        }
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs eventArgs, CancellationToken ct)
    {
        var deliveryTag = eventArgs.DeliveryTag;

        try
        {
            // Chi doc cac truong can dung: truong moi them o phien ban sau se bi bo qua (tuong thich tien, 7.2.5)
            using var document = JsonDocument.Parse(eventArgs.Body);
            var root = document.RootElement;

            if (!root.TryGetProperty("EventId", out var idElement) || !idElement.TryGetGuid(out var eventId))
            {
                logger.LogError("Su kien khong co EventId hop le, loai bo.");
                await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: false);
                return;
            }

            if (_processed.ContainsKey(eventId))
            {
                logger.LogInformation("Bo qua su kien trung lap {EventId}", eventId);
                await channel.BasicAckAsync(deliveryTag, multiple: false);
                return;
            }

            var requestId = root.TryGetProperty("RequestId", out var requestElement) ? requestElement.GetString() : null;
            var version = root.TryGetProperty("Version", out var versionElement) ? versionElement.GetString() : null;

            _counters.AddOrUpdate(eventArgs.RoutingKey, 1, (_, current) => current + 1);
            _processed.TryAdd(eventId, 0);

            logger.LogInformation(
                "[analytics] {RoutingKey} v{Version} request={RequestId} | requested={Requested} completed={Completed} failed={Failed}",
                eventArgs.RoutingKey,
                version,
                requestId,
                _counters.GetValueOrDefault(EventRoutingKeys.EnrollmentRequested),
                _counters.GetValueOrDefault(EventRoutingKeys.EnrollmentCompleted),
                _counters.GetValueOrDefault(EventRoutingKeys.EnrollmentFailed));

            await channel.BasicAckAsync(deliveryTag, multiple: false);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Su kien sai dinh dang, loai bo.");
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Loi khi xu ly su kien, loai bo.");
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: false);
        }
    }

    private async Task<IConnection> ConnectWithRetryAsync(ConnectionFactory factory, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                return await factory.CreateConnectionAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(
                    "Chua ket noi duoc RabbitMQ ({Host}): {Message}. Thu lai sau 5 giay...", _hostName, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }
}