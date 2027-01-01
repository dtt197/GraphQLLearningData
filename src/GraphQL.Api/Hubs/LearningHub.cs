using Microsoft.AspNetCore.SignalR;

namespace GraphQL.Api.Hubs;

// Hub: client goi cac phuong thuc Watch/Unwatch de vao/ra nhom nhan thong bao
public sealed class LearningHub(ILogger<LearningHub> logger) : Hub
{
    public async Task WatchStudent(int studentId)
    {
        EnsureValidId(studentId);
        await Groups.AddToGroupAsync(Context.ConnectionId, LearningGroups.ForStudent(studentId));
        logger.LogInformation("Ket noi {ConnectionId} theo doi sinh vien {StudentId}", Context.ConnectionId, studentId);
    }

    public async Task UnwatchStudent(int studentId)
    {
        EnsureValidId(studentId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, LearningGroups.ForStudent(studentId));
    }

    public async Task WatchCourse(int courseId)
    {
        EnsureValidId(courseId);
        await Groups.AddToGroupAsync(Context.ConnectionId, LearningGroups.ForCourse(courseId));
        logger.LogInformation("Ket noi {ConnectionId} theo doi hoc phan {CourseId}", Context.ConnectionId, courseId);
    }

    public async Task UnwatchCourse(int courseId)
    {
        EnsureValidId(courseId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, LearningGroups.ForCourse(courseId));
    }

    // Theo doi ket qua cua MOT yeu cau dang ky bat dong bo
    public async Task WatchEnrollmentRequest(string requestId)
    {
        var id = ParseRequestId(requestId);
        await Groups.AddToGroupAsync(Context.ConnectionId, LearningGroups.ForRequest(id));
        logger.LogInformation("Ket noi {ConnectionId} theo doi yeu cau {RequestId}", Context.ConnectionId, id);
    }

    public async Task UnwatchEnrollmentRequest(string requestId)
    {
        var id = ParseRequestId(requestId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, LearningGroups.ForRequest(id));
    }

    public override Task OnConnectedAsync()
    {
        logger.LogInformation("SignalR: {ConnectionId} da ket noi", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        logger.LogInformation("SignalR: {ConnectionId} da ngat ket noi", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    // HubException: thong diep loi duoc gui ve client
    private static void EnsureValidId(int id)
    {
        if (id <= 0)
        {
            throw new HubException("Ma phai lon hon 0.");
        }
    }

    private static Guid ParseRequestId(string requestId) =>
        Guid.TryParse(requestId, out var id) ? id : throw new HubException("Ma yeu cau khong hop le.");
}

// Ten nhom theo mau trong giao trinh (submission:{id})
public static class LearningGroups
{
    public static string ForStudent(int studentId) => $"student:{studentId}";

    public static string ForCourse(int courseId) => $"course:{courseId}";

    public static string ForRequest(Guid requestId) => $"request:{requestId}";
}