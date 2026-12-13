using Grpc.Core;
using LearningData.Contracts;
using Microsoft.EntityFrameworkCore;

namespace LearningData.Services;

// Trien khai hop dong course.proto
public sealed class CourseGrpcService(CourseDbContext db) : CourseService.CourseServiceBase
{
    public override async Task<ListCoursesReply> ListCourses(ListCoursesRequest request, ServerCallContext context)
    {
        var query = db.Courses.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.Semester))
        {
            var semester = request.Semester.Trim();
            query = query.Where(c => c.Semester == semester);
        }

        var courses = await query.OrderBy(c => c.Id).ToListAsync(context.CancellationToken);

        var reply = new ListCoursesReply();
        reply.Courses.AddRange(courses.Select(ToCourseMessage));
        return reply;
    }

    public override async Task<CourseMessage> GetCourse(GetCourseRequest request, ServerCallContext context)
    {
        var id = request.Id;
        var course = await db.Courses.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id, context.CancellationToken)
            ?? throw Error(StatusCode.NotFound, "COURSE_NOT_FOUND", "Khong tim thay hoc phan.");

        return ToCourseMessage(course);
    }

    public override async Task<ListCoursesReply> GetCoursesByIds(
        GetCoursesByIdsRequest request, ServerCallContext context)
    {
        var wanted = request.Ids.Distinct().ToList();
        var courses = await db.Courses.AsNoTracking()
            .Where(c => wanted.Contains(c.Id))
            .OrderBy(c => c.Id)
            .ToListAsync(context.CancellationToken);

        var reply = new ListCoursesReply();
        reply.Courses.AddRange(courses.Select(ToCourseMessage));
        return reply;
    }

    public override async Task<ListEnrollmentsReply> ListEnrollments(
        ListEnrollmentsRequest request, ServerCallContext context)
    {
        var query = db.Enrollments.AsNoTracking().AsQueryable();

        if (request.HasStudentId)
        {
            var studentId = request.StudentId;
            query = query.Where(e => e.StudentId == studentId);
        }

        if (request.HasCourseId)
        {
            var courseId = request.CourseId;
            query = query.Where(e => e.CourseId == courseId);
        }

        if (!string.IsNullOrWhiteSpace(request.Semester))
        {
            var semester = request.Semester.Trim();
            query = query.Where(e => e.Semester == semester);
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim().ToLowerInvariant();
            query = query.Where(e => e.Status == status);
        }

        var enrollments = await query.OrderBy(e => e.Id).ToListAsync(context.CancellationToken);

        var reply = new ListEnrollmentsReply();
        reply.Enrollments.AddRange(enrollments.Select(ToEnrollmentMessage));
        return reply;
    }

    public override async Task<EnrollmentMessage> Enroll(EnrollRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;

        if (request.StudentId <= 0 || request.CourseId <= 0)
        {
            throw Error(StatusCode.InvalidArgument, "INVALID_ENROLLMENT", "studentId va courseId phai lon hon 0.");
        }

        var courseId = request.CourseId;
        var studentId = request.StudentId;

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId, ct)
            ?? throw Error(StatusCode.NotFound, "COURSE_NOT_FOUND", "Khong tim thay hoc phan.");

        var alreadyEnrolled = await db.Enrollments.AnyAsync(e =>
            e.StudentId == studentId && e.CourseId == courseId && e.Status != "dropped", ct);
        if (alreadyEnrolled)
        {
            throw Error(StatusCode.AlreadyExists, "ALREADY_ENROLLED", "Sinh vien da dang ky hoc phan nay.");
        }

        var enrollment = new Enrollment
        {
            StudentId = studentId,
            CourseId = courseId,
            Semester = course.Semester,
            Status = "enrolled"
        };
        db.Enrollments.Add(enrollment);
        await db.SaveChangesAsync(ct);

        return ToEnrollmentMessage(enrollment);
    }

    private static CourseMessage ToCourseMessage(Course c) => new()
    {
        Id = c.Id,
        Code = c.Code,
        Name = c.Name,
        Credits = c.Credits,
        Semester = c.Semester
    };

    private static EnrollmentMessage ToEnrollmentMessage(Enrollment e)
    {
        var message = new EnrollmentMessage
        {
            Id = e.Id,
            StudentId = e.StudentId,
            CourseId = e.CourseId,
            Semester = e.Semester,
            Status = e.Status
        };

        if (e.Grade is not null)
        {
            message.Grade = e.Grade.Value;
        }

        return message;
    }

    private static RpcException Error(StatusCode statusCode, string errorCode, string message) =>
        new(new Status(statusCode, message), new Metadata { { "error-code", errorCode } });
}