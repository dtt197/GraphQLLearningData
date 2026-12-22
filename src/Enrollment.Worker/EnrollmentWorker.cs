using System.Text;
using System.Text.Json;
using Grpc.Core;
using LearningData.Contracts;
using LearningData.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace LearningData.Workers;

// Dich vu xu ly nen (worker service pattern): lang nghe hang doi, xu ly tung cong viec, ack/nack thu cong
public sealed class EnrollmentWorker(
    IConfiguration configuration,
    CourseService.CourseServiceClient courseClient,
    ILogger<EnrollmentWorker> logger) : BackgroundService
{
    private readonly string _hostName = configuration["RabbitMq:HostName"] ?? "localhost";

    // Mo phong xu ly lau, de quan sat hang doi va nhieu worker (giong Task.Delay trong giao trinh 6.3.2)
    private readonly TimeSpan _processingDelay =
        TimeSpan.FromSeconds(configuration.GetValue("Worker:SimulatedProcessingSeconds", 2.0));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var factory = new ConnectionFactory
            {
                HostName = _hostName,
                // Tu dong phuc hoi ket noi: consumer duoc dang ky lai, hang doi khai bao lai (giao trinh 6.2.6)
                AutomaticRecoveryEnabled = true,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
            };

            await using var connection = await ConnectWithRetryAsync(factory, stoppingToken);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

            // Khai bao hang doi la thao tac idempotent: worker va gateway deu khai bao duoc, khong can lo thu tu khoi dong
            await channel.QueueDeclareAsync(
                queue: MessagingNames.EnrollmentQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: stoppingToken);

            // Moi worker chi giu 1 thong diep chua ack: cac worker canh tranh chia deu cong viec
            await channel.BasicQosAsync(
                prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, eventArgs) => HandleAsync(channel, eventArgs, stoppingToken);

            // autoAck: false -> broker giu thong diep cho den khi worker ack
            await channel.BasicConsumeAsync(
                queue: MessagingNames.EnrollmentQueue,
                autoAck: false,
                consumer: consumer,
                cancellationToken: stoppingToken);

            logger.LogInformation("Enrollment.Worker dang lang nghe hang doi {Queue}.", MessagingNames.EnrollmentQueue);

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Enrollment.Worker dang dung.");
        }
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs eventArgs, CancellationToken ct)
    {
        EnrollmentRequestMessage? job = null;
        try
        {
            job = JsonSerializer.Deserialize<EnrollmentRequestMessage>(Encoding.UTF8.GetString(eventArgs.Body.Span));
        }
        catch (JsonException)
        {
            // job van la null, xu ly ben duoi
        }

        // Thong diep hong: tu choi, khong dua lai hang doi vi lan sau van hong (giao trinh 6.2.4)
        if (job is null)
        {
            logger.LogError(
                "Thong diep hong (MessageId={MessageId}), loai bo khong dua lai hang doi.",
                eventArgs.BasicProperties.MessageId);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
            return;
        }

        try
        {
            logger.LogInformation(
                "Nhan yeu cau {RequestId}: sinh vien {StudentId} -> hoc phan {CourseId}{Redelivered}",
                job.RequestId, job.StudentId, job.CourseId, eventArgs.Redelivered ? " (giao lai)" : "");

            await Task.Delay(_processingDelay, ct);

            var reply = await courseClient.EnrollAsync(
                new EnrollRequest { StudentId = job.StudentId, CourseId = job.CourseId },
                deadline: DateTime.UtcNow.AddSeconds(10),
                cancellationToken: ct);

            logger.LogInformation(
                "Da xu ly yeu cau {RequestId}: dang ky #{EnrollmentId} ({Semester})",
                job.RequestId, reply.Id, reply.Semester);

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Worker dang dung khi chua ack: RabbitMQ se giao lai thong diep (at-least-once)
            logger.LogWarning("Worker dung khi dang xu ly {RequestId}, thong diep se duoc giao lai.", job.RequestId);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.AlreadyExists)
        {
            // Co the xay ra khi thong diep bi giao lai hoac nguoi dung gui trung: ack de xu ly idempotent
            logger.LogWarning("Yeu cau {RequestId} trung lap (sinh vien da dang ky), bo qua.", job.RequestId);
            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            // Loi tam thoi cua Course.Service: dua lai hang doi de thu lai, nghi 5 giay de khong quay vong lien tuc
            logger.LogWarning(
                "Course.Service tam thoi khong san sang ({Status}), dua yeu cau {RequestId} lai hang doi.",
                ex.StatusCode, job.RequestId);

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: true);
        }
        catch (RpcException ex)
        {
            // Loi vinh vien (vi du hoc phan khong ton tai): khong thu lai
            logger.LogError(
                "Yeu cau {RequestId} bi tu choi vinh vien: {Status} - {Detail}",
                job.RequestId, ex.StatusCode, ex.Status.Detail);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Loi khong du kien khi xu ly yeu cau {RequestId}, loai bo.", job.RequestId);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
        }
    }

    // RabbitMQ co the chua san sang khi worker khoi dong (depends_on khong dam bao): thu lai den khi duoc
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