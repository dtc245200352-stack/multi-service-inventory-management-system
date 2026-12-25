using Grpc.Core;
using Stockflow.Contracts;
namespace Stockflow.Orders;

public sealed class OrderProcessor(OrderStore store, Inventory.InventoryClient inventory, ILogger<OrderProcessor> logger)
{
    public async Task Refund(string id, CancellationToken ct)
    {
        using var span = new System.Diagnostics.Activity("Order.Refund").SetTag("order.id", id).Start();
        var request = store.GetReturn(id);
        if (request == null) return;
        try
        {
            await inventory.ReturnOrderAsync(request, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
            store.CloseReturn(request);
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Chưa hoàn kho cho đơn {OrderId}: {Code}", id, ex.StatusCode);
            store.Defer(id, true, ex);
        }
    }

    public async Task Process(string id, CancellationToken ct)
    {
        using var span = new System.Diagnostics.Activity("Order.Process").SetTag("order.id", id).Start();
        var order = store.Get(id); if (order is null || order.Status != "Pending" || order.NextAttemptAt < 0) return;
        var request = new DeductionRequest { OrderId = id, Actor = new() { Id = order.CreatedById, Name = order.CreatedByName } };
        foreach (var item in order.RequestedItems)
        {
            var line = new StockItem { ProductId = item.ProductId, Quantity = item.Quantity };
            if (item.ExpectedPriceVnd is long price) line.ExpectedPriceVnd = price;
            request.Items.Add(line);
        }
        try
        {
            var check = new StockRequest(); check.Items.AddRange(request.Items);
            await inventory.CheckStockAsync(check, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
            // CheckStock is advisory. DeductStock atomically decides and returns any existing receipt,
            // even if a previous successful deduction caused the new CheckStock result to be false.
            var result = await inventory.DeductStockAsync(request, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
            store.Complete(id, result.Accepted, result.Accepted ? "Đã chấp nhận và trừ tồn kho." : result.Reason,
                result.Lines.Select(l => new OrderLineView(l.ProductId, l.Sku, l.Name, l.Quantity, l.PriceVnd)).ToList());
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Order {OrderId} remains Pending after gRPC {Code}", id, ex.StatusCode);
            store.Defer(id, false, ex, order.Attempts);
        }
    }
}
public sealed class OrderRecovery(OrderStore store, OrderProcessor processor, InventoryCircuitBreaker circuit, ILogger<OrderRecovery> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Do not consume retry attempts for a whole batch while the circuit is open.
                if (circuit.CanAttempt)
                    foreach (var id in store.ReturnsDue())
                    {
                        if (!circuit.CanAttempt) break;
                        await processor.Refund(id, stoppingToken);
                    }
                if (circuit.CanAttempt)
                    foreach (var id in store.Pending())
                    {
                        if (!circuit.CanAttempt) break;
                        await processor.Process(id, stoppingToken);
                    }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning("Recovery will retry after {Error}", ex.GetType().Name); }
            await Task.Delay(1000, stoppingToken);
        }
    }
}
