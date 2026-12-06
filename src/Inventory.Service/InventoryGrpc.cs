using Grpc.Core;
using Microsoft.Data.Sqlite;
using Stockflow.Contracts;
namespace Stockflow.InventoryService;

public sealed class InventoryGrpc(InventoryStore store) : Inventory.InventoryBase
{
    private static Task<T> Execute<T>(Func<T> action)
    {
        try { return Task.FromResult(action()); }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6) { throw new RpcException(new Status(StatusCode.Unavailable, "Inventory đang bận. Thử lại với cùng OrderId.")); }
    }
    public override Task<InventorySummary> GetSummary(Empty request, ServerCallContext context) => Execute(store.Summary);
    public override Task<ProductEventPage> ListProductEvents(MovementQuery request, ServerCallContext context) => Execute(() => store.Events(request));
    public override Task<MovementPage> ListStockMovements(MovementQuery request, ServerCallContext context) => Execute(() => store.Movements(request));
    public override Task<ServiceInfo> Ping(Empty request, ServerCallContext context) => Task.FromResult(new ServiceInfo { Name = "Inventory.Service" });
    public override Task<ProductList> ListProducts(Empty request, ServerCallContext context) => Execute(store.List);
    public override Task<Product> UpdateProduct(ProductUpdate request, ServerCallContext context) => Execute(() => store.Update(request));
    public override Task<Product> CreateProduct(NewProduct request, ServerCallContext context) => Execute(() => store.Create(request));
    public override Task<Product> AdjustStock(StockAdjustment request, ServerCallContext context) => Execute(() => store.Adjust(request));
    public override Task<StockCheck> CheckStock(StockRequest request, ServerCallContext context) => Execute(() => store.Check(request.Items));
    public override Task<DeductionResult> DeductStock(DeductionRequest request, ServerCallContext context) => Execute(() => store.Deduct(request, context.CancellationToken));
}
