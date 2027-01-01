using System.Diagnostics;
using GraphQL.Api.Clients;
using GraphQL.Api.Hubs;
using GraphQL.Api.Models;
using GraphQL.Api.Schema;
using GraphQL.Api.Services;
using LearningData.Contracts;

var builder = WebApplication.CreateBuilder(args);

string GetServiceUrl(string key) =>
    builder.Configuration[key] ?? throw new InvalidOperationException($"Thieu cau hinh {key}");

// Cach gateway goi cac service noi bo: grpc (mac dinh) hoac http. Dia chi doc tu cau hinh;
// trong Docker ghi de bang bien moi truong Services__...
var useGrpc = !string.Equals(
    builder.Configuration["Services:Transport"], "http", StringComparison.OrdinalIgnoreCase);

if (useGrpc)
{
    // Client stub sinh tu student.proto va course.proto (giao trinh 5.2.4)
    builder.Services.AddGrpcClient<StudentService.StudentServiceClient>(options =>
        options.Address = new Uri(GetServiceUrl("Services:StudentGrpcUrl")));
    builder.Services.AddGrpcClient<CourseService.CourseServiceClient>(options =>
        options.Address = new Uri(GetServiceUrl("Services:CourseGrpcUrl")));

    builder.Services.AddScoped<IStudentClient, GrpcStudentClient>();
    builder.Services.AddScoped<ICourseClient, GrpcCourseClient>();
}
else
{
    builder.Services.AddHttpClient<IStudentClient, HttpStudentClient>(client =>
    {
        client.BaseAddress = new Uri(GetServiceUrl("Services:StudentUrl"));
        client.Timeout = TimeSpan.FromSeconds(5);
    });

    builder.Services.AddHttpClient<ICourseClient, HttpCourseClient>(client =>
    {
        client.BaseAddress = new Uri(GetServiceUrl("Services:CourseUrl"));
        client.Timeout = TimeSpan.FromSeconds(5);
    });
}

builder.Services.AddSignalR();
builder.Services.AddSingleton<IEventNotifier, SignalREventNotifier>();
builder.Services.AddScoped<LearningDataService>();

// Hang doi RabbitMQ (giao trinh chuong 6): gateway la producer
builder.Services.AddSingleton<RabbitMqPublisher>();
builder.Services.AddSingleton<EnrollmentRequestStore>();
builder.Services.AddScoped<EnrollmentRequestService>();
builder.Services.AddHostedService<EnrollmentResultSubscriber>();
// GraphQL: schema sinh tu cac lop trong thu muc Schema (implementation-first)
builder.Services
    .AddGraphQLServer()
    .AddQueryType<Query>()
    .AddMutationType<Mutation>()
    .AddTypeExtension<StudentExtensions>()
    .AddTypeExtension<CourseExtensions>()
    // Loi tu service noi bo (ServiceException) thanh loi GraphQL co ma loi ro rang
    .AddErrorFilter(error =>
    {
        if (error.Exception is ServiceException ex)
        {
            return HotChocolate.ErrorBuilder.FromError(error)
                .SetMessage(ex.Message)
                .SetCode(ex.Code)
                .SetExtension("httpStatus", ex.ToHttpStatus())
                .Build();
        }

        return error;
    })
    // Gioi han do sau truy van: chong truy van long vo han
    .AddMaxExecutionDepthRule(8);

var app = builder.Build();

// Logging cho moi request
app.Use(async (context, next) =>
{
    var stopwatch = Stopwatch.StartNew();
    await next();
    stopwatch.Stop();
    app.Logger.LogInformation(
        "{Method} {Path}{Query} -> {StatusCode} ({Elapsed} ms)",
        context.Request.Method,
        context.Request.Path,
        context.Request.QueryString,
        context.Response.StatusCode,
        stopwatch.ElapsedMilliseconds);
});

// Anh xa loi tu service noi bo thanh phan hoi HTTP thong nhat
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (ServiceException ex)
    {
        app.Logger.LogWarning("Loi service: {Code} - {Message}", ex.Code, ex.Message);
        context.Response.StatusCode = ex.ToHttpStatus();
        await context.Response.WriteAsJsonAsync(new ApiError(ex.Code, ex.Message));
    }
});

app.Logger.LogInformation("Gateway goi service noi bo bang: {Transport}", useGrpc ? "gRPC" : "HTTP");

app.MapGet("/", () => Results.Ok(new
{
    service = "GraphQL.Api",
    status = "running",
    transport = useGrpc ? "grpc" : "http"
}));

app.MapGet("/health", () => Results.Ok(new { service = "GraphQL.Api", status = "healthy" }));

// Kenh thoi gian thuc
app.MapHub<LearningHub>("/hubs/learning");

// Diem cuoi GraphQL duy nhat (mo bang trinh duyet de dung Nitro, cong cu thu truy van)
app.MapGraphQL("/graphql");

// ---- Endpoint REST tam de kiem thu logic gop du lieu ----

app.MapGet("/api/students", async (string? status, IStudentClient students, CancellationToken ct) =>
    Results.Ok(await students.GetStudentsAsync(status, ct)));

app.MapGet("/api/courses", async (string? semester, ICourseClient courses, CancellationToken ct) =>
    Results.Ok(await courses.GetCoursesAsync(semester, ct)));

app.MapGet("/api/students/{id:int}/overview", async (
    int id, string? semester, string? status, LearningDataService service, CancellationToken ct) =>
{
    var overview = await service.GetStudentOverviewAsync(id, semester, status, ct);
    return overview is null
        ? Results.NotFound(new ApiError("STUDENT_NOT_FOUND", "Khong tim thay sinh vien."))
        : Results.Ok(overview);
});

app.MapGet("/api/courses/{id:int}/overview", async (
    int id, string? semester, string? status, LearningDataService service, CancellationToken ct) =>
{
    var overview = await service.GetCourseOverviewAsync(id, semester, status, ct);
    return overview is null
        ? Results.NotFound(new ApiError("COURSE_NOT_FOUND", "Khong tim thay hoc phan."))
        : Results.Ok(overview);
});

app.MapPatch("/api/students/{id:int}/status", async (
    int id, UpdateStudentStatusRequest request, LearningDataService service, CancellationToken ct) =>
    Results.Ok(await service.UpdateStudentStatusAsync(id, request.Status, ct)));

app.MapPost("/api/enrollments", async (
    EnrollStudentRequest request, LearningDataService service, CancellationToken ct) =>
{
    var enrollment = await service.EnrollStudentAsync(request.StudentId, request.CourseId, ct);
    return Results.Json(enrollment, statusCode: StatusCodes.Status201Created);
});

// 202 Accepted: he thong da tiep nhan, ket qua cuoi cung chua san sang (giao trinh 6.3.1)
app.MapPost("/api/enrollment-requests", async (
    EnrollStudentRequest request, EnrollmentRequestService service, CancellationToken ct) =>
{
    var accepted = await service.SubmitAsync(request.StudentId, request.CourseId, ct);
    return Results.Accepted(accepted.StatusUrl, accepted);
});

app.MapGet("/api/enrollment-requests/{requestId:guid}", async (
    Guid requestId, EnrollmentRequestService service, CancellationToken ct) =>
{
    var status = await service.GetStatusAsync(requestId, ct);
    return status is null
        ? Results.NotFound(new ApiError("REQUEST_NOT_FOUND", "Khong tim thay yeu cau dang ky."))
        : Results.Ok(status);
});

app.Run();