using Grpc.Core;
using Grpc.Net.Client;
using Grpc.Net.Client.Configuration;

namespace GraphQL.Api.Clients;

// Chinh sach gui lai cho client gRPC (giao trinh 8.1.5, 8.2.7): exponential backoff + jitter,
// chi gui lai khi loi tam thoi (Unavailable). Chi liet ke cac thao tac DOC hoac LUY DANG:
// thao tac khong luy dang (Enroll dong bo) cố ý KHONG co o day => ngu nghia at-most-once.
public static class GrpcRetry
{
    public static Action<GrpcChannelOptions> Configure(int maxAttempts, params MethodName[] retryableMethods) =>
        options =>
        {
            if (maxAttempts < 2 || retryableMethods.Length == 0)
            {
                return;
            }

            var methodConfig = new MethodConfig
            {
                RetryPolicy = new RetryPolicy
                {
                    MaxAttempts = maxAttempts,
                    InitialBackoff = TimeSpan.FromMilliseconds(200),
                    MaxBackoff = TimeSpan.FromSeconds(2),
                    BackoffMultiplier = 2,
                    RetryableStatusCodes = { StatusCode.Unavailable }
                }
            };

            foreach (var method in retryableMethods)
            {
                methodConfig.Names.Add(method);
            }

            options.ServiceConfig = new ServiceConfig { MethodConfigs = { methodConfig } };
        };
}