using Grpc.Core;
using Stockflow.Contracts;
namespace Stockflow.Orders;

public sealed class OrderProcessor(OrderStore store, Inventory.InventoryClient inventory, ILogger<OrderProcessor> logger)
{
    public async Task Process(string id, CancellationToken ct)
    {
        var order = store.Get(id); if (order is null || order.Status != "Pending") return;
        var request = new DeductionRequest { OrderId = id, Actor = new() { Id = order.CreatedById, Name = order.CreatedByName } }; request.Items.AddRange(order.RequestedItems.Select(i => new StockItem { ProductId = i.ProductId, Quantity = i.Quantity }));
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
            store.Retry(id, order.Attempts);
        }
    }
}
public sealed class OrderRecovery(OrderStore store, OrderProcessor processor, ILogger<OrderRecovery> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { foreach (var id in store.Pending()) await processor.Process(id, stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning("Recovery will retry after {Error}", ex.GetType().Name); }
            await Task.Delay(1000, stoppingToken);
        }
    }
}
