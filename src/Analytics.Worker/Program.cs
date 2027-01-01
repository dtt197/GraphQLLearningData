using LearningData.Workers;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddHostedService<AnalyticsWorker>();

await builder.Build().RunAsync();