using System.Collections.Concurrent;
using System.Net;
using GraphQL.Api.Clients;
using GraphQL.Api.Models;
using LearningData.Messaging;

namespace GraphQL.Api.Services;

public sealed record EnrollmentRequestState(
    int StudentId, int CourseId, string Status, string? Message, int? EnrollmentId);

// Kho trang thai yeu cau trong bo nho (he thong that dung co so du lieu).
// Duoc cap nhat boi EnrollmentResultSubscriber khi nhan su kien ket qua.
public sealed class EnrollmentRequestStore
{
    private readonly ConcurrentDictionary<Guid, EnrollmentRequestState> _requests = new();

    public void AddProcessing(Guid requestId, int studentId, int courseId) =>
        _requests[requestId] = new EnrollmentRequestState(studentId, courseId, "Processing", null, null);

    // Upsert theo su kien: tao moi neu gateway da khoi dong lai va mat trang thai cu
    public void SetResult(
        Guid requestId, int studentId, int courseId, string status, string? message, int? enrollmentId) =>
        _requests[requestId] = new EnrollmentRequestState(studentId, courseId, status, message, enrollmentId);

    public void Remove(Guid requestId) => _requests.TryRemove(requestId, out _);

    public EnrollmentRequestState? Get(Guid requestId) => _requests.GetValueOrDefault(requestId);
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
        store.AddProcessing(message.RequestId, studentId, courseId);

        try
        {
            await publisher.PublishAsync(message, ct);
        }
        catch
        {
            store.Remove(message.RequestId);
            throw;
        }

        // Su kien "da tiep nhan yeu cau": ai quan tam (vd Analytics) tu dang ky nhan, gateway khong can biet
        await publisher.PublishRequestedEventAsync(
            new EnrollmentRequestedEvent(
                EventIds.For(message.RequestId, EventRoutingKeys.EnrollmentRequested),
                EventVersions.Current,
                message.RequestId,
                studentId,
                courseId,
                message.RequestedAt),
            ct);

        return new EnrollmentRequestStatus(
            message.RequestId, studentId, courseId, "Processing", StatusUrl(message.RequestId));
    }

    // Trang thai chinh thuc den tu su kien ket qua. Neu van Processing, doi chieu voi Course.Service
    // (nguon su that cua dang ky hoc) de bu truong hop su kien den cham hoac that lac:
    // kenh su kien/thoi gian thuc khong phai nguon su that duy nhat (giao trinh 3.1.1).
    public async Task<EnrollmentRequestStatus?> GetStatusAsync(Guid requestId, CancellationToken ct)
    {
        var state = store.Get(requestId);
        if (state is null)
        {
            return null;
        }

        if (state.Status != "Processing")
        {
            return ToStatus(requestId, state);
        }

        var enrollments = await courses.GetEnrollmentsAsync(state.StudentId, state.CourseId, null, null, ct);
        return enrollments.Any(e => e.Status != "dropped")
            ? ToStatus(requestId, state with { Status = "Completed" })
            : ToStatus(requestId, state);
    }

    private static EnrollmentRequestStatus ToStatus(Guid requestId, EnrollmentRequestState state) =>
        new(requestId, state.StudentId, state.CourseId, state.Status, StatusUrl(requestId), state.Message);

    private static string StatusUrl(Guid requestId) => $"/api/enrollment-requests/{requestId}";
}