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
}