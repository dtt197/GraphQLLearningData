using System.Net;
using Grpc.Core;

namespace GraphQL.Api.Clients;

// Lop co so cho client gRPC: deadline mac dinh cho moi loi goi, huy theo CancellationToken,
// va anh xa StatusCode cua gRPC thanh ServiceException (giao trinh 5.2.5)
public abstract class GrpcClientBase
{
    private readonly ILogger _logger;
    private readonly string _serviceName;
    private readonly TimeSpan _deadline;

    protected GrpcClientBase(ILogger logger, string serviceName, IConfiguration configuration)
    {
        _logger = logger;
        _serviceName = serviceName;
        _deadline = TimeSpan.FromSeconds(configuration.GetValue("Services:GrpcDeadlineSeconds", 5.0));
    }

    // Moi loi goi gRPC deu co deadline; token huy duoc truyen tu tang tren
    protected CallOptions Options(CancellationToken ct) =>
        new(deadline: DateTime.UtcNow.Add(_deadline), cancellationToken: ct);

    protected async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        try
        {
            return await call();
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (RpcException ex)
        {
            throw ToServiceException(ex);
        }
    }

    private ServiceException ToServiceException(RpcException ex)
    {
        _logger.LogWarning("{Service} tra ve gRPC {StatusCode}: {Detail}",
            _serviceName, ex.StatusCode, ex.Status.Detail);

        // Ma loi nghiep vu duoc server gui trong metadata "error-code"
        var errorCode = ex.Trailers.GetValue("error-code");

        return ex.StatusCode switch
        {
            StatusCode.Unavailable => new ServiceException(
                "SERVICE_UNAVAILABLE", $"Khong ket noi duoc {_serviceName}.", HttpStatusCode.ServiceUnavailable, ex),
            StatusCode.DeadlineExceeded => new ServiceException(
                "SERVICE_TIMEOUT", $"{_serviceName} phan hoi qua cham.", HttpStatusCode.GatewayTimeout, ex),
            StatusCode.NotFound => new ServiceException(
                errorCode ?? "NOT_FOUND", ex.Status.Detail, HttpStatusCode.NotFound, ex),
            StatusCode.InvalidArgument => new ServiceException(
                errorCode ?? "INVALID_ARGUMENT", ex.Status.Detail, HttpStatusCode.BadRequest, ex),
            StatusCode.AlreadyExists => new ServiceException(
                errorCode ?? "ALREADY_EXISTS", ex.Status.Detail, HttpStatusCode.Conflict, ex),
            _ => new ServiceException(
                errorCode ?? "DOWNSTREAM_ERROR",
                $"{_serviceName} tra ve loi gRPC {ex.StatusCode}.",
                HttpStatusCode.BadGateway, ex)
        };
    }
}