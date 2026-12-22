using System.Net;
using GraphQL.Api.Models;
using LearningData.Contracts;

namespace GraphQL.Api.Clients;

// Cai dat IStudentClient bang gRPC: dung client stub sinh tu student.proto
public sealed class GrpcStudentClient(
    StudentService.StudentServiceClient client,
    IConfiguration configuration,
    ILogger<GrpcStudentClient> logger)
    : GrpcClientBase(logger, "Student.Service", configuration), IStudentClient
{
    public async Task<IReadOnlyList<StudentDto>> GetStudentsAsync(string? status, CancellationToken ct = default)
    {
        var request = new ListStudentsRequest { Status = status?.Trim() ?? "" };
        var reply = await CallAsync(() => client.ListStudentsAsync(request, Options(ct)).ResponseAsync, ct);
        return reply.Students.Select(ToDto).ToList();
    }

    public async Task<StudentDto?> GetStudentAsync(int id, CancellationToken ct = default)
    {
        try
        {
            var message = await CallAsync(
                () => client.GetStudentAsync(new GetStudentRequest { Id = id }, Options(ct)).ResponseAsync, ct);
            return ToDto(message);
        }
        catch (ServiceException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<StudentDto>> GetStudentsByIdsAsync(
        IEnumerable<int> ids, CancellationToken ct = default)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return [];
        }

        var request = new GetStudentsByIdsRequest();
        request.Ids.AddRange(idList);

        var reply = await CallAsync(() => client.GetStudentsByIdsAsync(request, Options(ct)).ResponseAsync, ct);
        return reply.Students.Select(ToDto).ToList();
    }

    public async Task<StudentDto> UpdateStatusAsync(int id, string status, CancellationToken ct = default)
    {
        var request = new SetStudentStatusRequest { Id = id, Status = status };
        var message = await CallAsync(() => client.SetStudentStatusAsync(request, Options(ct)).ResponseAsync, ct);
        return ToDto(message);
    }

    private static StudentDto ToDto(StudentMessage m) => new(m.Id, m.Code, m.FullName, m.Email, m.Status);
}