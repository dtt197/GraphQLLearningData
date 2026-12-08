using GraphQL.Api.Models;
using HotChocolate;

namespace GraphQL.Api.Schema;

// Kieu "Enrollment" cua GraphQL: gom dang ky hoc (Course.Service) voi sinh vien (Student.Service) va hoc phan
[GraphQLName("Enrollment")]
public sealed record EnrollmentNode(
    int Id,
    int StudentId,
    int CourseId,
    string Semester,
    string Status,
    double? Grade,
    CourseDto? Course,
    StudentDto? Student);