using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.Extensions.Logging.Abstractions;
using Stockflow.Orders;

var clock = new TestClock();
var circuit = new InventoryCircuitBreaker(clock, NullLogger<InventoryCircuitBreaker>.Instance);
var calls = 0;

// The fake transport gives us precise control over completion order and cancellation.
Task<string> Send(Task<string> result)
{
    return circuit.AsyncUnaryCall<string, string>("", default(ClientInterceptorContext<string, string>), (_, _) =>
    {
        Interlocked.Increment(ref calls);
        return new(result, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });
    }).ResponseAsync;
}

async Task ExpectError(StatusCode code)
{
    try
    {
        await Send(Task.FromException<string>(new RpcException(new Status(code, "test"))));
        throw new Exception("Expected an RPC failure.");
    }
    catch (RpcException ex) when (ex.StatusCode == code) { }
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS: " + message);
}

await ExpectError(StatusCode.Unavailable);
await ExpectError(StatusCode.DeadlineExceeded);
await ExpectError(StatusCode.NotFound);
Check(circuit.Snapshot().ConsecutiveFailures == 0, "A business response resets consecutive network errors");
var old = new TaskCompletionSource<string>();
var delayed = Send(old.Task);
await ExpectError(StatusCode.Unavailable);
await ExpectError(StatusCode.Cancelled);
await ExpectError(StatusCode.DeadlineExceeded);
await ExpectError(StatusCode.Unavailable);
old.SetResult("late response");
await delayed;
Check(circuit.Snapshot().State == "Open" && !circuit.CanAttempt, "Cancellation is neutral and late success cannot close an open circuit");

clock.Advance(4);
var before = calls;
await ExpectError(StatusCode.Unavailable);
Check(calls == before && circuit.Snapshot().RetryAfterSeconds == 1, "Open circuit blocks transport without extending cooldown");
clock.Advance(1);
await ExpectError(StatusCode.DeadlineExceeded);
Check(circuit.Snapshot().RetryAfterSeconds == 5, "Failed probe reopens for the full cooldown");
clock.Advance(5);
await ExpectError(StatusCode.Cancelled);
Check(circuit.CanAttempt && circuit.Snapshot().State == "HalfOpen", "Cancelled probe releases its slot");

var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
before = calls;
var attempts = Enumerable.Range(0, 24).Select(_ => Task.Run<Task<string>?>(() =>
{
    try { return (Task<string>?)Send(pending.Task); }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.Unavailable) { return null; }
})).ToArray();
var results = await Task.WhenAll(attempts);
Check(calls == before + 1 && results.Count(r => r != null) == 1 && !circuit.CanAttempt, "Only one simultaneous probe reaches Inventory");
pending.SetResult("ok");
await results.Single(r => r != null)!;
Check(circuit.Snapshot() is { State: "Closed", ConsecutiveFailures: 0, BlockedCalls: 24 }, "Successful probe resumes traffic");
Console.WriteLine("ALL CIRCUIT BREAKER CHECKS PASSED");

sealed class TestClock : TimeProvider
{
    private long ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => ticks;
    public void Advance(int seconds) => ticks += TimeSpan.FromSeconds(seconds).Ticks;
}
