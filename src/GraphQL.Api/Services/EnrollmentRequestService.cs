using System.Collections.Concurrent;
using System.Net;
using GraphQL.Api.Clients;
using GraphQL.Api.Models;
using LearningData.Messaging;

namespace GraphQL.Api.Services;

// Luu tam (trong bo nho) yeu cau nao ung voi sinh vien/hoc phan nao, de tra loi cau hoi "yeu cau xong chua".
// He thong that se luu trong co so du lieu (giao trinh 6.3.1).
public sealed class EnrollmentRequestStore
{
    private readonly ConcurrentDictionary<Guid, (int StudentId, int CourseId)> _requests = new();

    public void Add(Guid requestId, int studentId, int courseId) =>
        _requests[requestId] = (studentId, courseId);

    public void Remove(Guid requestId) => _requests.TryRemove(requestId, out _);

    public bool TryGet(Guid requestId, out (int StudentId, int CourseId) request) =>
        _requests.TryGetValue(requestId, out request);
}

public sealed class EnrollmentRequestService(
    IStudentClient students,
    ICourseClient courses,
    RabbitMqPublisher publisher,
    EnrollmentRequestStore store)
{
    // Gui yeu cau dang ky vao hang doi va tra ngay trang thai Processing
    public async Task<EnrollmentRequestStatus> SubmitAsync(int studentId, int courseId, CancellationToken ct)
    {
        // Kiem tra nhanh o bien (dong bo): loi nghiep vu bao ngay cho nguoi dung, khong dua vao hang doi
        var studentTask = students.GetStudentAsync(studentId, ct);
        var courseTask = courses.GetCourseAsync(courseId, ct);
        var existingTask = courses.GetEnrollmentsAsync(studentId, courseId, null, null, ct);
        await Task.WhenAll(studentTask, courseTask, existingTask);

        var student = await studentTask
            ?? throw new ServiceException("STUDENT_NOT_FOUND", "Khong tim thay sinh vien.", HttpStatusCode.NotFound);

        if (student.Status != "active")
        {
            throw new ServiceException(
                "STUDENT_NOT_ACTIVE",
                "Chi sinh vien dang hoc (active) moi duoc dang ky hoc phan.",
                HttpStatusCode.Conflict);
        }

        if (await courseTask is null)
        {
            throw new ServiceException("COURSE_NOT_FOUND", "Khong tim thay hoc phan.", HttpStatusCode.NotFound);
        }

        if ((await existingTask).Any(e => e.Status != "dropped"))
        {
            throw new ServiceException(
                "ALREADY_ENROLLED", "Sinh vien da dang ky hoc phan nay.", HttpStatusCode.Conflict);
        }

        var message = new EnrollmentRequestMessage(Guid.NewGuid(), studentId, courseId, DateTimeOffset.UtcNow);
        store.Add(message.RequestId, studentId, courseId);

        try
        {
            await publisher.PublishAsync(message, ct);
        }
        catch
        {
            store.Remove(message.RequestId);
            throw;
        }

        return new EnrollmentRequestStatus(
            message.RequestId, studentId, courseId, "Processing", StatusUrl(message.RequestId));
    }

    // Processing cho den khi dang ky that su xuat hien o Course.Service, sau do la Completed.
    // (Bai 7 se thay cach suy ra nay bang su kien hoan tat do worker phat.)
    public async Task<EnrollmentRequestStatus?> GetStatusAsync(Guid requestId, CancellationToken ct)
    {
        if (!store.TryGet(requestId, out var request))
        {
            return null;
        }

        var enrollments = await courses.GetEnrollmentsAsync(request.StudentId, request.CourseId, null, null, ct);
        var completed = enrollments.Any(e => e.Status != "dropped");

        return new EnrollmentRequestStatus(
            requestId, request.StudentId, request.CourseId,
            completed ? "Completed" : "Processing", StatusUrl(requestId));
    }

    private static string StatusUrl(Guid requestId) => $"/api/enrollment-requests/{requestId}";
}