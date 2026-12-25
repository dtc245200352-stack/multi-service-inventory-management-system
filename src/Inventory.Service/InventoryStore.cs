using System.Security.Cryptography;
using System.Text;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Data.Sqlite;
using Stockflow.Contracts;

namespace Stockflow.InventoryService;

public sealed partial class InventoryStore
{
    private readonly string connectionString;
    public InventoryStore(IConfiguration config)
    {
        var directory = Path.GetFullPath(config["DataDirectory"] ?? "data");
        Directory.CreateDirectory(directory);
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "inventory.db"), DefaultTimeout = 5 }.ToString();
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
          PRAGMA journal_mode=WAL;
          CREATE TABLE IF NOT EXISTS Products(
            Id TEXT PRIMARY KEY, Sku TEXT NOT NULL UNIQUE, Name TEXT NOT NULL,
            PriceVnd INTEGER NOT NULL CHECK(PriceVnd>=0), Stock INTEGER NOT NULL CHECK(Stock>=0 AND Stock<=1000000000),
            Version INTEGER NOT NULL DEFAULT 1 CHECK(Version>0));
          CREATE TABLE IF NOT EXISTS Deductions(
            OrderId TEXT PRIMARY KEY, RequestHash TEXT NOT NULL, ResultJson TEXT NOT NULL, CreatedAt INTEGER NOT NULL);
          CREATE TABLE IF NOT EXISTS StockMovements(
            Id TEXT PRIMARY KEY, ProductId TEXT NOT NULL REFERENCES Products(Id), Delta INTEGER NOT NULL,
            OrderId TEXT, Reason TEXT NOT NULL, CreatedAt INTEGER NOT NULL);
          CREATE INDEX IF NOT EXISTS IX_Movements_Order ON StockMovements(OrderId);
          CREATE INDEX IF NOT EXISTS IX_Movements_Product ON StockMovements(ProductId,CreatedAt);
          CREATE TABLE IF NOT EXISTS ProductEvents(Id TEXT PRIMARY KEY,ProductId TEXT NOT NULL,
            Action TEXT NOT NULL,ActorId TEXT NOT NULL,ActorName TEXT NOT NULL,Reason TEXT NOT NULL,
            BeforeJson TEXT NOT NULL,AfterJson TEXT NOT NULL,CreatedAt INTEGER NOT NULL);
          CREATE INDEX IF NOT EXISTS IX_Events_Product ON ProductEvents(ProductId,CreatedAt);
          """;
        command.ExecuteNonQuery();
        using (var tx = db.BeginTransaction(deferred: false))
        {
            using var columns = Command(db, tx, "PRAGMA table_info(Products)");
            bool hasActive = false;
            using (var reader = columns.ExecuteReader()) while (reader.Read()) if (reader.GetString(1) == "IsActive") hasActive = true;
            if (!hasActive) { using var alter = Command(db, tx, "ALTER TABLE Products ADD COLUMN IsActive INTEGER NOT NULL DEFAULT 1 CHECK(IsActive IN (0,1))"); alter.ExecuteNonQuery(); }
            using var movementColumns = Command(db, tx, "PRAGMA table_info(StockMovements)");
            var names = new HashSet<string>();
            using (var reader = movementColumns.ExecuteReader()) while (reader.Read()) names.Add(reader.GetString(1));
            foreach (var column in new[] { "ActorId", "ActorName" }) if (!names.Contains(column))
            { using var alter = Command(db, tx, $"ALTER TABLE StockMovements ADD COLUMN {column} TEXT NOT NULL DEFAULT ''"); alter.ExecuteNonQuery(); }
            Upgrade(db, tx);
            using var version = Command(db, tx, "PRAGMA user_version=4"); version.ExecuteNonQuery(); tx.Commit();
        }
        if (config.GetValue<bool>("SeedDemo")) Seed();
    }
    private SqliteConnection Open() { var db = new SqliteConnection(connectionString); db.Open(); return db; }
    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, params (string, object)[] args)
    {
        var command = db.CreateCommand(); command.Transaction = tx; command.CommandText = sql;
        foreach (var (key, value) in args) command.Parameters.AddWithValue(key, value);
        return command;
    }
    private static Product Read(SqliteDataReader r) => new() { Id = r.GetString(0), Sku = r.GetString(1), Name = r.GetString(2), PriceVnd = r.GetInt64(3), Stock = r.GetInt32(4), Version = r.GetInt64(5), IsActive = r.GetBoolean(6), CategoryId = r.GetString(7), Unit = r.GetString(8), HasImage = r.GetBoolean(9) };
    private static Product? Find(SqliteConnection db, SqliteTransaction? tx, string id)
    {
        using var command = Command(db, tx, "SELECT Id,Sku,Name,PriceVnd,Stock,Version,IsActive,CategoryId,Unit,Image<>'' FROM Products WHERE Id=$id", ("$id", id));
        using var reader = command.ExecuteReader(); return reader.Read() ? Read(reader) : null;
    }
    public ProductList List()
    {
        using var db = Open(); using var command = Command(db, null, "SELECT Id,Sku,Name,PriceVnd,Stock,Version,IsActive,CategoryId,Unit,Image<>'' FROM Products ORDER BY Sku");
        using var reader = command.ExecuteReader(); var result = new ProductList(); while (reader.Read()) result.Products.Add(Read(reader)); return result;
    }
    public MovementPage Movements(MovementQuery query)
    {
        if (!Guid.TryParse(query.ProductId, out var productId) || query.Page is < 1 or > 1000000 || query.PageSize is < 1 or > 100)
            throw Error(StatusCode.InvalidArgument, "Trang phải từ 1–1000000, kích thước trang từ 1–100.");
        using var db = Open();
        // A read transaction gives count and rows the same database snapshot.
        using var tx = db.BeginTransaction(deferred: true);
        var id = productId.ToString();
        if (Find(db, tx, id) is null) throw Error(StatusCode.NotFound, "Không tìm thấy sản phẩm.");
        using var count = Command(db, tx, "SELECT COUNT(*) FROM StockMovements WHERE ProductId=$id", ("$id", id));
        var result = new MovementPage { Total = (long)count.ExecuteScalar()!, Page = query.Page, PageSize = query.PageSize };
        using var rows = Command(db, tx,
            "SELECT Id,Delta,OrderId,Reason,CreatedAt,ActorId,ActorName FROM StockMovements WHERE ProductId=$id ORDER BY CreatedAt DESC,Id DESC LIMIT $limit OFFSET $offset",
            ("$id", id), ("$limit", query.PageSize), ("$offset", (long)(query.Page - 1) * query.PageSize));
        using var reader = rows.ExecuteReader();
        while (reader.Read()) result.Items.Add(new StockMovement {
            Id = reader.GetString(0), Delta = reader.GetInt32(1), OrderId = reader.IsDBNull(2) ? "" : reader.GetString(2),
            Reason = reader.GetString(3), CreatedAt = reader.GetInt64(4), Actor = new() { Id = reader.GetString(5), Name = reader.GetString(6) }
        });
        return result;
    }
    public Product Create(NewProduct request)
    {
        var sku = request.Sku.Trim().ToUpperInvariant(); var name = request.Name.Trim();
        if (sku.Length is < 2 or > 40 || !sku.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') || name.Length is < 2 or > 120 || request.PriceVnd is < 0 or > 1000000000000 || request.InitialStock is < 0 or > 1000000000)
            throw Error(StatusCode.InvalidArgument, "Thông tin sản phẩm không hợp lệ.");
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var id = Guid.NewGuid().ToString();
        try
        {
            using var insert = Command(db, tx, "INSERT INTO Products(Id,Sku,Name,PriceVnd,Stock) VALUES($id,$sku,$name,$price,$stock)", ("$id", id), ("$sku", sku), ("$name", name), ("$price", request.PriceVnd), ("$stock", request.InitialStock));
            insert.ExecuteNonQuery();
            Details(db, tx, id, request.CategoryId, request.Unit, request.Image);
            Movement(db, tx, id, request.InitialStock, null, "Initial stock", request.Actor);
            var product = Find(db, tx, id)!; Audit(db, tx, product.Id, "Created", request.Actor, "Tạo sản phẩm", null, product); tx.Commit(); return product;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { throw Error(StatusCode.AlreadyExists, "Mã SKU đã tồn tại."); }
    }
    public Product Update(ProductUpdate request)
    {
        var name = request.Name.Trim();
        if (!Guid.TryParse(request.ProductId, out var id) || name.Length is < 2 or > 120 || request.PriceVnd is < 0 or > 1000000000000 || request.ExpectedVersion < 1)
            throw Error(StatusCode.InvalidArgument, "Thông tin sản phẩm không hợp lệ.");
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var product = Find(db, tx, id.ToString()) ?? throw Error(StatusCode.NotFound, "Không tìm thấy sản phẩm.");
        if (product.Version != request.ExpectedVersion) throw Error(StatusCode.Aborted, "Sản phẩm đã thay đổi. Hãy mở lại biểu mẫu.");
        using var update = Command(db, tx, "UPDATE Products SET Name=$name,PriceVnd=$price,IsActive=$active,Version=Version+1 WHERE Id=$id",
            ("$id", product.Id), ("$name", name), ("$price", request.PriceVnd), ("$active", request.IsActive ? 1 : 0));
        update.ExecuteNonQuery();
        Details(db, tx, product.Id, request.HasCategoryId ? request.CategoryId : product.CategoryId,
            request.HasUnit ? request.Unit : product.Unit, request.HasImage ? request.Image : null);
        var result = Find(db, tx, product.Id)!; Audit(db, tx, product.Id, "Updated", request.Actor, "Cập nhật thông tin / trạng thái bán", product, result); tx.Commit(); return result;
    }
    public Product Adjust(StockAdjustment request)
    {
        if (!Guid.TryParse(request.ProductId, out _) || request.Delta == 0 || request.ExpectedVersion < 1 || request.Reason.Trim().Length is < 3 or > 200)
            throw Error(StatusCode.InvalidArgument, "Điều chỉnh tồn kho không hợp lệ.");
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var product = Find(db, tx, Guid.Parse(request.ProductId).ToString()) ?? throw Error(StatusCode.NotFound, "Không tìm thấy sản phẩm.");
        if (product.Version != request.ExpectedVersion) throw Error(StatusCode.Aborted, "Tồn kho đã thay đổi. Hãy tải lại.");
        var stock = (long)product.Stock + request.Delta;
        if (stock is < 0 or > 1000000000) throw Error(StatusCode.FailedPrecondition, "Số lượng tồn sau điều chỉnh không hợp lệ.");
        using var update = Command(db, tx, "UPDATE Products SET Stock=$stock,Version=Version+1 WHERE Id=$id", ("$stock", stock), ("$id", product.Id)); update.ExecuteNonQuery();
        Movement(db, tx, product.Id, request.Delta, null, request.Reason.Trim(), request.Actor);
        var result = Find(db, tx, product.Id)!; Audit(db, tx, product.Id, "StockAdjusted", request.Actor, request.Reason.Trim(), product, result); tx.Commit(); return result;
    }
    public StockCheck Check(IEnumerable<StockItem> items)
    {
        var valid = Validate(items); using var db = Open();
        foreach (var item in valid)
        {
            var product = Find(db, null, item.ProductId);
            if (product is null) return new() { Sufficient = false, Reason = "Không tìm thấy sản phẩm." };
            if (!product.IsActive) return new() { Sufficient = false, Reason = $"Sản phẩm ngừng kinh doanh: {product.Sku}." };
            if (product.Stock < item.Quantity) return new() { Sufficient = false, Reason = $"Không đủ hàng: {product.Sku}." };
        }
        return new() { Sufficient = true };
    }
    public DeductionResult Deduct(DeductionRequest request, CancellationToken ct)
    {
        if (!Guid.TryParse(request.OrderId, out _)) throw Error(StatusCode.InvalidArgument, "OrderId không hợp lệ.");
        request.OrderId = Guid.Parse(request.OrderId).ToString();
        var items = Validate(request.Items);
        var canonical = string.Join(";", items.Select(i => i.HasExpectedPriceVnd
            ? $"{i.ProductId}:{i.Quantity}:{i.ExpectedPriceVnd}" : $"{i.ProductId}:{i.Quantity}"));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using (var previous = Command(db, tx, "SELECT RequestHash,ResultJson FROM Deductions WHERE OrderId=$id", ("$id", request.OrderId)))
        {
            using var row = previous.ExecuteReader();
            if (row.Read())
            {
                if (row.GetString(0) != hash) throw Error(StatusCode.AlreadyExists, "OrderId đã được dùng cho nội dung khác.");
                return JsonParser.Default.Parse<DeductionResult>(row.GetString(1));
            }
        }
        ct.ThrowIfCancellationRequested();
        var result = new DeductionResult { Accepted = true };
        foreach (var item in items)
        {
            var product = Find(db, tx, item.ProductId);
            if (product is null) { result.Accepted = false; result.Reason = "Sản phẩm không tồn tại."; break; }
            result.Lines.Add(new OrderLine { ProductId = product.Id, Sku = product.Sku, Name = product.Name, Quantity = item.Quantity, PriceVnd = product.PriceVnd });
            if (item.HasExpectedPriceVnd && item.ExpectedPriceVnd != product.PriceVnd)
            {
                result.Accepted = false;
                result.Reason = $"Giá {product.Sku} đã thay đổi. Vui lòng kiểm tra và xác nhận lại đơn.";
            }
            if (!product.IsActive) { result.Accepted = false; result.Reason = $"Sản phẩm ngừng kinh doanh: {product.Sku}."; }
            if (product.Stock < item.Quantity) { result.Accepted = false; result.Reason = $"Không đủ hàng: {product.Sku}."; }
        }
        if (result.Accepted) foreach (var item in items)
        {
            using var update = Command(db, tx, "UPDATE Products SET Stock=Stock-$quantity,Version=Version+1 WHERE Id=$id AND Stock >= $quantity", ("$id", item.ProductId), ("$quantity", item.Quantity));
            if (update.ExecuteNonQuery() != 1) throw Error(StatusCode.Aborted, "Tồn kho thay đổi, hãy thử lại với cùng OrderId.");
            Movement(db, tx, item.ProductId, -item.Quantity, request.OrderId, "Order accepted", request.Actor);
        }
        using var receipt = Command(db, tx, "INSERT INTO Deductions(OrderId,RequestHash,ResultJson,CreatedAt) VALUES($id,$hash,$result,$now)", ("$id", request.OrderId), ("$hash", hash), ("$result", JsonFormatter.Default.Format(result)), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        receipt.ExecuteNonQuery(); ct.ThrowIfCancellationRequested(); tx.Commit(); return result;
    }
    private static List<StockItem> Validate(IEnumerable<StockItem> items)
    {
        var list = items.ToList();
        if (list.Count is < 1 or > 50 || list.Any(i => !Guid.TryParse(i.ProductId, out _) || i.Quantity is < 1 or > 1000) || list.Select(i => Guid.Parse(i.ProductId)).Distinct().Count() != list.Count)
            throw Error(StatusCode.InvalidArgument, "Đơn cần 1–50 sản phẩm khác nhau, số lượng mỗi dòng từ 1–1000.");
        foreach (var item in list) item.ProductId = Guid.Parse(item.ProductId).ToString();
        return list.OrderBy(i => i.ProductId, StringComparer.Ordinal).ToList();
    }
    private static string Movement(SqliteConnection db, SqliteTransaction tx, string id, int delta, string? orderId, string reason, Actor? actor)
    {
        var movementId = Guid.NewGuid().ToString();
        using var insert = Command(db, tx, "INSERT INTO StockMovements(Id,ProductId,Delta,OrderId,Reason,CreatedAt,ActorId,ActorName) VALUES($id,$product,$delta,$order,$reason,$now,$actor,$actorName)", ("$id", movementId), ("$product", id), ("$delta", delta), ("$order", (object?)orderId ?? DBNull.Value), ("$reason", reason), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ("$actor", actor?.Id ?? ""), ("$actorName", actor?.Name ?? "")); insert.ExecuteNonQuery();
        return movementId;
    }
    private static void Audit(SqliteConnection db, SqliteTransaction tx, string productId, string action, Actor? actor, string reason, Product? before, Product after)
    {
        using var command = Command(db, tx, "INSERT INTO ProductEvents VALUES($id,$product,$action,$actor,$name,$reason,$before,$after,$now)",
            ("$id", Guid.NewGuid().ToString()), ("$product", productId), ("$action", action), ("$actor", actor?.Id ?? ""), ("$name", actor?.Name ?? ""),
            ("$reason", reason), ("$before", before is null ? "" : JsonFormatter.Default.Format(before)), ("$after", JsonFormatter.Default.Format(after)), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        command.ExecuteNonQuery();
    }
    public ProductEventPage Events(MovementQuery query)
    {
        if (!Guid.TryParse(query.ProductId, out var id) || query.Page is < 1 or > 1000000 || query.PageSize is < 1 or > 100)
            throw Error(StatusCode.InvalidArgument, "Tham số phân trang không hợp lệ.");
        using var db = Open(); using var tx = db.BeginTransaction(deferred: true);
        if (Find(db, tx, id.ToString()) is null) throw Error(StatusCode.NotFound, "Không tìm thấy sản phẩm.");
        using var count = Command(db, tx, "SELECT COUNT(*) FROM ProductEvents WHERE ProductId=$id", ("$id", id.ToString()));
        var result = new ProductEventPage { Total = (long)count.ExecuteScalar()!, Page = query.Page, PageSize = query.PageSize };
        using var rows = Command(db, tx, "SELECT Id,Action,ActorId,ActorName,Reason,BeforeJson,AfterJson,CreatedAt FROM ProductEvents WHERE ProductId=$id ORDER BY CreatedAt DESC,Id DESC LIMIT $limit OFFSET $offset",
            ("$id", id.ToString()), ("$limit", query.PageSize), ("$offset", (long)(query.Page - 1) * query.PageSize));
        using var reader = rows.ExecuteReader();
        while (reader.Read()) result.Items.Add(new ProductEvent { Id = reader.GetString(0), Action = reader.GetString(1), Actor = new() { Id = reader.GetString(2), Name = reader.GetString(3) }, Reason = reader.GetString(4), BeforeJson = reader.GetString(5), AfterJson = reader.GetString(6), CreatedAt = reader.GetInt64(7) });
        return result;
    }
    public InventorySummary Summary()
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: true);
        var settings = Settings(db, tx);
        using var totals = Command(db, tx, "SELECT COUNT(*),COALESCE(SUM(IsActive),0),COALESCE(SUM(Stock),0),COALESCE(SUM(IsActive=1 AND Stock BETWEEN 1 AND $low),0),COALESCE(SUM(IsActive=1 AND Stock=0),0) FROM Products", ("$low", settings.Low));
        var result = new InventorySummary { Settings = settings, GeneratedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        using (var reader = totals.ExecuteReader()) { reader.Read(); result.Products = reader.GetInt64(0); result.ActiveProducts = reader.GetInt64(1); result.StockUnits = reader.GetInt64(2); result.LowStock = reader.GetInt64(3); result.OutOfStock = reader.GetInt64(4); }
        using var attention = Command(db, tx, "SELECT Id,Sku,Name,PriceVnd,Stock,Version,IsActive,CategoryId,Unit,Image<>'' FROM Products WHERE IsActive=1 AND Stock<=$low ORDER BY Stock,Sku LIMIT 10", ("$low", settings.Low));
        using var rows = attention.ExecuteReader(); while (rows.Read()) result.Attention.Add(Read(rows));
        return result;
    }
    private void Seed()
    {
        if (List().Products.Count > 0) return;
        foreach (var item in new[] { ("KB-01", "Bàn phím cơ", 850000L, 20), ("MS-02", "Chuột không dây", 320000L, 35), ("MN-03", "Màn hình 24 inch", 2800000L, 8), ("HP-04", "Tai nghe", 590000L, 0), ("CB-05", "Cáp USB-C", 150000L, 50), ("ST-06", "Giá đỡ laptop", 420000L, 12) })
            Create(new() { Sku = item.Item1, Name = item.Item2, PriceVnd = item.Item3, InitialStock = item.Item4, Actor = new() { Id = "system", Name = "Dữ liệu demo" } });
    }
    private static RpcException Error(StatusCode code, string message) => new(new Status(code, message));
}
