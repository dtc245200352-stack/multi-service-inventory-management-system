using Microsoft.Data.Sqlite;
using System.Text.Json;
namespace Stockflow.Orders;

public sealed record OrderItem(string ProductId, int Quantity);
public sealed record CreateOrder(string? CustomerName, List<OrderItem>? Items, string? CustomerId = null);
public sealed record OrderLineView(string ProductId, string Sku, string Name, int Quantity, long PriceVnd);
public sealed record OrderView(string Id, string CustomerName, string Status, string Reason, List<OrderItem> RequestedItems, List<OrderLineView> Lines, int Attempts, long CreatedAt, long UpdatedAt, string CreatedById, string CreatedByName, long NextAttemptAt, string CustomerId)
{
    public long TotalVnd => Status == "Accepted" ? Lines.Sum(i => i.PriceVnd * i.Quantity) : 0;
}
public sealed record OrderPage(List<OrderView> Items, long Total, long TotalAll, int Page, int PageSize);
public sealed partial class OrderStore
{
    private readonly string connectionString;
    public OrderStore(IConfiguration config)
    {
        var directory = Path.GetFullPath(config["DataDirectory"] ?? "data"); Directory.CreateDirectory(directory);
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "orders.db"), DefaultTimeout = 5 }.ToString();
        using var db = Open(); using var command = Command(db, """
        PRAGMA journal_mode=WAL;
        CREATE TABLE IF NOT EXISTS Orders(
          Id TEXT PRIMARY KEY, IdempotencyKey TEXT NOT NULL UNIQUE, RequestHash TEXT NOT NULL, CustomerName TEXT NOT NULL,
          Status TEXT NOT NULL CHECK(Status IN ('Pending','Accepted','Rejected')), Reason TEXT NOT NULL,
          ItemsJson TEXT NOT NULL, ResultJson TEXT NOT NULL DEFAULT '[]', Attempts INTEGER NOT NULL DEFAULT 0,
          NextAttemptAt INTEGER NOT NULL DEFAULT 0, CreatedAt INTEGER NOT NULL, UpdatedAt INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS IX_Pending ON Orders(Status,NextAttemptAt);
        CREATE TABLE IF NOT EXISTS OrderEvents(Id TEXT PRIMARY KEY,OrderId TEXT NOT NULL,Status TEXT NOT NULL,ActorName TEXT NOT NULL,Reason TEXT NOT NULL,CreatedAt INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS IX_OrderEvents ON OrderEvents(OrderId,CreatedAt);
        """); command.ExecuteNonQuery();
        using var tx = db.BeginTransaction(deferred: false);
        using var columns = Command(db, "PRAGMA table_info(Orders)"); columns.Transaction = tx;
        var names = new HashSet<string>(); using (var rows = columns.ExecuteReader()) while (rows.Read()) names.Add(rows.GetString(1));
        foreach (var column in new[] { "CreatedById", "CreatedByName" }) if (!names.Contains(column))
        { using var alter = Command(db, $"ALTER TABLE Orders ADD COLUMN {column} TEXT NOT NULL DEFAULT ''"); alter.Transaction = tx; alter.ExecuteNonQuery(); }
        if (!names.Contains("CustomerId"))
        {
            using var add = Command(db, "ALTER TABLE Orders ADD COLUMN CustomerId TEXT NOT NULL DEFAULT ''");
            add.Transaction = tx; add.ExecuteNonQuery();
        }
        InitializeOperations(db, tx);
        using var version = Command(db, "PRAGMA user_version=3"); version.Transaction = tx; version.ExecuteNonQuery(); tx.Commit();
    }
    private SqliteConnection Open() { var db = new SqliteConnection(connectionString); db.Open(); db.CreateFunction("contains_text", (string text, string query) => text.Contains(query, StringComparison.OrdinalIgnoreCase)); return db; }
    private static SqliteCommand Command(SqliteConnection db, string sql, params (string, object)[] args) { var command = db.CreateCommand(); command.CommandText = sql; foreach (var (k, v) in args) command.Parameters.AddWithValue(k, v); return command; }
    private const string Columns = "Id,CustomerName,Status,Reason,ItemsJson,ResultJson,Attempts,CreatedAt,UpdatedAt,CreatedById,CreatedByName,NextAttemptAt,CustomerId";
    private static OrderView Read(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), JsonSerializer.Deserialize<List<OrderItem>>(r.GetString(4))!, JsonSerializer.Deserialize<List<OrderLineView>>(r.GetString(5))!, r.GetInt32(6), r.GetInt64(7), r.GetInt64(8), r.GetString(9), r.GetString(10), r.GetInt64(11), r.GetString(12));
    public (string Id, bool Created, bool Conflict) Create(string key, string hash, string customer, List<OrderItem> items, string actorId, string actorName, string customerId)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using (var prior = Command(db, "SELECT Id,RequestHash FROM Orders WHERE IdempotencyKey=$key", ("$key", key))) { prior.Transaction = tx; using var reader = prior.ExecuteReader(); if (reader.Read()) return (reader.GetString(0), false, reader.GetString(1) != hash); }
        if (customerId != "")
        {
            using var lookup = Command(db, "SELECT Name FROM Customers WHERE Id=$id", ("$id", customerId));
            lookup.Transaction = tx;
            customer = lookup.ExecuteScalar() as string ?? throw new BusinessError(400, "Không tìm thấy khách hàng.");
        }
        var id = Guid.NewGuid().ToString(); var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var insert = Command(db, "INSERT INTO Orders(Id,IdempotencyKey,RequestHash,CustomerName,Status,Reason,ItemsJson,CreatedAt,UpdatedAt,CreatedById,CreatedByName,CustomerId) VALUES($id,$key,$hash,$customer,'Pending','Đang xác nhận tồn kho.',$items,$now,$now,$actor,$actorName,$cid)", ("$cid", customerId), ("$id", id), ("$key", key), ("$hash", hash), ("$customer", customer), ("$items", JsonSerializer.Serialize(items)), ("$now", now), ("$actor", actorId), ("$actorName", actorName));
        insert.Transaction = tx; insert.ExecuteNonQuery(); Event(db, tx, id, "Pending", actorName, "Tạo đơn hàng", now); tx.Commit(); return (id, true, false);
    }
    public OrderView? Get(string id) { using var db = Open(); using var command = Command(db, $"SELECT {Columns} FROM OrderViewData WHERE Id=$id", ("$id", id)); using var r = command.ExecuteReader(); return r.Read() ? Read(r) : null; }
    public List<OrderView> List() { using var db = Open(); using var command = Command(db, $"SELECT {Columns} FROM OrderViewData ORDER BY CreatedAt DESC,Id DESC LIMIT 100"); using var r = command.ExecuteReader(); var rows = new List<OrderView>(); while (r.Read()) rows.Add(Read(r)); return rows; }
    public OrderPage Search(string query, string status, int page, int pageSize, bool oldestFirst = false)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        const string filter = "WHERE ($status='' OR Status=$status) AND ($query='' OR contains_text(CustomerName,$query) OR contains_text(Id,$query))";
        using var count = Command(db, $"SELECT COUNT(*) FROM OrderViewData {filter}", ("$status", status), ("$query", query));
        count.Transaction = tx;
        var total = (long)count.ExecuteScalar()!;
        using var all = Command(db, "SELECT COUNT(*) FROM Orders"); all.Transaction = tx;
        var totalAll = (long)all.ExecuteScalar()!;
        var ordering = oldestFirst ? "CreatedAt ASC,Id ASC" : "CreatedAt DESC,Id DESC";
        using var command = Command(db, $"SELECT {Columns} FROM OrderViewData {filter} ORDER BY {ordering} LIMIT $limit OFFSET $offset",
            ("$status", status), ("$query", query), ("$limit", pageSize), ("$offset", (long)(page - 1) * pageSize));
        command.Transaction = tx;
        using var reader = command.ExecuteReader();
        var items = new List<OrderView>();
        while (reader.Read()) items.Add(Read(reader));
        return new(items, total, totalAll, page, pageSize);
    }
    public List<string> Pending() { using var db = Open(); using var command = Command(db, "SELECT Id FROM Orders WHERE Status='Pending' AND NextAttemptAt <= $now ORDER BY NextAttemptAt,CreatedAt LIMIT 10", ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())); using var r = command.ExecuteReader(); var ids = new List<string>(); while (r.Read()) ids.Add(r.GetString(0)); return ids; }
    public void Complete(string id, bool accepted, string reason, List<OrderLineView> lines)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false); using var command = Command(db, "UPDATE Orders SET Status=$status,Reason=$reason,ResultJson=$result,Attempts=Attempts+1,UpdatedAt=$now WHERE Id=$id AND Status='Pending'", ("$id", id), ("$status", accepted ? "Accepted" : "Rejected"), ("$reason", reason), ("$result", JsonSerializer.Serialize(lines)), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())); command.Transaction = tx;
        if (command.ExecuteNonQuery() == 1) Event(db, tx, id, accepted ? "Accepted" : "Rejected", "Hệ thống", reason, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); tx.Commit();
    }
    private static void Event(SqliteConnection db, SqliteTransaction tx, string orderId, string status, string actor, string reason, long now)
    {
        using var command = Command(db, "INSERT INTO OrderEvents VALUES($id,$order,$status,$actor,$reason,$now)", ("$id", Guid.NewGuid().ToString()), ("$order", orderId), ("$status", status), ("$actor", actor), ("$reason", reason), ("$now", now));
        command.Transaction = tx; command.ExecuteNonQuery();
    }
    public List<object> Events(string id)
    {
        using var db = Open(); using var command = Command(db, "SELECT Status,ActorName,Reason,CreatedAt FROM OrderEvents WHERE OrderId=$id ORDER BY CreatedAt,CASE Status WHEN 'Pending' THEN 0 WHEN 'Cancelling' THEN 2 WHEN 'Cancelled' THEN 3 ELSE 1 END,Id", ("$id", id));
        using var rows = command.ExecuteReader(); var result = new List<object>();
        while (rows.Read()) result.Add(new { Status = rows.GetString(0), ActorName = rows.GetString(1), Reason = rows.GetString(2), CreatedAt = rows.GetInt64(3) }); return result;
    }
    private static List<object> RecentUpdates(SqliteConnection db, SqliteTransaction tx)
    {
        using var cmd = Command(db, """
            SELECT Id, Status, UpdatedAt FROM OrderViewData
            ORDER BY UpdatedAt DESC, Id DESC LIMIT 10
            """);
        cmd.Transaction = tx;
        using var reader = cmd.ExecuteReader();
        var result = new List<object>();
        while (reader.Read())
            result.Add(new { Id = reader.GetString(0), Status = reader.GetString(1), UpdatedAt = reader.GetInt64(2) });
        return result;
    }

    public object Summary()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var recent = RecentUpdates(db, tx);
        using var command = Command(db, "SELECT COUNT(*),COALESCE(SUM(Status='Pending'),0),COALESCE(SUM(Status='Accepted'),0),COALESCE(SUM(Status='Rejected'),0),MIN(CASE WHEN Status='Pending' THEN CreatedAt END),COALESCE(SUM(Status='Cancelling'),0),COALESCE(SUM(Status='Cancelled'),0),COALESCE(SUM(Status='Pending' AND Attempts>0),0) FROM OrderViewData");
        command.Transaction = tx;
        using var row = command.ExecuteReader(); row.Read();
        return new { Recent = recent, Total = row.GetInt64(0), Pending = row.GetInt64(1), Accepted = row.GetInt64(2), Rejected = row.GetInt64(3), Cancelling = row.GetInt64(5), Cancelled = row.GetInt64(6), Retrying = row.GetInt64(7), OldestPendingAt = row.IsDBNull(4) ? (long?)null : row.GetInt64(4), GeneratedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
    }
    public void Retry(string id, int attempts)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var db = Open(); using var command = Command(db, "UPDATE Orders SET Attempts=Attempts+1,Reason='Chưa xác nhận được tồn kho. Hệ thống sẽ thử lại.',NextAttemptAt=$next,UpdatedAt=$now WHERE Id=$id AND Status='Pending'", ("$id", id), ("$next", now + (long)Math.Min(30000, 1000 * Math.Pow(2, Math.Min(attempts, 5)))), ("$now", now)); command.ExecuteNonQuery();
    }
}
