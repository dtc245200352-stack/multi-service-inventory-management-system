using Microsoft.Data.Sqlite;
using Stockflow.Contracts;

namespace Stockflow.Orders;

public sealed class BusinessError(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed record CustomerInput(string? Name, string? Phone, string? Address);
public sealed record StaffInput(string? Username, string? Role, string? Password, bool? Enabled);
public sealed record ActivityRow(long CreatedAt, string Actor, string Description);

public sealed partial class OrderStore
{
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static void InitializeOperations(SqliteConnection db, SqliteTransaction tx)
    {
        using var cmd = Command(db, """
            CREATE TABLE IF NOT EXISTS Customers(Id TEXT PRIMARY KEY, Name TEXT NOT NULL, Phone TEXT NOT NULL, Address TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS AppLog(CreatedAt INTEGER, Actor TEXT, Description TEXT);
            CREATE TABLE IF NOT EXISTS Cancellations(
                OrderId TEXT PRIMARY KEY, Status TEXT NOT NULL, ActorId TEXT, ActorName TEXT, Reason TEXT,
                Message TEXT, UpdatedAt INTEGER, NextAttemptAt INTEGER);
            CREATE VIEW IF NOT EXISTS OrderViewData AS
                SELECT o.Id,o.CustomerName,COALESCE(c.Status,o.Status) Status,COALESCE(c.Message,o.Reason) Reason,
                o.ItemsJson,o.ResultJson,o.Attempts,o.CreatedAt,COALESCE(c.UpdatedAt,o.UpdatedAt) UpdatedAt,
                o.CreatedById,o.CreatedByName,COALESCE(c.NextAttemptAt,o.NextAttemptAt) NextAttemptAt,o.CustomerId
                FROM Orders o LEFT JOIN Cancellations c ON o.Id=c.OrderId;
            CREATE INDEX IF NOT EXISTS IX_OrderCustomer ON Orders(CustomerId);
            """);
        cmd.Transaction = tx; cmd.ExecuteNonQuery();
    }

    public static void Record(SqliteConnection db, SqliteTransaction tx, string actor, string text)
    {
        using var cmd = Command(db, "INSERT INTO AppLog VALUES($time,$actor,$text)", ("$time", Now), ("$actor", actor), ("$text", text));
        cmd.Transaction = tx; cmd.ExecuteNonQuery();
    }

    public List<ActivityRow> ActivityRows()
    {
        using var db = Open();
        using var cmd = Command(db, """
            SELECT CreatedAt,Actor,Description FROM AppLog UNION ALL
            SELECT CreatedAt,ActorName,'Đơn #'||upper(substr(OrderId,1,8))||' · '||Reason FROM OrderEvents
            ORDER BY CreatedAt DESC LIMIT 250
            """);
        using var r = cmd.ExecuteReader(); var result = new List<ActivityRow>();
        while (r.Read()) result.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2)));
        return result;
    }

    public object Customers()
    {
        using var db = Open();
        using var cmd = Command(db, """
            SELECT c.Id,c.Name,c.Phone,c.Address,COUNT(o.Id) FROM Customers c
            LEFT JOIN Orders o ON o.CustomerId=c.Id GROUP BY c.Id ORDER BY c.Name
            """);
        using var r = cmd.ExecuteReader(); var result = new List<object>();
        while (r.Read()) result.Add(new { Id = r.GetString(0), Name = r.GetString(1), Phone = r.GetString(2),
            Address = r.GetString(3), OrderCount = r.GetInt64(4) });
        return result;
    }

    public object SaveCustomer(Guid? id, CustomerInput input, string actor)
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 100 || input.Phone?.Length > 40 || input.Address?.Length > 200)
            throw new BusinessError(400, "Kiểm tra tên và thông tin liên hệ.");
        var key = (id ?? Guid.NewGuid()).ToString();
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var cmd = Command(db, id == null ? "INSERT INTO Customers VALUES($id,$name,$phone,$address)" :
            "UPDATE Customers SET Name=$name,Phone=$phone,Address=$address WHERE Id=$id",
            ("$id", key), ("$name", name), ("$phone", input.Phone?.Trim() ?? ""), ("$address", input.Address?.Trim() ?? ""));
        cmd.Transaction = tx;
        if (cmd.ExecuteNonQuery() != 1) throw new BusinessError(404, "Không tìm thấy khách hàng.");
        Record(db, tx, actor, (id == null ? "Thêm" : "Sửa") + " khách hàng " + name);
        tx.Commit(); return new { Id = key };
    }

    public List<OrderView> Period(long start, long end, string customerId = "")
    {
        using var db = Open();
        using var cmd = Command(db, $"""
            SELECT {Columns} FROM OrderViewData WHERE CreatedAt >= $start AND CreatedAt < $end
            AND ($customer='' OR CustomerId=$customer) ORDER BY CreatedAt DESC, Id DESC
            """, ("$start", start), ("$end", end), ("$customer", customerId));
        using var r = cmd.ExecuteReader(); var orders = new List<OrderView>();
        while (r.Read()) orders.Add(Read(r));
        return orders;
    }

    public void RequestReturn(string id, Actor actor, string reason)
    {
        if (reason.Length is < 3 or > 200) throw new BusinessError(400, "Lý do hủy cần 3–200 ký tự.");
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var check = Command(db, "SELECT Status FROM OrderViewData WHERE Id=$id", ("$id", id));
        check.Transaction = tx;
        var status = check.ExecuteScalar() as string ?? throw new BusinessError(404, "Không tìm thấy đơn.");
        if (status is "Cancelling" or "Cancelled") return;
        if (status != "Accepted") throw new BusinessError(409, "Chỉ được hủy đơn đã chấp nhận.");
        var now = Now;
        using var cmd = Command(db, """
            INSERT INTO Cancellations VALUES($id,'Cancelling',$actor,$name,$reason,'Đang chờ hoàn kho',$now,0)
            """, ("$id", id), ("$actor", actor.Id), ("$name", actor.Name), ("$reason", reason), ("$now", now));
        cmd.Transaction = tx; cmd.ExecuteNonQuery();
        Event(db, tx, id, "Cancelling", actor.Name, reason, now); tx.Commit();
    }

    public ReturnRequest? GetReturn(string id)
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT ActorId,ActorName,Reason FROM Cancellations WHERE OrderId=$id AND Status='Cancelling'", ("$id", id));
        using var r = cmd.ExecuteReader();
        return r.Read() ? new ReturnRequest { OrderId = id, Actor = new() { Id = r.GetString(0), Name = r.GetString(1) }, Reason = r.GetString(2) } : null;
    }

    public List<string> ReturnsDue()
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT OrderId FROM Cancellations WHERE Status='Cancelling' AND NextAttemptAt<=$now ORDER BY NextAttemptAt LIMIT 10", ("$now", Now));
        using var r = cmd.ExecuteReader(); var ids = new List<string>();
        while (r.Read()) ids.Add(r.GetString(0));
        return ids;
    }

    public void DeferReturn(string id, string message)
    {
        using var db = Open();
        using var cmd = Command(db, "UPDATE Cancellations SET Message=$message,NextAttemptAt=$next WHERE OrderId=$id AND Status='Cancelling'",
            ("$message", message), ("$next", Now+5000), ("$id", id));
        cmd.ExecuteNonQuery();
    }

    public void CloseReturn(ReturnRequest request)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var now = Now;
        using var cmd = Command(db, """
            UPDATE Cancellations SET Status='Cancelled',Message='Đã hoàn kho · '||Reason,UpdatedAt=$now,NextAttemptAt=0
            WHERE OrderId=$id AND Status='Cancelling'
            """, ("$now", now), ("$id", request.OrderId));
        cmd.Transaction = tx;
        if (cmd.ExecuteNonQuery() == 1) Event(db, tx, request.OrderId, "Cancelled", request.Actor.Name, "Đã hoàn kho", now);
        tx.Commit();
    }
}

public sealed partial class AuthStore
{
    public object Staff()
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT Id,Username,Role,Id NOT IN (SELECT Id FROM DisabledStaff),LockedUntil FROM StaffUsers ORDER BY Username");
        using var r = cmd.ExecuteReader(); var rows = new List<object>();
        while (r.Read()) rows.Add(new { Id = r.GetString(0), Username = r.GetString(1), Role = r.GetString(2),
            Enabled = r.GetBoolean(3), LockedUntil = r.GetInt64(4) * 1000 });
        return rows;
    }

    public object SaveStaff(Guid? id, StaffInput input, Actor actor)
    {
        if (input.Role is not ("Admin" or "Warehouse" or "Sales") || input.Enabled == null ||
            (id == null && input.Password == null) || (input.Password != null &&
            (input.Password.Length is < 12 or > 128 || string.IsNullOrWhiteSpace(input.Password))))
            throw new BusinessError(400, "Kiểm tra vai trò, trạng thái và mật khẩu từ 12 đến 128 ký tự.");
        var key = (id ?? Guid.NewGuid()).ToString();
        if (key == actor.Id) throw new BusinessError(409, "Không thể tự khóa, đặt lại mật khẩu hoặc thay quyền của chính mình.");
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var auth = Command(db, "SELECT 1 FROM StaffUsers WHERE Id=$id AND Role='Admin' AND Id NOT IN (SELECT Id FROM DisabledStaff)", ("$id", actor.Id));
        auth.Transaction = tx;
        if (auth.ExecuteScalar() == null) throw new BusinessError(403, "Quyền quản trị đã thay đổi.");
        var username = input.Username?.Trim().ToLowerInvariant() ?? "";
        if (id != null)
        {
            using var prior = Command(db, "SELECT Username FROM StaffUsers WHERE Id=$id", ("$id", key));
            prior.Transaction = tx;
            username = prior.ExecuteScalar() as string ?? throw new BusinessError(404, "Không tìm thấy nhân viên.");
        }
        if (username.Length is < 3 or > 40 || !username.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
            throw new BusinessError(400, "Tài khoản cần 3–40 ký tự chữ không dấu, số, dấu chấm, gạch ngang hoặc gạch dưới.");
        using var cmd = Command(db, id == null ?
            "INSERT INTO StaffUsers(Id,Username,Role,PasswordHash) VALUES($id,$name,$role,$hash)" :
            "UPDATE StaffUsers SET Role=$role,PasswordHash=COALESCE($hash,PasswordHash),FailedAttempts=0,LockedUntil=0 WHERE Id=$id",
            ("$id", key), ("$name", username), ("$role", input.Role),
            ("$hash", input.Password == null ? DBNull.Value : hasher.HashPassword(username, input.Password)));
        cmd.Transaction = tx;
        try { cmd.ExecuteNonQuery(); }
        catch (SqliteException e) when (e.SqliteErrorCode == 19) { throw new BusinessError(409, "Tên tài khoản đã tồn tại."); }
        using var state = Command(db, input.Enabled.Value ? "DELETE FROM DisabledStaff WHERE Id=$id" :
            "INSERT OR IGNORE INTO DisabledStaff VALUES($id)", ("$id", key));
        state.Transaction = tx; state.ExecuteNonQuery();
        using var revoke = Command(db, "DELETE FROM StaffSessions WHERE UserId=$id", ("$id", key));
        revoke.Transaction = tx; revoke.ExecuteNonQuery();
        OrderStore.Record(db, tx, actor.Name, $"{(id == null ? "Thêm" : "Sửa")} {username} · {input.Role} · {(input.Enabled.Value ? "Hoạt động" : "Khóa")}" +
            (id != null && input.Password != null ? " · Đặt lại mật khẩu" : ""));
        tx.Commit(); return new { Id = key };
    }
}
