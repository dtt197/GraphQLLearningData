using HotChocolate;

namespace GraphQL.Api.Models;

// Trang thai mot yeu cau dang ky hoc bat dong bo: Processing | Completed | Failed.
// Cung la kieu EnrollmentRequest trong GraphQL.
[GraphQLName("EnrollmentRequest")]
public sealed record EnrollmentRequestStatus(
    Guid RequestId,
    int StudentId,
    int CourseId,
    string Status,
    string StatusUrl,
    string? Message = null);