using Stockflow.Contracts;

namespace Stockflow.Orders;

public sealed partial class OrderStore
{
    public Dictionary<string, OrderView> OrdersForAudit()
    {
        using var db = Open();
        using var command = Command(db, $"SELECT {Columns} FROM OrderViewData");
        using var reader = command.ExecuteReader();
        var orders = new Dictionary<string, OrderView>();
        while (reader.Read()) orders.Add(reader.GetString(0), Read(reader));
        return orders;
    }
}

public static class Reconciliation
{
    private static string? Difference(OrderView order, ReceiptProof? proof)
    {
        if (proof == null || !proof.Recorded) return "Thiếu biên nhận xử lý tại kho";
        if (proof.Accepted != (order.Status != "Rejected")) return "Kết quả trừ kho khác trạng thái đơn";
        if (proof.Returned != (order.Status == "Cancelled")) return "Biên nhận hoàn kho khác trạng thái hủy";
        if (!proof.Accepted) return proof.Changes.Count == 0 ? null : "Đơn bị từ chối vẫn có biến động kho";
        var requested = order.RequestedItems.Select(i => (i.ProductId, i.Quantity)).Order();
        if (!requested.SequenceEqual(proof.Lines.Select(i => (i.ProductId, i.Quantity)).Order()))
            return "Sản phẩm hoặc số lượng trên biên nhận khác yêu cầu";
        var recorded = order.Lines.Select(i => (i.ProductId, i.Quantity, i.PriceVnd)).Order();
        if (!recorded.SequenceEqual(proof.Lines.Select(i => (i.ProductId, i.Quantity, i.PriceVnd)).Order()))
            return "Chi tiết hoặc giá chốt khác biên nhận kho";
        var expected = order.RequestedItems.Select(i => (i.ProductId, -i.Quantity));
        if (proof.Returned) expected = expected.Concat(requested);
        if (!expected.Order().SequenceEqual(proof.Changes.Select(i => (i.ProductId, i.Delta)).Order()))
            return "Biến động trừ hoặc hoàn kho thiếu, trùng hoặc sai số lượng";
        return null;
    }

    public static async Task<IResult> Compare(OrderStore store, Inventory.InventoryClient inventory, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var remaining = store.OrdersForAudit();
        var total = remaining.Count;
        var differences = new List<object>();
        var pending = 0;
        var matched = 0;
        void Inspect(OrderView order, ReceiptProof? proof)
        {
            if (order.Status is "Pending" or "Cancelling") { pending++; return; }
            var reason = Difference(order, proof);
            if (reason == null) matched++;
            else differences.Add(new { order.Id, order.Status, Reason = reason });
        }

        var cursor = new ReceiptCursor();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var page = await inventory.ListReceiptsAsync(cursor, deadline: deadline, cancellationToken: ct);
            foreach (var proof in page.Items)
            {
                if (remaining.Remove(proof.OrderId, out var order)) Inspect(order, proof);
                else if (store.Get(proof.OrderId) == null) // Exclude orders created during this scan.
                    differences.Add(new { Id = proof.OrderId, Status = "Missing", Reason = "Có dữ liệu kho nhưng thiếu đơn hàng" });
                cursor.AfterId = proof.OrderId;
            }
            if (page.Items.Count == 0) break;
        }
        foreach (var order in remaining.Values) Inspect(order, null);
        return Results.Ok(new { StartedAt = started, Total = total, Matched = matched, Pending = pending, Differences = differences });
    }
}
