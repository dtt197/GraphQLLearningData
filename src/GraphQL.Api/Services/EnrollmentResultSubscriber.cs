using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using GraphQL.Api.Models;
using LearningData.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace GraphQL.Api.Services;

// Subscriber: queue RIENG cua gateway, bind vao topic exchange (giao trinh 7.2.2, 7.3.2).
// Nhan ket qua xu ly tu worker, cap nhat trang thai, roi dung SignalR day toi client (cau noi 7.2.6).
public sealed class EnrollmentResultSubscriber(
    IConfiguration configuration,
    EnrollmentRequestStore store,
    IEventNotifier notifier,
    ILogger<EnrollmentResultSubscriber> logger) : BackgroundService
{
    public const string QueueName = "learning.gateway.enrollment-results";

    private readonly string _hostName = configuration["RabbitMq:HostName"] ?? "localhost";

    // Khu trung lap theo EventId (trong bo nho: mat khi khoi dong lai, xem muc han che trong README)
    private readonly ConcurrentDictionary<Guid, byte> _processed = new();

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

            // Queue BEN VUNG: khi gateway tam dung, su kien van duoc giu lai cho den khi gateway quay lai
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
                routingKey: EventRoutingKeys.EnrollmentCompleted,
                arguments: null,
                cancellationToken: stoppingToken);

            await channel.QueueBindAsync(
                queue: QueueName,
                exchange: MessagingNames.EventsExchange,
                routingKey: EventRoutingKeys.EnrollmentFailed,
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
                "Gateway dang subscribe {Exchange}: {Completed}, {Failed}",
                MessagingNames.EventsExchange, EventRoutingKeys.EnrollmentCompleted, EventRoutingKeys.EnrollmentFailed);

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("EnrollmentResultSubscriber dang dung.");
        }
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs eventArgs, CancellationToken ct)
    {
        var deliveryTag = eventArgs.DeliveryTag;

        try
        {
            var json = Encoding.UTF8.GetString(eventArgs.Body.Span);

            switch (eventArgs.RoutingKey)
            {
                case EventRoutingKeys.EnrollmentCompleted:
                {
                    var completed = JsonSerializer.Deserialize<EnrollmentCompletedEvent>(json);
                    if (completed is null)
                    {
                        await RejectAsync(channel, deliveryTag, "enrollment.completed rong");
                        return;
                    }

                    if (_processed.ContainsKey(completed.EventId))
                    {
                        logger.LogInformation("Bo qua su kien trung lap {EventId}", completed.EventId);
                        await channel.BasicAckAsync(deliveryTag, multiple: false);
                        return;
                    }

                    logger.LogInformation(
                        "Nhan {RoutingKey} v{Version}: yeu cau {RequestId} -> dang ky #{EnrollmentId}",
                        eventArgs.RoutingKey, completed.Version, completed.RequestId, completed.EnrollmentId);

                    await OnCompletedAsync(completed, ct);
                    _processed.TryAdd(completed.EventId, 0);
                    break;
                }

                case EventRoutingKeys.EnrollmentFailed:
                {
                    var failed = JsonSerializer.Deserialize<EnrollmentFailedEvent>(json);
                    if (failed is null)
                    {
                        await RejectAsync(channel, deliveryTag, "enrollment.failed rong");
                        return;
                    }

                    if (_processed.ContainsKey(failed.EventId))
                    {
                        logger.LogInformation("Bo qua su kien trung lap {EventId}", failed.EventId);
                        await channel.BasicAckAsync(deliveryTag, multiple: false);
                        return;
                    }

                    logger.LogInformation(
                        "Nhan {RoutingKey} v{Version}: yeu cau {RequestId} that bai ({ReasonCode})",
                        eventArgs.RoutingKey, failed.Version, failed.RequestId, failed.ReasonCode);

                    await OnFailedAsync(failed, ct);
                    _processed.TryAdd(failed.EventId, 0);
                    break;
                }

                default:
                    await RejectAsync(channel, deliveryTag, $"routing key khong ho tro: {eventArgs.RoutingKey}");
                    return;
            }

            // Chi ack sau khi da cap nhat trang thai va day thong bao
            await channel.BasicAckAsync(deliveryTag, multiple: false);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Su kien sai dinh dang, loai bo khong dua lai hang doi.");
            await SafeNackAsync(channel, deliveryTag, requeue: false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Dang dung: khong ack, RabbitMQ giao lai khi gateway chay lai
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Loi khi xu ly su kien, loai bo khong dua lai hang doi.");
            await SafeNackAsync(channel, deliveryTag, requeue: false);
        }
    }

    private async Task OnCompletedAsync(EnrollmentCompletedEvent e, CancellationToken ct)
    {
        var message = e.AlreadyEnrolled ? "Sinh vien da dang ky hoc phan nay tu truoc." : null;
        store.SetResult(e.RequestId, e.StudentId, e.CourseId, "Completed", message, e.EnrollmentId);

        // Thong bao chung cho ai dang theo doi sinh vien/hoc phan (giong dang ky dong bo cua tuan 3)
        if (!e.AlreadyEnrolled)
        {
            await notifier.EnrollmentCreatedAsync(
                new EnrollmentDto(e.EnrollmentId, e.StudentId, e.CourseId, e.Semester, "enrolled", null), ct);
        }

        // Thong bao rieng cho nguoi gui yeu cau
        await notifier.EnrollmentRequestFinishedAsync(
            new EnrollmentRequestFinishedMessage(
                e.RequestId, e.StudentId, e.CourseId, "Completed", message, e.EnrollmentId, e.OccurredAt),
            ct);
    }

    private async Task OnFailedAsync(EnrollmentFailedEvent e, CancellationToken ct)
    {
        var message = $"{e.ReasonCode}: {e.Reason}";
        store.SetResult(e.RequestId, e.StudentId, e.CourseId, "Failed", message, null);

        await notifier.EnrollmentRequestFinishedAsync(
            new EnrollmentRequestFinishedMessage(
                e.RequestId, e.StudentId, e.CourseId, "Failed", message, null, e.OccurredAt),
            ct);
    }

    private async Task RejectAsync(IChannel channel, ulong deliveryTag, string reason)
    {
        logger.LogError("Loai bo thong diep: {Reason}", reason);
        await SafeNackAsync(channel, deliveryTag, requeue: false);
    }

    private async Task SafeNackAsync(IChannel channel, ulong deliveryTag, bool requeue)
    {
        try
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: requeue);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Khong gui duoc nack (kenh co the da dong).");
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