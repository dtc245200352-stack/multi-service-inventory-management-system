using Grpc.Core;

namespace Stockflow.Orders;

public sealed partial class OrderStore
{
    // Negative schedule means operator intervention. A zero schedule remains immediately due.
    public void Defer(string id, bool refund, RpcException error, int attempts = 0)
    {
        var pause = error.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument
            or StatusCode.FailedPrecondition or StatusCode.AlreadyExists or StatusCode.PermissionDenied
            or StatusCode.Unauthenticated or StatusCode.Unimplemented;
        var reason = pause
            ? "Tạm dừng tự động. " + (error.StatusCode is StatusCode.FailedPrecondition or StatusCode.NotFound
                ? error.Status.Detail : "Cần quản trị viên kiểm tra giao dịch.")
            : refund ? "Đang chờ kho xác nhận hoàn hàng." : "Chưa xác nhận được tồn kho. Hệ thống sẽ thử lại.";
        var now = Now;
        var next = pause ? -1L : now + (refund ? 5000 : Math.Min(30000, 1000 << Math.Min(attempts, 5)));
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var update = Command(db, refund
            ? "UPDATE Cancellations SET Message=$reason,NextAttemptAt=$next,UpdatedAt=$now WHERE OrderId=$id AND Status='Cancelling' AND NextAttemptAt>=0"
            : "UPDATE Orders SET Attempts=Attempts+1,Reason=$reason,NextAttemptAt=$next,UpdatedAt=$now WHERE Id=$id AND Status='Pending' AND NextAttemptAt>=0",
            ("$reason", reason), ("$now", now), ("$next", next), ("$id", id));
        update.Transaction = tx;
        if (update.ExecuteNonQuery() != 1) return;
        using var issue = Command(db, """
            INSERT INTO RecoveryFailures(OrderId,Phase,Code,Failures) VALUES($id,$phase,$code,1)
            ON CONFLICT(OrderId,Phase) DO UPDATE SET Code=excluded.Code,Failures=Failures+1
            """, ("$id", id), ("$code", error.StatusCode.ToString()), ("$phase", refund ? "Cancelling" : "Pending"));
        issue.Transaction = tx;
        issue.ExecuteNonQuery();
        tx.Commit();
    }

    public object Waiting()
    {
        using var db = Open();
        using var cmd = Command(db, """
            SELECT o.Id,o.Status,o.Reason,o.NextAttemptAt,o.UpdatedAt,COALESCE(f.Code,''),COALESCE(f.Failures,0),
                   CASE WHEN o.Status='Pending' THEN o.CreatedAt ELSE COALESCE(
                   (SELECT MIN(CreatedAt) FROM OrderEvents WHERE OrderId=o.Id AND Status='Cancelling'),o.UpdatedAt) END AS Since
            FROM OrderViewData o LEFT JOIN RecoveryFailures f ON f.OrderId=o.Id AND f.Phase=o.Status
            WHERE o.Status IN ('Pending','Cancelling') ORDER BY (o.NextAttemptAt<0) DESC,Since
            """);
        using var reader = cmd.ExecuteReader();
        var list = new List<object>();
        while (reader.Read())
        {
            var since = reader.GetInt64(7);
            var next = reader.GetInt64(3);
            list.Add(new { Id = reader.GetString(0), Status = reader.GetString(1), Reason = reader.GetString(2),
                NextAttemptAt = next, Paused = next < 0, UpdatedAt = reader.GetInt64(4), Code = reader.GetString(5),
                Failures = reader.GetInt32(6), CreatedAt = since, Overdue = Now - since >= 60000 });
        }
        return list;
    }

    public void ScheduleRetry(string id, string actor)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var change = Command(db, """
            UPDATE Orders SET NextAttemptAt=0,Reason='Đã yêu cầu thử lại.' WHERE Id=$id AND Status='Pending' AND NextAttemptAt<>0;
            UPDATE Cancellations SET NextAttemptAt=0,Message='Đã yêu cầu hoàn kho lại.' WHERE OrderId=$id AND Status='Cancelling' AND NextAttemptAt<>0;
            """, ("$id", id));
        change.Transaction = tx;
        if (change.ExecuteNonQuery() == 0) throw new BusinessError(409, "Đơn đã xử lý hoặc đang chờ thử lại.");
        Record(db, tx, actor, "Yêu cầu thử lại đơn #" + id);
        tx.Commit();
    }
}
