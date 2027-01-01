using LearningData.Contracts;
using LearningData.Workers;

var builder = Host.CreateApplicationBuilder(args);

// Thoi gian toi da de dich vu don dep khi nhan SIGTERM (mac dinh cung la 30 giay)
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(30));

// Worker goi Course.Service bang gRPC; dia chi doc tu cau hinh (bien moi truong Services__CourseGrpcUrl)
builder.Services.AddGrpcClient<CourseService.CourseServiceClient>(options =>
    options.Address = new Uri(builder.Configuration["Services:CourseGrpcUrl"] ?? "http://localhost:6102"));

builder.Services.AddHostedService<EnrollmentWorker>();

await builder.Build().RunAsync();