using System.Net;
using GraphQL.Api.Clients;
using GraphQL.Api.Models;
using GraphQL.Api.Schema;

namespace GraphQL.Api.Services;

// Logic gop du lieu tu Student.Service va Course.Service, cung cac thao tac ghi co day thong bao.
// Tuan sau: cac resolver GraphQL se goi lai class nay.
public sealed class LearningDataService(IStudentClient students, ICourseClient courses, IEventNotifier notifier)
{
    // Sinh vien + cac dang ky hoc + thong tin tung hoc phan (truy van long nhau, gop tu 2 service)
    public async Task<StudentOverviewDto?> GetStudentOverviewAsync(
        int studentId, string? semester, string? status, CancellationToken ct)
    {
        var studentTask = students.GetStudentAsync(studentId, ct);
        var enrollmentsTask = courses.GetEnrollmentsAsync(studentId, null, semester, status, ct);
        await Task.WhenAll(studentTask, enrollmentsTask);

        var student = await studentTask;
        if (student is null)
        {
            return null;
        }

        var enrollments = await enrollmentsTask;
        var courseList = await courses.GetCoursesByIdsAsync(enrollments.Select(e => e.CourseId), ct);
        var courseMap = courseList.ToDictionary(c => c.Id);

        var details = enrollments
            .Select(e => new EnrollmentDetailDto(
                e.Id, e.Semester, e.Status, e.Grade, courseMap.GetValueOrDefault(e.CourseId)))
            .ToList();

        return new StudentOverviewDto(student, details);
    }

    // Hoc phan + danh sach sinh vien da dang ky
    public async Task<CourseOverviewDto?> GetCourseOverviewAsync(
        int courseId, string? semester, string? status, CancellationToken ct)
    {
        var courseTask = courses.GetCourseAsync(courseId, ct);
        var enrollmentsTask = courses.GetEnrollmentsAsync(null, courseId, semester, status, ct);
        await Task.WhenAll(courseTask, enrollmentsTask);

        var course = await courseTask;
        if (course is null)
        {
            return null;
        }

        var enrollments = await enrollmentsTask;
        var studentList = await students.GetStudentsByIdsAsync(enrollments.Select(e => e.StudentId), ct);
        var studentMap = studentList.ToDictionary(s => s.Id);

        var details = enrollments
            .Select(e => new EnrolledStudentDto(
                e.Id, e.Semester, e.Status, e.Grade, studentMap.GetValueOrDefault(e.StudentId)))
            .ToList();

        return new CourseOverviewDto(course, details);
    }

    // Dang ky hoc phan: kiem tra sinh vien o Student.Service, ghi o Course.Service, roi day thong bao
    public async Task<EnrollmentDto> EnrollStudentAsync(int studentId, int courseId, CancellationToken ct)
    {
        var student = await students.GetStudentAsync(studentId, ct)
            ?? throw new ServiceException("STUDENT_NOT_FOUND", "Khong tim thay sinh vien.", HttpStatusCode.NotFound);

        if (student.Status != "active")
        {
            throw new ServiceException(
                "STUDENT_NOT_ACTIVE",
                "Chi sinh vien dang hoc (active) moi duoc dang ky hoc phan.",
                HttpStatusCode.Conflict);
        }

        var enrollment = await courses.EnrollAsync(studentId, courseId, ct);
        await notifier.EnrollmentCreatedAsync(enrollment, ct);
        return enrollment;
    }

    // Cap nhat trang thai sinh vien o Student.Service, roi day thong bao
    public async Task<StudentDto> UpdateStudentStatusAsync(int studentId, string? status, CancellationToken ct)
    {
        var student = await students.UpdateStatusAsync(studentId, status ?? "", ct);
        await notifier.StudentStatusChangedAsync(student, ct);
        return student;
    }
    
    // ---- Danh cho GraphQL ----

    // Ghep dang ky hoc voi hoc phan va sinh vien chi bang 2 loi goi theo lo (by-ids), tranh N+1.
    // knownStudent/knownCourse: doi tuong cha da co san, khong can goi lai service.
    public async Task<IReadOnlyList<EnrollmentNode>> GetEnrollmentNodesAsync(
        int? studentId, int? courseId, string? semester, string? status,
        StudentDto? knownStudent, CourseDto? knownCourse, CancellationToken ct)
    {
        var enrollments = await courses.GetEnrollmentsAsync(studentId, courseId, semester, status, ct);
        return await ToNodesAsync(enrollments, knownStudent, knownCourse, ct);
    }

    // Mutation dang ky hoc: tra ve Enrollment day du (kem sinh vien va hoc phan)
    public async Task<EnrollmentNode> EnrollStudentNodeAsync(int studentId, int courseId, CancellationToken ct)
    {
        var enrollment = await EnrollStudentAsync(studentId, courseId, ct);
        var nodes = await ToNodesAsync([enrollment], null, null, ct);
        return nodes[0];
    }

    private async Task<IReadOnlyList<EnrollmentNode>> ToNodesAsync(
        IReadOnlyList<EnrollmentDto> enrollments,
        StudentDto? knownStudent,
        CourseDto? knownCourse,
        CancellationToken ct)
    {
        if (enrollments.Count == 0)
        {
            return [];
        }

        var courseTask = knownCourse is not null
            ? Task.FromResult<IReadOnlyList<CourseDto>>([knownCourse])
            : courses.GetCoursesByIdsAsync(enrollments.Select(e => e.CourseId), ct);

        var studentTask = knownStudent is not null
            ? Task.FromResult<IReadOnlyList<StudentDto>>([knownStudent])
            : students.GetStudentsByIdsAsync(enrollments.Select(e => e.StudentId), ct);

        await Task.WhenAll(courseTask, studentTask);

        var courseMap = (await courseTask).ToDictionary(c => c.Id);
        var studentMap = (await studentTask).ToDictionary(s => s.Id);

        return enrollments
            .Select(e => new EnrollmentNode(
                e.Id, e.StudentId, e.CourseId, e.Semester, e.Status, e.Grade,
                courseMap.GetValueOrDefault(e.CourseId),
                studentMap.GetValueOrDefault(e.StudentId)))
            .ToList();
    }
}