using GraphQL.Api.Models;
using GraphQL.Api.Services;
using HotChocolate;
using HotChocolate.Types;

namespace GraphQL.Api.Schema;

// Them truong "enrollments" vao kieu Student: truy van long nhau Student -> Enrollment -> Course
[ExtendObjectType(typeof(StudentDto))]
public sealed class StudentExtensions
{
    public Task<IReadOnlyList<EnrollmentNode>> GetEnrollments(
        [Parent] StudentDto student,
        string? semester,
        string? status,
        LearningDataService service,
        CancellationToken ct)
        => service.GetEnrollmentNodesAsync(student.Id, null, semester, status, student, null, ct);
}