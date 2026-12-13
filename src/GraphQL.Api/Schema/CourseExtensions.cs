using GraphQL.Api.Models;
using GraphQL.Api.Services;
using HotChocolate;
using HotChocolate.Types;

namespace GraphQL.Api.Schema;

// Them truong "enrollments" vao kieu Course: Course -> Enrollment -> Student
[ExtendObjectType(typeof(CourseDto))]
public sealed class CourseExtensions
{
    public Task<IReadOnlyList<EnrollmentNode>> GetEnrollments(
        [Parent] CourseDto course,
        string? semester,
        string? status,
        LearningDataService service,
        CancellationToken ct)
        => service.GetEnrollmentNodesAsync(null, course.Id, semester, status, null, course, ct);
}