using GraphQL.Api.Clients;
using GraphQL.Api.Models;
using GraphQL.Api.Services;

namespace GraphQL.Api.Schema;

// Kieu Query: diem vao cho cac thao tac doc. Ten phuong thuc GetXxx -> truong xxx trong schema.
// Tham so la service (da dang ky DI) duoc tu dong tiem; tham so con lai tro thanh argument cua truong.
public sealed class Query
{
    public Task<IReadOnlyList<StudentDto>> GetStudents(
        string? status, IStudentClient students, CancellationToken ct)
        => students.GetStudentsAsync(status, ct);

    public Task<StudentDto?> GetStudent(int id, IStudentClient students, CancellationToken ct)
        => students.GetStudentAsync(id, ct);

    public Task<IReadOnlyList<CourseDto>> GetCourses(
        string? semester, ICourseClient courses, CancellationToken ct)
        => courses.GetCoursesAsync(semester, ct);

    public Task<CourseDto?> GetCourse(int id, ICourseClient courses, CancellationToken ct)
        => courses.GetCourseAsync(id, ct);

    public Task<IReadOnlyList<EnrollmentNode>> GetEnrollments(
        int? studentId, int? courseId, string? semester, string? status,
        LearningDataService service, CancellationToken ct)
        => service.GetEnrollmentNodesAsync(studentId, courseId, semester, status, null, null, ct);

    
    // Trang thai mot yeu cau dang ky bat dong bo (Processing -> Completed)
    public Task<EnrollmentRequestStatus?> GetEnrollmentRequest(
        Guid requestId, EnrollmentRequestService service, CancellationToken ct)
        => service.GetStatusAsync(requestId, ct);
}