using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Grpc.Core;
using Grpc.Core.Interceptors;
namespace Stockflow.InventoryService;
public sealed class ServiceKeyInterceptor(IConfiguration config) : Interceptor
{
    public override async Task<TResponse> UnaryServerHandler<TRequest,TResponse>(TRequest request, ServerCallContext context,
        UnaryServerMethod<TRequest,TResponse> continuation)
    {
        var supplied = context.RequestHeaders.GetValue("x-stockflow-key") ?? "";
        var expected = config["InternalServiceKey"]!;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(expected)))
            throw new RpcException(new Status(StatusCode.Unauthenticated, "Service credentials required."));
        using var span = new Activity(context.Method).Start();
        try { return await continuation(request, context); }
        finally
        {
            span.Stop();
            context.ResponseTrailers.Add("sf-trace", span.TraceId.ToHexString());
            context.ResponseTrailers.Add("sf-span", span.SpanId.ToHexString());
            context.ResponseTrailers.Add("sf-ms", span.Duration.TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture));
        }
    }
}
