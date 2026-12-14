using Grpc.Core;
using Google.Protobuf;
using Microsoft.Data.Sqlite;
using Stockflow.Contracts;
using System.Security.Cryptography;

namespace Stockflow.InventoryService;

public sealed partial class InventoryStore
{
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static void Upgrade(SqliteConnection db, SqliteTransaction tx)
    {
        using var schema = Command(db, tx, """
            CREATE TABLE IF NOT EXISTS DirectoryEntries(
                Id TEXT PRIMARY KEY, Kind TEXT NOT NULL, Name TEXT NOT NULL, Contact TEXT NOT NULL,
                Address TEXT NOT NULL, UNIQUE(Kind,Name COLLATE NOCASE));
            CREATE TABLE IF NOT EXISTS Settings(Id INTEGER PRIMARY KEY,Name TEXT,Low INTEGER,High INTEGER);
            INSERT OR IGNORE INTO Settings VALUES(1,'Kho hàng demo',10,100);
            CREATE TABLE IF NOT EXISTS WarehouseDocuments(
                Id TEXT PRIMARY KEY, Kind TEXT, SupplierId TEXT, Supplier TEXT, RequestHash TEXT);
            CREATE TABLE IF NOT EXISTS DocumentLines(
                MovementId TEXT PRIMARY KEY, DocumentId TEXT, UnitCost INTEGER, BeforeStock INTEGER, AfterStock INTEGER);
            CREATE TABLE IF NOT EXISTS ReturnedOrders(OrderId TEXT PRIMARY KEY, ReturnedAt INTEGER);
            CREATE TABLE IF NOT EXISTS WarehouseLog(CreatedAt INTEGER, Actor TEXT, Description TEXT);
            CREATE INDEX IF NOT EXISTS IX_Movements_Time ON StockMovements(CreatedAt);
            """);
        schema.ExecuteNonQuery();
        using var columns = Command(db, tx, "PRAGMA table_info(Products)");
        var names = new HashSet<string>();
        using (var reader = columns.ExecuteReader()) while (reader.Read()) names.Add(reader.GetString(1));
        foreach (var name in new[] { "CategoryId", "Unit", "Image" })
        {
            if (names.Contains(name)) continue;
            var value = name == "Unit" ? "Cái" : "";
            using var alter = Command(db, tx, $"ALTER TABLE Products ADD COLUMN {name} TEXT NOT NULL DEFAULT '{value}'");
            alter.ExecuteNonQuery();
        }
    }

    private static void Record(SqliteConnection db, SqliteTransaction tx, Actor actor, string description)
    {
        using var cmd = Command(db, tx, "INSERT INTO WarehouseLog VALUES($time,$actor,$text)",
            ("$time", Now), ("$actor", actor.Name), ("$text", description));
        cmd.ExecuteNonQuery();
    }

    public Empty Probe()
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT 1 FROM Products LIMIT 1");
        cmd.ExecuteScalar();
        return new();
    }

    private static string EntryName(SqliteConnection db, SqliteTransaction tx, string kind, string id)
    {
        using var cmd = Command(db, tx, "SELECT Name FROM DirectoryEntries WHERE Id=$id AND Kind=$kind",
            ("$id", id), ("$kind", kind));
        return cmd.ExecuteScalar() as string ?? throw Error(StatusCode.InvalidArgument, "Không tìm thấy danh mục hoặc nhà cung cấp.");
    }

    private static void Details(SqliteConnection db, SqliteTransaction tx, string id, string category, string unit, string? image)
    {
        if (category != "") EntryName(db, tx, "category", category);
        unit = unit.Trim();
        if (unit.Length > 24) throw Error(StatusCode.InvalidArgument, "Đơn vị tính tối đa 24 ký tự.");
        if (!string.IsNullOrEmpty(image))
        {
            const string prefix = "data:image/jpeg;base64,";
            var buffer = new byte[65536];
            if (image.Length > 88000 || !image.StartsWith(prefix, StringComparison.Ordinal) ||
                !Convert.TryFromBase64String(image[prefix.Length..], buffer, out var size) ||
                size < 4 || buffer[0] != 255 || buffer[1] != 216 || buffer[size-2] != 255 || buffer[size-1] != 217)
                throw Error(StatusCode.InvalidArgument, "Ảnh sản phẩm cần là JPEG, tối đa 64 KB.");
        }
        using var cmd = Command(db, tx, "UPDATE Products SET CategoryId=$category,Unit=$unit,Image=COALESCE($image,Image) WHERE Id=$id",
            ("$category", category), ("$unit", unit == "" ? "Cái" : unit), ("$image", (object?)image ?? DBNull.Value), ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public ImageData Image(string id)
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT Image FROM Products WHERE Id=$id", ("$id", id));
        return new() { Data = cmd.ExecuteScalar() as string ?? "" };
    }

    private static ShopSettings Settings(SqliteConnection db, SqliteTransaction tx)
    {
        using var cmd = Command(db, tx, "SELECT Name,Low,High FROM Settings WHERE Id=1");
        using var r = cmd.ExecuteReader(); r.Read();
        return new() { Name = r.GetString(0), Low = r.GetInt32(1), High = r.GetInt32(2) };
    }

    public ShopSettings SaveSettings(ShopSettings input)
    {
        if (input.Name.Trim().Length is < 2 or > 80 || input.Low < 1 || input.High <= input.Low || input.High > 1000000000)
            throw Error(StatusCode.InvalidArgument, "Tên cửa hàng hoặc ngưỡng cảnh báo không hợp lệ.");
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var cmd = Command(db, tx, "UPDATE Settings SET Name=$name,Low=$low,High=$high WHERE Id=1",
            ("$name", input.Name.Trim()), ("$low", input.Low), ("$high", input.High));
        cmd.ExecuteNonQuery();
        Record(db, tx, input.Actor, $"Đổi cài đặt kho · {input.Name} · ngưỡng {input.Low} / {input.High}");
        var result = Settings(db, tx); tx.Commit(); return result;
    }

    public DirectoryData DirectoryData()
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: true);
        var result = new DirectoryData { Settings = Settings(db, tx) };
        using var cmd = Command(db, tx, "SELECT Id,Kind,Name,Contact,Address FROM DirectoryEntries ORDER BY Name");
        using var r = cmd.ExecuteReader();
        while (r.Read()) result.Entries.Add(new DirectoryEntry { Id = r.GetString(0), Kind = r.GetString(1),
            Name = r.GetString(2), Contact = r.GetString(3), Address = r.GetString(4) });
        return result;
    }

    public DirectoryEntry SaveEntry(DirectoryEntry entry)
    {
        entry.Name = entry.Name.Trim();
        if (entry.Kind is not ("category" or "supplier") || entry.Name.Length is < 2 or > 100 ||
            entry.Address.Length > 200 || entry.Contact.Length > 100)
            throw Error(StatusCode.InvalidArgument, "Thông tin danh mục hoặc nhà cung cấp không hợp lệ.");
        var create = entry.Id == "";
        if (create) entry.Id = Guid.NewGuid().ToString();
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var cmd = Command(db, tx, create ? "INSERT INTO DirectoryEntries VALUES($id,$kind,$name,$contact,$address)" :
            "UPDATE DirectoryEntries SET Name=$name,Contact=$contact,Address=$address WHERE Id=$id AND Kind=$kind",
            ("$id", entry.Id), ("$kind", entry.Kind), ("$name", entry.Name), ("$contact", entry.Contact), ("$address", entry.Address));
        try
        {
            if (cmd.ExecuteNonQuery() != 1) throw Error(StatusCode.NotFound, "Không tìm thấy dữ liệu.");
        }
        catch (SqliteException e) when (e.SqliteErrorCode == 19) { throw Error(StatusCode.AlreadyExists, "Tên đã tồn tại."); }
        Record(db, tx, entry.Actor, (create ? "Thêm " : "Sửa ") + (entry.Kind == "category" ? "danh mục " : "nhà cung cấp ") + entry.Name);
        tx.Commit(); return entry;
    }

    public DocumentReceipt PostDocument(StockDocument request)
    {
        if (!Guid.TryParseExact(request.Id, "D", out var id) || request.Kind is not ("in" or "out" or "count") ||
            request.Reason.Trim().Length is < 3 or > 200 || request.Lines.Count is < 1 or > 50 ||
            request.Lines.Any(x => !Guid.TryParseExact(x.ProductId, "D", out _) || x.Version < 1 ||
                x.Quantity < (request.Kind == "count" ? 0 : 1) || x.Quantity > 1000000000 || x.UnitCost is < 0 or > 1000000000000 ||
                (request.Kind != "in" && x.UnitCost != 0)) ||
            request.Lines.Select(x => Guid.Parse(x.ProductId)).Distinct().Count() != request.Lines.Count ||
            (request.Kind != "in" && request.SupplierId != ""))
            throw Error(StatusCode.InvalidArgument, "Phiếu cần lý do và 1–50 sản phẩm khác nhau với số lượng hợp lệ.");
        request.Id = id.ToString();
        var hash = Convert.ToHexString(SHA256.HashData(request.ToByteArray()));
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var prior = Command(db, tx, "SELECT RequestHash FROM WarehouseDocuments WHERE Id=$id", ("$id", request.Id));
        if (prior.ExecuteScalar() is string saved)
        {
            if (saved != hash) throw Error(StatusCode.AlreadyExists, "Mã phiếu đã dùng cho nội dung khác.");
            return new() { Id = request.Id, Replayed = true };
        }
        var supplier = request.SupplierId == "" ? "" : EntryName(db, tx, "supplier", request.SupplierId);
        using var doc = Command(db, tx, "INSERT INTO WarehouseDocuments VALUES($id,$kind,$supplier,$name,$hash)",
            ("$id", request.Id), ("$kind", request.Kind), ("$supplier", request.SupplierId), ("$name", supplier), ("$hash", hash));
        doc.ExecuteNonQuery();
        foreach (var line in request.Lines)
        {
            var p = Find(db, tx, Guid.Parse(line.ProductId).ToString()) ?? throw Error(StatusCode.NotFound, "Không tìm thấy sản phẩm.");
            if (p.Version != line.Version) throw Error(StatusCode.Aborted, $"Tồn hoặc thông tin {p.Sku} đã đổi. Hãy tải lại phiếu.");
            var delta = request.Kind switch { "count" => line.Quantity - p.Stock, "in" => line.Quantity, _ => -line.Quantity };
            if ((long)p.Stock + delta is < 0 or > 1000000000) throw Error(StatusCode.FailedPrecondition, $"Tồn sau ghi phiếu không hợp lệ cho {p.Sku}.");
            using var update = Command(db, tx, "UPDATE Products SET Stock=Stock+$delta,Version=Version+1 WHERE Id=$id", ("$delta", delta), ("$id", p.Id));
            update.ExecuteNonQuery();
            var movement = Movement(db, tx, p.Id, delta, null, request.Reason.Trim(), request.Actor);
            using var insert = Command(db, tx, "INSERT INTO DocumentLines VALUES($mid,$doc,$cost,$before,$after)",
                ("$mid", movement), ("$doc", request.Id), ("$cost", line.UnitCost), ("$before", p.Stock), ("$after", p.Stock + delta));
            insert.ExecuteNonQuery();
            Audit(db, tx, p.Id, "StockAdjusted", request.Actor, request.Reason, p, Find(db, tx, p.Id)!);
        }
        tx.Commit(); return new() { Id = request.Id };
    }

    public Empty ReturnOrder(ReturnRequest request)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var prior = Command(db, tx, "SELECT 1 FROM ReturnedOrders WHERE OrderId=$id", ("$id", request.OrderId));
        if (prior.ExecuteScalar() != null) return new();
        using var receipt = Command(db, tx, "SELECT ResultJson FROM Deductions WHERE OrderId=$id", ("$id", request.OrderId));
        if (receipt.ExecuteScalar() is not string json) throw Error(StatusCode.NotFound, "Không có biên nhận trừ kho.");
        var result = JsonParser.Default.Parse<DeductionResult>(json);
        if (!result.Accepted) throw Error(StatusCode.FailedPrecondition, "Đơn chưa trừ kho.");
        foreach (var line in result.Lines)
        {
            using var cmd = Command(db, tx, "UPDATE Products SET Stock=Stock+$qty,Version=Version+1 WHERE Id=$id AND Stock+$qty<=1000000000",
                ("$qty", line.Quantity), ("$id", line.ProductId));
            if (cmd.ExecuteNonQuery() != 1) throw Error(StatusCode.FailedPrecondition, "Tồn sau khi hoàn vượt giới hạn. Cần kiểm tra kho.");
            Movement(db, tx, line.ProductId, line.Quantity, request.OrderId, "Hoàn kho · " + request.Reason, request.Actor);
        }
        using var insert = Command(db, tx, "INSERT INTO ReturnedOrders VALUES($id,$time)", ("$id", request.OrderId), ("$time", Now));
        insert.ExecuteNonQuery(); tx.Commit(); return new();
    }

    public LedgerPage Ledger(LedgerQuery query)
    {
        if (query.Page is < 1 or > 1000000) throw Error(StatusCode.InvalidArgument, "Trang không hợp lệ.");
        using var db = Open();
        using var cmd = Command(db, null, """
            SELECT p.Sku,p.Name,m.Delta,COALESCE(m.OrderId,''),m.Reason,m.ActorName,m.CreatedAt,
                COALESCE(d.Id,m.Id),COALESCE(d.Kind,CASE WHEN m.OrderId IS NOT NULL THEN CASE WHEN m.Delta<0 THEN 'sale' ELSE 'return' END
                WHEN m.Reason='Initial stock' THEN 'initial' ELSE 'adjust' END),COALESCE(d.Supplier,''),COALESCE(l.UnitCost,0),
                COALESCE(l.BeforeStock,0),COALESCE(l.AfterStock,0),p.Id,COALESCE(d.SupplierId,'')
            FROM StockMovements m JOIN Products p ON p.Id=m.ProductId
            LEFT JOIN DocumentLines l ON l.MovementId=m.Id LEFT JOIN WarehouseDocuments d ON d.Id=l.DocumentId
            WHERE m.CreatedAt >= $start AND m.CreatedAt < $end ORDER BY m.CreatedAt DESC,m.Id DESC LIMIT 500 OFFSET $offset
            """, ("$start", query.FromMs), ("$end", query.UntilMs), ("$offset", (query.Page - 1) * 500L));
        using var r = cmd.ExecuteReader(); var page = new LedgerPage();
        while (r.Read()) page.Items.Add(new LedgerItem { Sku = r.GetString(0), Name = r.GetString(1), Delta = r.GetInt32(2),
            OrderId = r.GetString(3), Reason = r.GetString(4), Actor = r.GetString(5), CreatedAt = r.GetInt64(6),
            DocumentId = r.GetString(7), Kind = r.GetString(8), Supplier = r.GetString(9), UnitCost = r.GetInt64(10),
            Before = r.GetInt32(11), After = r.GetInt32(12), ProductId = r.GetString(13), SupplierId = r.GetString(14) });
        return page;
    }

    public ActivityList Log()
    {
        using var db = Open();
        using var cmd = Command(db, null, """
            SELECT CreatedAt,Actor,Description FROM WarehouseLog UNION ALL
            SELECT e.CreatedAt,e.ActorName,p.Sku||' · '||e.Reason FROM ProductEvents e JOIN Products p ON p.Id=e.ProductId
            ORDER BY CreatedAt DESC LIMIT 250
            """);
        using var r = cmd.ExecuteReader(); var result = new ActivityList();
        while (r.Read()) result.Items.Add(new Activity { CreatedAt = r.GetInt64(0), Actor = r.GetString(1), Description = r.GetString(2) });
        return result;
    }
}
