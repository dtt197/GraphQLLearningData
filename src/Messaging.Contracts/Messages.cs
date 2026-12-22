namespace LearningData.Messaging;

// Ten hang doi dung chung: tranh loi danh may giua gateway (producer) va worker (consumer)
public static class MessagingNames
{
    public const string EnrollmentQueue = "learning.enrollment.requests";
}

// Cong viec "dang ky hoc phan" gui qua RabbitMQ; chi chua du lieu toi thieu de worker xu ly
public sealed record EnrollmentRequestMessage(
    Guid RequestId,
    int StudentId,
    int CourseId,
    DateTimeOffset RequestedAt);