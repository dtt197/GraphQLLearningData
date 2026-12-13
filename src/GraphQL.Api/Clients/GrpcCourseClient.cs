using System.Net;
using GraphQL.Api.Models;
using LearningData.Contracts;

namespace GraphQL.Api.Clients;

// Cai dat ICourseClient bang gRPC: dung client stub sinh tu course.proto
public sealed class GrpcCourseClient(
    CourseService.CourseServiceClient client,
    IConfiguration configuration,
    ILogger<GrpcCourseClient> logger)
    : GrpcClientBase(logger, "Course.Service", configuration), ICourseClient
{
    public async Task<IReadOnlyList<CourseDto>> GetCoursesAsync(string? semester, CancellationToken ct = default)
    {
        var request = new ListCoursesRequest { Semester = semester?.Trim() ?? "" };
        var reply = await CallAsync(() => client.ListCoursesAsync(request, Options(ct)).ResponseAsync, ct);
        return reply.Courses.Select(ToDto).ToList();
    }

    public async Task<CourseDto?> GetCourseAsync(int id, CancellationToken ct = default)
    {
        try
        {
            var message = await CallAsync(
                () => client.GetCourseAsync(new GetCourseRequest { Id = id }, Options(ct)).ResponseAsync, ct);
            return ToDto(message);
        }
        catch (ServiceException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<CourseDto>> GetCoursesByIdsAsync(
        IEnumerable<int> ids, CancellationToken ct = default)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return [];
        }

        var request = new GetCoursesByIdsRequest();
        request.Ids.AddRange(idList);

        var reply = await CallAsync(() => client.GetCoursesByIdsAsync(request, Options(ct)).ResponseAsync, ct);
        return reply.Courses.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<EnrollmentDto>> GetEnrollmentsAsync(
        int? studentId, int? courseId, string? semester, string? status, CancellationToken ct = default)
    {
        var request = new ListEnrollmentsRequest
        {
            Semester = semester?.Trim() ?? "",
            Status = status?.Trim() ?? ""
        };

        if (studentId is not null)
        {
            request.StudentId = studentId.Value;
        }

        if (courseId is not null)
        {
            request.CourseId = courseId.Value;
        }

        var reply = await CallAsync(() => client.ListEnrollmentsAsync(request, Options(ct)).ResponseAsync, ct);
        return reply.Enrollments.Select(ToDto).ToList();
    }

    public async Task<EnrollmentDto> EnrollAsync(int studentId, int courseId, CancellationToken ct = default)
    {
        var request = new EnrollRequest { StudentId = studentId, CourseId = courseId };
        var message = await CallAsync(() => client.EnrollAsync(request, Options(ct)).ResponseAsync, ct);
        return ToDto(message);
    }

    private static CourseDto ToDto(CourseMessage m) => new(m.Id, m.Code, m.Name, m.Credits, m.Semester);

    private static EnrollmentDto ToDto(EnrollmentMessage m) =>
        new(m.Id, m.StudentId, m.CourseId, m.Semester, m.Status, m.HasGrade ? (double?)m.Grade : null);
}