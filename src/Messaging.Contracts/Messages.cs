using System.Security.Cryptography;
using System.Text;

namespace LearningData.Messaging;

public static class MessagingNames
{
    // Hang doi cong viec (chuong 6): mot thong diep -> mot worker
    public const string EnrollmentQueue = "learning.enrollment.requests";

    // Event bus (chuong 7): topic exchange, mot su kien -> moi queue da bind
    public const string EventsExchange = "learning.events";
}

// Routing key phan cap bang dau cham: subscriber dang ky theo mau (enrollment.*, enrollment.completed...)
public static class EventRoutingKeys
{
    public const string EnrollmentRequested = "enrollment.requested";
    public const string EnrollmentCompleted = "enrollment.completed";
    public const string EnrollmentFailed = "enrollment.failed";
}

public static class EventVersions
{
    // Chi them truong moi co gia tri mac dinh de giu tuong thich tien (giao trinh 7.2.5)
    public const string Current = "1.0";
}

public static class EventIds
{
    // EventId xac dinh theo (RequestId, routing key): neu job bi giao lai va su kien bi phat lai,
    // EventId khong doi nen subscriber khu trung lap duoc
    public static Guid For(Guid requestId, string routingKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{requestId:N}:{routingKey}"));
        return new Guid(hash.AsSpan(0, 16));
    }
}

// Cong viec gui qua hang doi (chuong 6)
public sealed record EnrollmentRequestMessage(
    Guid RequestId,
    int StudentId,
    int CourseId,
    DateTimeOffset RequestedAt);

// ---- Su kien (chuong 7): mo ta dieu DA XAY RA, khong ra lenh cho ai ----

public sealed record EnrollmentRequestedEvent(
    Guid EventId,
    string Version,
    Guid RequestId,
    int StudentId,
    int CourseId,
    DateTimeOffset OccurredAt);

public sealed record EnrollmentCompletedEvent(
    Guid EventId,
    string Version,
    Guid RequestId,
    int StudentId,
    int CourseId,
    int EnrollmentId,
    string Semester,
    bool AlreadyEnrolled,
    DateTimeOffset OccurredAt);

public sealed record EnrollmentFailedEvent(
    Guid EventId,
    string Version,
    Guid RequestId,
    int StudentId,
    int CourseId,
    string ReasonCode,
    string Reason,
    DateTimeOffset OccurredAt);