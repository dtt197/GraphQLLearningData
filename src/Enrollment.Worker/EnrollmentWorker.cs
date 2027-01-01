using System.Text;
using System.Text.Json;
using Grpc.Core;
using LearningData.Contracts;
using LearningData.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace LearningData.Workers;

// Worker nhan job tu hang doi, xu ly xong thi PHAT SU KIEN len event bus.
// Khi nhan SIGTERM: ngung nhan viec moi, lam XONG viec dang do roi moi thoat (giao trinh 8.2.7).
public sealed class EnrollmentWorker(
    IConfiguration configuration,
    CourseService.CourseServiceClient courseClient,
    ILogger<EnrollmentWorker> logger) : BackgroundService
{
    private readonly string _hostName = configuration["RabbitMq:HostName"] ?? "localhost";

    private readonly TimeSpan _processingDelay =
        TimeSpan.FromSeconds(configuration.GetValue("Worker:SimulatedProcessingSeconds", 2.0));

    // Tai mot thoi diem chi co mot viec dang xu ly (prefetch = 1); cung dung de cho viec do khi dung worker
    private readonly SemaphoreSlim _inFlight = new(1, 1);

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

            await channel.QueueDeclareAsync(
                queue: MessagingNames.EnrollmentQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: stoppingToken);

            await channel.ExchangeDeclareAsync(
                exchange: MessagingNames.EventsExchange,
                type: ExchangeType.Topic,
                durable: true,
                autoDelete: false,
                arguments: null,
                cancellationToken: stoppingToken);

            await channel.BasicQosAsync(
                prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(channel);

            // KHONG truyen stoppingToken vao xu ly tung viec: viec da nhan phai duoc lam xong
            consumer.ReceivedAsync += (_, eventArgs) => HandleAsync(channel, eventArgs);

            var consumerTag = await channel.BasicConsumeAsync(
                queue: MessagingNames.EnrollmentQueue,
                autoAck: false,
                consumer: consumer,
                cancellationToken: stoppingToken);

            logger.LogInformation(
                "Enrollment.Worker dang lang nghe hang doi {Queue}, se phat su kien len exchange {Exchange}. PID={PID}",
                MessagingNames.EnrollmentQueue, MessagingNames.EventsExchange, Environment.ProcessId);

            try
            {
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Nhan tin hieu dung, chuyen sang giai doan don dep
            }

            await DrainAsync(channel, consumerTag);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Enrollment.Worker da dung.");
        }
    }

    // Ngung nhan viec moi, cho viec dang xu ly hoan tat (Docker cho toi stop_grace_period roi moi SIGKILL)
    private async Task DrainAsync(IChannel channel, string consumerTag)
    {
        logger.LogInformation("Nhan tin hieu dung: ngung nhan viec moi, cho viec dang xu ly hoan tat...");

        try
        {
            await channel.BasicCancelAsync(consumerTag);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Khong huy duoc consumer (ket noi co the da dong).");
        }

        if (await _inFlight.WaitAsync(TimeSpan.FromSeconds(25)))
        {
            _inFlight.Release();
            logger.LogInformation("Khong con viec dang xu ly. Worker dung gon gang.");
        }
        else
        {
            logger.LogWarning("Het thoi gian cho: con viec chua xong, thong diep chua ack se duoc giao lai.");
        }
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs eventArgs)
    {
        await _inFlight.WaitAsync();
        try
        {
            await HandleCoreAsync(channel, eventArgs);
        }
        finally
        {
            _inFlight.Release();
        }
    }

    private async Task HandleCoreAsync(IChannel channel, BasicDeliverEventArgs eventArgs)
    {
        var deliveryTag = eventArgs.DeliveryTag;

        EnrollmentRequestMessage? job = null;
        try
        {
            job = JsonSerializer.Deserialize<EnrollmentRequestMessage>(Encoding.UTF8.GetString(eventArgs.Body.Span));
        }
        catch (JsonException)
        {
            // job van la null, xu ly ben duoi
        }

        // Thong diep hong: loai bo, khong dua lai hang doi vi lan sau van hong
        if (job is null)
        {
            logger.LogError(
                "Thong diep hong (MessageId={MessageId}), loai bo khong dua lai hang doi.",
                eventArgs.BasicProperties.MessageId);
            await SafeNackAsync(channel, deliveryTag, requeue: false);
            return;
        }

        try
        {
            logger.LogInformation(
                "Nhan yeu cau {RequestId}: sinh vien {StudentId} -> hoc phan {CourseId}{Redelivered}",
                job.RequestId, job.StudentId, job.CourseId, eventArgs.Redelivered ? " (giao lai)" : "");

            await ProcessAsync(channel, job);

            // Chi ack SAU KHI da phat su kien (giao trinh 7.3.1)
            await channel.BasicAckAsync(deliveryTag, multiple: false);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            // Loi tam thoi cua Course.Service: dua lai hang doi de thu lai
            logger.LogWarning(
                "Course.Service tam thoi khong san sang ({Status}), dua yeu cau {RequestId} lai hang doi.",
                ex.StatusCode, job.RequestId);
            await RequeueLaterAsync(channel, deliveryTag);
        }
        catch (RpcException ex)
        {
            // Loi nghiep vu vinh vien: khong thu lai, bao ket qua bang su kien enrollment.failed
            await FailAsync(channel, deliveryTag, job, ex);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Loi khong du kien khi xu ly yeu cau {RequestId}, dua lai hang doi.", job.RequestId);
            await RequeueLaterAsync(channel, deliveryTag);
        }
    }

    private async Task ProcessAsync(IChannel channel, EnrollmentRequestMessage job)
    {
        await Task.Delay(_processingDelay);

        EnrollmentMessage enrollment;
        var alreadyEnrolled = false;

        try
        {
            enrollment = await courseClient.EnrollAsync(
                new EnrollRequest { StudentId = job.StudentId, CourseId = job.CourseId },
                deadline: DateTime.UtcNow.AddSeconds(10));
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.AlreadyExists)
        {
            // Idempotent: job bi giao lai hoac nguoi dung gui trung. Ket qua mong muon da dat duoc.
            alreadyEnrolled = true;
            var existing = await courseClient.ListEnrollmentsAsync(
                new ListEnrollmentsRequest { StudentId = job.StudentId, CourseId = job.CourseId },
                deadline: DateTime.UtcNow.AddSeconds(10));

            var found = existing.Enrollments.FirstOrDefault(e => e.Status != "dropped");
            if (found is null)
            {
                throw;
            }

            enrollment = found;
        }

        var completed = new EnrollmentCompletedEvent(
            EventIds.For(job.RequestId, EventRoutingKeys.EnrollmentCompleted),
            EventVersions.Current,
            job.RequestId,
            job.StudentId,
            job.CourseId,
            enrollment.Id,
            enrollment.Semester,
            alreadyEnrolled,
            DateTimeOffset.UtcNow);

        await PublishEventAsync(channel, EventRoutingKeys.EnrollmentCompleted, completed.EventId, completed);

        logger.LogInformation(
            "Da xu ly yeu cau {RequestId}: dang ky #{EnrollmentId} ({Semester}){Duplicate}. Da phat su kien {RoutingKey}.",
            job.RequestId, enrollment.Id, enrollment.Semester,
            alreadyEnrolled ? " [da dang ky tu truoc]" : "", EventRoutingKeys.EnrollmentCompleted);
    }

    private async Task FailAsync(IChannel channel, ulong deliveryTag, EnrollmentRequestMessage job, RpcException ex)
    {
        var reasonCode = ex.Trailers.GetValue("error-code") ?? ex.StatusCode.ToString().ToUpperInvariant();
        logger.LogError(
            "Yeu cau {RequestId} that bai vinh vien: {Code} - {Detail}", job.RequestId, reasonCode, ex.Status.Detail);

        try
        {
            var failed = new EnrollmentFailedEvent(
                EventIds.For(job.RequestId, EventRoutingKeys.EnrollmentFailed),
                EventVersions.Current,
                job.RequestId,
                job.StudentId,
                job.CourseId,
                reasonCode,
                ex.Status.Detail,
                DateTimeOffset.UtcNow);

            await PublishEventAsync(channel, EventRoutingKeys.EnrollmentFailed, failed.EventId, failed);
            await channel.BasicAckAsync(deliveryTag, multiple: false);
        }
        catch (Exception publishEx)
        {
            logger.LogError(
                publishEx, "Khong phat duoc su kien that bai cho yeu cau {RequestId}, dua lai hang doi.", job.RequestId);
            await RequeueLaterAsync(channel, deliveryTag);
        }
    }

    private static async Task PublishEventAsync<TEvent>(
        IChannel channel, string routingKey, Guid eventId, TEvent evt)
    {
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(evt));
        var properties = new BasicProperties
        {
            ContentType = "application/json",
            MessageId = eventId.ToString(),
            Type = typeof(TEvent).Name,
            Persistent = true
        };

        await channel.BasicPublishAsync(
            exchange: MessagingNames.EventsExchange,
            routingKey: routingKey,
            mandatory: false,
            basicProperties: properties,
            body: body);
    }

    private async Task RequeueLaterAsync(IChannel channel, ulong deliveryTag)
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        await SafeNackAsync(channel, deliveryTag, requeue: true);
    }

    private async Task SafeNackAsync(IChannel channel, ulong deliveryTag, bool requeue)
    {
        try
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: requeue);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Khong gui duoc nack (kenh co the da dong); RabbitMQ se giao lai thong diep.");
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