using LearningData.Contracts;
using LearningData.Workers;

var builder = Host.CreateApplicationBuilder(args);

// Worker goi Course.Service bang gRPC; dia chi doc tu cau hinh (bien moi truong Services__CourseGrpcUrl)
builder.Services.AddGrpcClient<CourseService.CourseServiceClient>(options =>
    options.Address = new Uri(builder.Configuration["Services:CourseGrpcUrl"] ?? "http://localhost:6102"));

builder.Services.AddHostedService<EnrollmentWorker>();

await builder.Build().RunAsync();