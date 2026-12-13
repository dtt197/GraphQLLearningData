using Grpc.Core;
using LearningData.Contracts;
using Microsoft.EntityFrameworkCore;

namespace LearningData.Services;

// Trien khai hop dong student.proto: ke thua lop co so duoc sinh tu .proto (giao trinh 5.2.3)
public sealed class StudentGrpcService(StudentDbContext db) : StudentService.StudentServiceBase
{
    private static readonly string[] ValidStatuses = ["active", "suspended", "graduated"];

    public override async Task<ListStudentsReply> ListStudents(ListStudentsRequest request, ServerCallContext context)
    {
        var query = db.Students.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim().ToLowerInvariant();
            query = query.Where(s => s.Status == status);
        }

        var students = await query.OrderBy(s => s.Id).ToListAsync(context.CancellationToken);

        var reply = new ListStudentsReply();
        reply.Students.AddRange(students.Select(ToMessage));
        return reply;
    }

    public override async Task<StudentMessage> GetStudent(GetStudentRequest request, ServerCallContext context)
    {
        var id = request.Id;
        var student = await db.Students.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id, context.CancellationToken)
            ?? throw Error(StatusCode.NotFound, "STUDENT_NOT_FOUND", "Khong tim thay sinh vien.");

        return ToMessage(student);
    }

    public override async Task<ListStudentsReply> GetStudentsByIds(
        GetStudentsByIdsRequest request, ServerCallContext context)
    {
        var wanted = request.Ids.Distinct().ToList();
        var students = await db.Students.AsNoTracking()
            .Where(s => wanted.Contains(s.Id))
            .OrderBy(s => s.Id)
            .ToListAsync(context.CancellationToken);

        var reply = new ListStudentsReply();
        reply.Students.AddRange(students.Select(ToMessage));
        return reply;
    }

    public override async Task<StudentMessage> SetStudentStatus(
        SetStudentStatusRequest request, ServerCallContext context)
    {
        var status = request.Status.Trim().ToLowerInvariant();
        if (!ValidStatuses.Contains(status))
        {
            throw Error(StatusCode.InvalidArgument, "INVALID_STATUS",
                "Trang thai phai la active, suspended hoac graduated.");
        }

        var id = request.Id;
        var student = await db.Students.FirstOrDefaultAsync(s => s.Id == id, context.CancellationToken)
            ?? throw Error(StatusCode.NotFound, "STUDENT_NOT_FOUND", "Khong tim thay sinh vien.");

        student.Status = status;
        await db.SaveChangesAsync(context.CancellationToken);
        return ToMessage(student);
    }

    private static StudentMessage ToMessage(Student s) => new()
    {
        Id = s.Id,
        Code = s.Code,
        FullName = s.FullName,
        Email = s.Email,
        Status = s.Status
    };

    // Ma loi nghiep vu (STUDENT_NOT_FOUND...) di kem trong metadata "error-code" de gateway khoi phuc lai
    private static RpcException Error(StatusCode statusCode, string errorCode, string message) =>
        new(new Status(statusCode, message), new Metadata { { "error-code", errorCode } });
}