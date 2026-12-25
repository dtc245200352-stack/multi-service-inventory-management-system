using Google.Protobuf;
using Stockflow.Contracts;

namespace Stockflow.InventoryService;

public sealed partial class InventoryStore
{
    public ReceiptPage Receipts(ReceiptCursor cursor)
    {
        // Include movements without receipts so missing records cannot silently disappear.
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = Command(db, tx, """
            WITH ids AS (
                SELECT OrderId FROM Deductions WHERE OrderId>$after
                UNION SELECT OrderId FROM ReturnedOrders WHERE OrderId>$after
                UNION SELECT OrderId FROM StockMovements WHERE OrderId>$after
                ORDER BY OrderId LIMIT 64
            )
            SELECT ids.OrderId, d.ResultJson, r.OrderId FROM ids
            LEFT JOIN Deductions d ON d.OrderId=ids.OrderId
            LEFT JOIN ReturnedOrders r ON r.OrderId=ids.OrderId ORDER BY ids.OrderId
            """, ("$after", cursor.AfterId));
        var page = new ReceiptPage();
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var proof = new ReceiptProof { OrderId = reader.GetString(0), Recorded = !reader.IsDBNull(1),
                    Returned = !reader.IsDBNull(2) };
                if (proof.Recorded)
                {
                    var result = JsonParser.Default.Parse<DeductionResult>(reader.GetString(1));
                    proof.Accepted = result.Accepted;
                    proof.Lines.AddRange(result.Lines);
                }
                page.Items.Add(proof);
            }
        }
        foreach (var proof in page.Items)
        {
            using var rows = Command(db, tx, "SELECT ProductId,Delta FROM StockMovements WHERE OrderId=$id", ("$id", proof.OrderId));
            using var reader = rows.ExecuteReader();
            while (reader.Read()) proof.Changes.Add(new StockChange { ProductId = reader.GetString(0), Delta = reader.GetInt32(1) });
        }
        return page;
    }
}
