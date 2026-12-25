using System.Diagnostics;
using System.Globalization;
using Grpc.Core;
using Grpc.Core.Interceptors;

namespace Stockflow.Orders;

public sealed record TraceSample(long CreatedAt, string TraceId, string SpanId, string? OrderId,
    string Operation, string Outcome, double DurationMs, string? InventorySpan, double? InventoryMs);

// Bounded process-local diagnostics. Never retain request bodies, raw URLs, headers or customer data.
public sealed class Telemetry : Interceptor
{
    private readonly Queue<TraceSample> samples = new();
    private const int Capacity = 2000;

    private void Record(Activity activity, string operation, string outcome, Metadata? trailers = null)
    {
        var id = activity.TraceId.ToHexString();
        var sameTrace = trailers?.GetValue("sf-trace") == id;
        var duration = sameTrace && double.TryParse(trailers?.GetValue("sf-ms"), CultureInfo.InvariantCulture,
            out var ms) ? ms : (double?)null;
        var sample = new TraceSample(new DateTimeOffset(activity.StartTimeUtc).ToUnixTimeMilliseconds(),
            id, activity.SpanId.ToHexString(), activity.GetTagItem("order.id") as string, operation,
            outcome, Math.Round(activity.Duration.TotalMilliseconds, 3),
            sameTrace ? trailers?.GetValue("sf-span") : null, duration);
        lock (samples)
        {
            if (samples.Count == Capacity) samples.Dequeue();
            samples.Enqueue(sample);
        }
    }

    public async Task Track(HttpContext ctx, RequestDelegate next)
    {
        var route = (ctx.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        if (route == null || route.StartsWith("/auth") || route.StartsWith("/system/"))
        {
            await next(ctx);
            return;
        }
        var operation = ctx.Request.Method + " " + route;
        using var span = new Activity(operation).Start();
        if (Guid.TryParse(ctx.Request.RouteValues["id"]?.ToString(), out var id) && route.StartsWith("/orders/"))
            span.SetTag("order.id", id.ToString());
        ctx.Response.Headers["X-Trace-Id"] = span.TraceId.ToHexString();
        var outcome = "500";
        try
        {
            await next(ctx);
            outcome = ctx.Response.StatusCode.ToString(CultureInfo.InvariantCulture);
        }
        finally { span.Stop(); Record(span, operation, outcome); }
    }

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest,TResponse>(TRequest request,
        ClientInterceptorContext<TRequest,TResponse> context, AsyncUnaryCallContinuation<TRequest,TResponse> continuation)
    {
        var method = context.Method.Name;
        var span = new Activity(method).SetTag("order.id", Activity.Current?.GetTagItem("order.id")).Start();
        AsyncUnaryCall<TResponse> call;
        try { call = continuation(request, context); }
        catch (Exception ex)
        {
            span.Stop();
            Record(span, method, ex is RpcException rpc ? rpc.StatusCode.ToString() : "Interrupted");
            throw;
        }
        // Restore the caller's activity while the RPC completes in its own execution context.
        var observed = Observe();
        Activity.Current = span.Parent;
        return new(observed, call.ResponseHeadersAsync, call.GetStatus, call.GetTrailers, call.Dispose);

        async Task<TResponse> Observe()
        {
            var outcome = "Interrupted";
            Metadata? trailers = null;
            try
            {
                var response = await call.ResponseAsync.ConfigureAwait(false);
                outcome = "OK";
                trailers = call.GetTrailers();
                return response;
            }
            catch (RpcException ex)
            {
                outcome = ex.StatusCode.ToString();
                trailers = ex.Trailers;
                throw;
            }
            finally { span.Stop(); Record(span, method, outcome, trailers); }
        }
    }

    public object Read()
    {
        TraceSample[] rows;
        lock (samples) rows = samples.Reverse().ToArray();
        var rpc = rows.Where(r => !r.Operation.Contains(' ')).ToArray();
        var sorted = rpc.Select(r => r.DurationMs).Order().ToArray();
        var failures = rpc.Count(r => r.Outcome != "OK");
        var trend = rpc.GroupBy(r => r.CreatedAt / 60000).OrderBy(g => g.Key).TakeLast(15)
            .Select(g => new { CreatedAt = g.Key * 60000, Calls = g.Count(), Errors = g.Count(r => r.Outcome != "OK"),
                MeanMs = Math.Round(g.Average(r => r.DurationMs), 2) });
        return new { Capacity, Calls = rpc.Length, Failures = failures,
            P95Ms = sorted.Length == 0 ? (double?)null : sorted[(int)Math.Ceiling(.95 * sorted.Length)-1],
            Trend = trend, Rows = rows };
    }
}
