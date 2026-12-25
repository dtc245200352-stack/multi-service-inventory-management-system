using Grpc.Core;
using Stockflow.Contracts;
using System.Diagnostics;
using System.Security.Claims;

namespace Stockflow.Orders;

public sealed record EntryInput(string? Kind, string? Name, string? Contact, string? Address);
public sealed record SettingsInput(string? Name, int Low, int High);
public sealed record CancelInput(string? Reason);
public sealed record DocumentInput(string? Id, string? Kind, string? SupplierId, string? Reason, List<LineInput>? Lines);
public sealed record LineInput(string? ProductId, int Quantity, long UnitCost, long Version);

public static class OperationsApi
{
    private static DateTime Deadline => DateTime.UtcNow.AddSeconds(4);
    private static Actor Who(HttpContext ctx) => new() { Id = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!, Name = ctx.User.Identity!.Name! };
    private static object Entry(DirectoryEntry e) => new { e.Id, e.Kind, e.Name, e.Contact, e.Address };

    public static void MapOperations(this WebApplication app)
    {
        app.MapGet("/directory", async (HttpContext ctx, Inventory.InventoryClient inventory, CancellationToken ct) =>
        {
            var data = await inventory.GetDirectoryAsync(new(), deadline: Deadline, cancellationToken: ct);
            return new { Entries = data.Entries.Where(e => e.Kind == "category" || !ctx.User.IsInRole("Sales")).Select(Entry),
                Settings = new { data.Settings.Name, data.Settings.Low, data.Settings.High } };
        });
        async Task<IResult> SaveEntry(Guid? id, EntryInput input, HttpContext ctx, Inventory.InventoryClient inventory, CancellationToken ct)
        {
            var saved = await inventory.SaveEntryAsync(new() { Id = id?.ToString() ?? "", Kind = input.Kind ?? "", Name = input.Name ?? "",
                Contact = input.Contact?.Trim() ?? "", Address = input.Address?.Trim() ?? "", Actor = Who(ctx) }, deadline: Deadline, cancellationToken: ct);
            return Results.Ok(Entry(saved));
        }
        app.MapPost("/directory", (EntryInput input, HttpContext c, Inventory.InventoryClient i, CancellationToken ct) => SaveEntry(null,input,c,i,ct)).RequireAuthorization("Stock");
        app.MapPatch("/directory/{id:guid}", SaveEntry).RequireAuthorization("Stock");
        app.MapPatch("/settings", async (SettingsInput input, HttpContext c, Inventory.InventoryClient i, CancellationToken ct) =>
        {
            var data = await i.SaveSettingsAsync(new() { Name = input.Name ?? "", Low = input.Low, High = input.High, Actor = Who(c) },
                deadline: Deadline, cancellationToken: ct);
            return new { data.Name, data.Low, data.High };
        }).RequireAuthorization("AdminOnly");
        app.MapGet("/products/{id:guid}/image", async (Guid id, Inventory.InventoryClient i, CancellationToken ct) =>
        {
            var result = await i.ReadImageAsync(new() { Id = id.ToString() }, deadline: Deadline, cancellationToken: ct);
            if (result.Data == "") return Results.NotFound();
            return Results.File(Convert.FromBase64String(result.Data.Split(',')[1]), "image/jpeg");
        });
        app.MapPost("/warehouse/documents", async (DocumentInput input, HttpContext ctx, Inventory.InventoryClient inventory, CancellationToken ct) =>
        {
            if (input.Lines == null || input.Lines.Any(l => l == null)) throw new BusinessError(400, "Cần nhập các dòng sản phẩm.");
            var request = new StockDocument { Id = input.Id ?? "", Kind = input.Kind ?? "", SupplierId = input.SupplierId ?? "",
                Reason = input.Reason ?? "", Actor = Who(ctx) };
            request.Lines.AddRange(input.Lines.Select(l => new DocumentLine { ProductId = l.ProductId ?? "", Quantity = l.Quantity,
                UnitCost = l.UnitCost, Version = l.Version }));
            var saved = await inventory.PostDocumentAsync(request, deadline: Deadline, cancellationToken: ct);
            return new { saved.Id, saved.Replayed };
        }).RequireAuthorization("Stock");
        app.MapGet("/warehouse/ledger", async (long? from, long? until, int? page, Inventory.InventoryClient i, CancellationToken ct) =>
        {
            var data = await i.GetLedgerAsync(new() { FromMs = from ?? 0, UntilMs = until ?? long.MaxValue, Page = page ?? 1 },
                deadline: Deadline, cancellationToken: ct);
            return data.Items.Select(m => new { m.ProductId, m.Sku, m.Name, m.Delta, m.OrderId, m.Reason, m.Actor, m.CreatedAt,
                m.DocumentId, m.Kind, m.Supplier, m.UnitCost, m.Before, m.After, m.SupplierId });
        }).RequireAuthorization("Stock");
        app.MapPost("/orders/{id:guid}/cancel", async (Guid id, CancelInput input, HttpContext c, OrderStore store, OrderProcessor processor, CancellationToken ct) =>
        {
            var key = id.ToString();
            store.RequestReturn(key, Who(c), input.Reason?.Trim() ?? "");
            await processor.Refund(key, ct);
            var order = store.Get(key)!;
            return Results.Json(order, statusCode: order.Status == "Cancelled" ? 200 : 202);
        }).RequireAuthorization("Sales");
        app.MapGet("/orders/period", (OrderStore store, long? from, long? until) =>
            store.Period(from ?? 0, until ?? long.MaxValue).Select(o => new { o.Id, o.CreatedAt, o.CustomerName, o.Status, o.TotalVnd }));
        app.MapGet("/customers", (OrderStore store) => store.Customers()).RequireAuthorization("Sales");
        app.MapGet("/customers/{id:guid}/orders", (Guid id, OrderStore store) => store.Period(0, long.MaxValue, id.ToString())).RequireAuthorization("Sales");
        app.MapPost("/customers", (CustomerInput input, OrderStore s, HttpContext c) => s.SaveCustomer(null, input, Who(c).Name)).RequireAuthorization("Sales");
        app.MapPatch("/customers/{id:guid}", (Guid id, CustomerInput input, OrderStore s, HttpContext c) => s.SaveCustomer(id, input, Who(c).Name)).RequireAuthorization("Sales");
        app.MapGet("/staff", (AuthStore s) => s.Staff()).RequireAuthorization("AdminOnly");
        app.MapPost("/staff", (StaffInput input, AuthStore s, HttpContext c) => s.SaveStaff(null, input, Who(c))).RequireAuthorization("AdminOnly");
        app.MapPatch("/staff/{id:guid}", (Guid id, StaffInput input, AuthStore s, HttpContext c) => s.SaveStaff(id, input, Who(c))).RequireAuthorization("AdminOnly");
        app.MapGet("/activity", async (OrderStore s, Inventory.InventoryClient i, CancellationToken ct) =>
        {
            var rows = s.ActivityRows(); bool available = true;
            try
            {
                var log = await i.GetInventoryLogAsync(new(), deadline: Deadline, cancellationToken: ct);
                rows.AddRange(log.Items.Select(a => new ActivityRow(a.CreatedAt, a.Actor, a.Description)));
            }
            catch (RpcException) when (!ct.IsCancellationRequested) { available = false; }
            return new { InventoryAvailable = available, Items = rows.OrderByDescending(x => x.CreatedAt).Take(250) };
        }).RequireAuthorization("AdminOnly");
        var system = app.MapGroup("/system").RequireAuthorization("AdminOnly");
        system.MapGet("/recovery", (OrderStore store) => store.Waiting());
        system.MapPost("/recovery/{id:guid}/retry", (Guid id, OrderStore store, HttpContext ctx) =>
        {
            store.ScheduleRetry(id.ToString(), Who(ctx).Name);
            return Results.Json(new { Scheduled = true }, statusCode: 202);
        });
        system.MapGet("/reconciliation", Reconciliation.Compare);
        app.MapGet("/services", async (ServiceMonitor monitor, CancellationToken ct) => await monitor.Measure(ct)).RequireAuthorization("AdminOnly");
    }
}

// Keep only actual observations from this process. A transport outage makes the remote DB unknown.
public sealed class ServiceMonitor(OrderStore orders, Inventory.InventoryClient inventory, InventoryCircuitBreaker circuit) : BackgroundService
{
    private readonly SemaphoreSlim gate = new(1);
    private readonly Queue<object> changes = new();
    private string previous = "";
    public async Task<object> Measure(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var watch = Stopwatch.StartNew();
            object? summary = null;
            try { summary = orders.Summary(); } catch (Microsoft.Data.Sqlite.SqliteException) { }
            var orderMs = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            double? grpcMs = null, inventoryMs = null;
            try
            {
                await inventory.PingAsync(new(), deadline: DateTime.UtcNow.AddSeconds(2), cancellationToken: ct);
                grpcMs = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                await inventory.ProbeDatabaseAsync(new(), deadline: DateTime.UtcNow.AddSeconds(2), cancellationToken: ct);
                inventoryMs = watch.Elapsed.TotalMilliseconds;
            }
            catch (RpcException) when (!ct.IsCancellationRequested) { }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var state = (summary == null ? "Lỗi dữ liệu đơn hàng · " : "") +
                (grpcMs == null ? "Không kết nối được Inventory qua gRPC" : inventoryMs == null ? "Không đọc được dữ liệu kho" : "Kết nối kho hoạt động");
            if (previous != state)
            {
                changes.Enqueue(new { CreatedAt = now, Description = state });
                previous = state;
                if (changes.Count > 50) changes.Dequeue();
            }
            return new { CreatedAt = now, OrderMs = summary == null ? (double?)null : orderMs, GrpcMs = grpcMs,
                InventoryMs = inventoryMs, Circuit = circuit.Snapshot(), Orders = summary, Changes = changes.Reverse().ToArray() };
        }
        finally { gate.Release(); }
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Measure(stoppingToken);
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
    }
}
