using System.Collections.Concurrent;
using System.Net;
using GraphQL.Api.Clients;
using GraphQL.Api.Models;
using LearningData.Messaging;

namespace GraphQL.Api.Services;

public sealed record EnrollmentRequestState(
    int StudentId, int CourseId, string Status, string? Message, int? EnrollmentId);

public sealed record IdempotencyEntry(Guid RequestId, int StudentId, int CourseId);

public sealed record SubmitResult(EnrollmentRequestStatus Status, bool Replayed);

// Kho trang thai yeu cau trong bo nho (he thong that dung co so du lieu).
// Duoc cap nhat boi EnrollmentResultSubscriber khi nhan su kien ket qua.
public sealed class EnrollmentRequestStore
{
    private readonly ConcurrentDictionary<Guid, EnrollmentRequestState> _requests = new();
    private readonly ConcurrentDictionary<string, IdempotencyEntry> _keys = new();

    // Tuan tu hoa "kiem tra khoa -> gui -> gan khoa" de hai yeu cau cung khoa dong thoi khong tao hai cong viec.
    // (He thong that dung bang co rang buoc UNIQUE tren khoa.)
    public SemaphoreSlim KeyLock { get; } = new(1, 1);

    public IdempotencyEntry? GetByKey(string key) => _keys.GetValueOrDefault(key);

    public void BindKey(string key, IdempotencyEntry entry) => _keys[key] = entry;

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
    EnrollmentRequestStore store,
    ILogger<EnrollmentRequestService> logger)
{
    // Gui yeu cau dang ky vao hang doi. Neu co Idempotency-Key, gui lai cung khoa se nhan lai ket qua cu
    // thay vi tao cong viec moi: an toan khi may khach gui lai sau khi het thoi gian cho.
    public async Task<SubmitResult> SubmitAsync(
        int studentId, int courseId, string? idempotencyKey, CancellationToken ct)
    {
        idempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();

        if (idempotencyKey is null)
        {
            return new SubmitResult(await SubmitCoreAsync(studentId, courseId, ct), false);
        }

        if (idempotencyKey.Length > 100)
        {
            throw new ServiceException(
                "INVALID_IDEMPOTENCY_KEY", "Idempotency-Key toi da 100 ky tu.", HttpStatusCode.BadRequest);
        }

        await store.KeyLock.WaitAsync(ct);
        try
        {
            var existing = store.GetByKey(idempotencyKey);
            if (existing is not null)
            {
                if (existing.StudentId != studentId || existing.CourseId != courseId)
                {
                    throw new ServiceException(
                        "IDEMPOTENCY_KEY_CONFLICT",
                        "Idempotency-Key nay da duoc dung cho mot yeu cau khac.",
                        HttpStatusCode.Conflict);
                }

                logger.LogInformation(
                    "Yeu cau lap lai voi Idempotency-Key {IdempotencyKey}: tra ket qua cu cua yeu cau {RequestId}",
                    idempotencyKey, existing.RequestId);

                var current = await GetStatusAsync(existing.RequestId, ct)
                    ?? new EnrollmentRequestStatus(
                        existing.RequestId, studentId, courseId, "Processing", StatusUrl(existing.RequestId));
                return new SubmitResult(current, true);
            }

            var created = await SubmitCoreAsync(studentId, courseId, ct);
            store.BindKey(idempotencyKey, new IdempotencyEntry(created.RequestId, studentId, courseId));
            return new SubmitResult(created, false);
        }
        finally
        {
            store.KeyLock.Release();
        }
    }

    private async Task<EnrollmentRequestStatus> SubmitCoreAsync(int studentId, int courseId, CancellationToken ct)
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

        await publisher.PublishRequestedEventAsync(
            new EnrollmentRequestedEvent(
                EventIds.For(message.RequestId, EventRoutingKeys.EnrollmentRequested),
                EventVersions.Current,
                message.RequestId,
                studentId,
                courseId,
                message.RequestedAt),
            ct);

        // RequestId xuat hien o gateway, worker, subscriber, analytics: dung de truy vet mot yeu cau xuyen dich vu
        logger.LogInformation(
            "Gateway da gui yeu cau {RequestId}: sinh vien {StudentId} -> hoc phan {CourseId}",
            message.RequestId, studentId, courseId);

        return new EnrollmentRequestStatus(
            message.RequestId, studentId, courseId, "Processing", StatusUrl(message.RequestId));
    }

    // Trang thai chinh thuc den tu su kien ket qua. Neu van Processing, doi chieu voi Course.Service
    // (nguon su that cua dang ky hoc) de bu truong hop su kien den cham hoac that lac.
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