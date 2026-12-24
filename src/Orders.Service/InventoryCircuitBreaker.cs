using Grpc.Core;
using Grpc.Core.Interceptors;

namespace Stockflow.Orders;

public sealed record CircuitStatus(string State, int ConsecutiveFailures, int FailureThreshold,
    int RetryAfterSeconds, long BlockedCalls);

// One circuit per Orders process, shared by REST, health checks and the recovery worker.
public sealed class InventoryCircuitBreaker(TimeProvider clock, ILogger<InventoryCircuitBreaker> log) : Interceptor
{
    private const int Threshold = 3;
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(5);
    private readonly object gate = new();
    private int failures;
    private long generation, openedAt, blocked;
    private bool probing;

    private TimeSpan Remaining => Cooldown - clock.GetElapsedTime(openedAt);
    private bool Blocked => probing || (failures >= Threshold && Remaining > TimeSpan.Zero);

    public bool CanAttempt { get { lock (gate) return !Blocked; } }

    public CircuitStatus Snapshot()
    {
        lock (gate)
        {
            var remaining = failures < Threshold ? 0 : Math.Max(0, (int)Math.Ceiling(Remaining.TotalSeconds));
            var state = failures < Threshold ? "Closed" : remaining > 0 ? "Open" : "HalfOpen";
            return new(state, failures, Threshold, remaining, blocked);
        }
    }

    private long Enter()
    {
        lock (gate)
        {
            if (Blocked)
            {
                blocked++;
                throw new RpcException(new Status(StatusCode.Unavailable, "Tạm ngắt kết nối tới kho."));
            }
            if (failures >= Threshold)
            {
                probing = true;
                log.LogInformation("Inventory circuit HalfOpen. Sending one probe.");
            }
            return generation;
        }
    }

    private void Finish(long ticket, Exception? error, CancellationToken ct)
    {
        lock (gate)
        {
            // An older request may finish after the circuit opens or even after recovery.
            if (ticket != generation) return;
            var wasProbe = probing;
            probing = false;
            // Local errors and cancellation are inconclusive. Release the probe slot.
            if (error is not null && (ct.IsCancellationRequested || error is not RpcException rpc
                || rpc.StatusCode == StatusCode.Cancelled)) return;
            if (error is RpcException { StatusCode: StatusCode.Unavailable or StatusCode.DeadlineExceeded })
            {
                if (++failures >= Threshold)
                {
                    openedAt = clock.GetTimestamp();
                    generation++;
                    log.LogWarning("Inventory circuit Open for {Seconds}s after {Failures} failures.", Cooldown.TotalSeconds, failures);
                }
                return;
            }
            // Business errors also mean the remote service responded.
            failures = 0;
            if (wasProbe) log.LogInformation("Inventory circuit Closed. Connection restored.");
        }
    }

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(TRequest request,
        ClientInterceptorContext<TRequest, TResponse> context, AsyncUnaryCallContinuation<TRequest, TResponse> continuation)
    {
        var ct = context.Options.CancellationToken;
        ct.ThrowIfCancellationRequested();
        var ticket = Enter();
        AsyncUnaryCall<TResponse> call;
        try { call = continuation(request, context); }
        catch (Exception error) { Finish(ticket, error, ct); throw; }

        async Task<TResponse> Observe()
        {
            TResponse response;
            try { response = await call.ResponseAsync.ConfigureAwait(false); }
            catch (Exception error) { Finish(ticket, error, ct); throw; }
            Finish(ticket, null, ct);
            return response;
        }

        return new(Observe(), call.ResponseHeadersAsync, call.GetStatus, call.GetTrailers, call.Dispose);
    }
}
