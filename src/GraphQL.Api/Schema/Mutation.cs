using GraphQL.Api.Models;
using GraphQL.Api.Services;

namespace GraphQL.Api.Schema;

// Kieu Mutation: cac thao tac thay doi du lieu
public sealed class Mutation
{
    // Kiem tra sinh vien o Student.Service, ghi o Course.Service, day thong bao SignalR
    public Task<EnrollmentNode> EnrollStudent(
        int studentId, int courseId, LearningDataService service, CancellationToken ct)
        => service.EnrollStudentNodeAsync(studentId, courseId, ct);

    public Task<StudentDto> UpdateStudentStatus(
        int studentId, string status, LearningDataService service, CancellationToken ct)
        => service.UpdateStudentStatusAsync(studentId, status, ct);

    
       // Bat dong bo: dua yeu cau vao hang doi RabbitMQ, tra ve ngay trang thai Processing.
    // idempotencyKey (tuy chon): gui lai cung khoa se nhan lai yeu cau cu, khong tao cong viec moi.
    public async Task<EnrollmentRequestStatus> RequestEnrollment(
        int studentId, int courseId, string? idempotencyKey, EnrollmentRequestService service, CancellationToken ct)
        => (await service.SubmitAsync(studentId, courseId, idempotencyKey, ct)).Status;
}