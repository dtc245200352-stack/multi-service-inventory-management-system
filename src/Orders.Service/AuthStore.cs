using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
namespace Stockflow.Orders;

public sealed record StaffUser(string Id, string Username, string Role);
public sealed record LoginInput(string? Username, string? Password);
public sealed record PasswordChangeInput(string? CurrentPassword, string? NewPassword);
public sealed record StaffLogin(StaffUser User, string SessionId);
public sealed partial class AuthStore
{
    private readonly string connectionString;
    private readonly PasswordHasher<string> hasher = new(Options.Create(new PasswordHasherOptions { IterationCount = 210000 }));
    private readonly string dummyHash;
    public AuthStore(IConfiguration config)
    {
        var directory = Path.GetFullPath(config["DataDirectory"] ?? "data");
        Directory.CreateDirectory(directory);
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "orders.db"), DefaultTimeout = 5 }.ToString();
        dummyHash = hasher.HashPassword("dummy", Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        using var db = Open();
        using var schema = Command(db, """
            CREATE TABLE IF NOT EXISTS StaffUsers(Id TEXT PRIMARY KEY,Username TEXT NOT NULL UNIQUE,
              PasswordHash TEXT NOT NULL,Role TEXT NOT NULL CHECK(Role IN ('Admin','Warehouse','Sales')),
              FailedAttempts INTEGER NOT NULL DEFAULT 0,LockedUntil INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS StaffSessions(Id TEXT PRIMARY KEY,UserId TEXT NOT NULL REFERENCES StaffUsers(Id),ExpiresAt INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS IX_SessionExpiry ON StaffSessions(ExpiresAt);
            """);
        schema.ExecuteNonQuery();
        using var status = Command(db, "CREATE TABLE IF NOT EXISTS DisabledStaff(Id TEXT PRIMARY KEY)");
        status.ExecuteNonQuery();
        foreach (var (username, role) in new[] { ("admin", "Admin"), ("warehouse", "Warehouse"), ("sales", "Sales") })
        {
            using var exists = Command(db, "SELECT COUNT(*) FROM StaffUsers WHERE Username=$name", ("$name", username));
            if ((long)exists.ExecuteScalar()! != 0) continue;
            var password = config[$"Auth:{role}Password"];
            if (password is null || password.Length is < 12 or > 128)
                throw new InvalidOperationException($"Set Auth:{role}Password (12–128 characters) before first start, or use scripts/run.py.");
            using var insert = Command(db, "INSERT INTO StaffUsers(Id,Username,PasswordHash,Role) VALUES($id,$name,$hash,$role)",
                ("$id", Guid.NewGuid().ToString()), ("$name", username), ("$hash", hasher.HashPassword(username, password)), ("$role", role));
            insert.ExecuteNonQuery();
        }
    }
    private SqliteConnection Open() { var db = new SqliteConnection(connectionString); db.Open(); return db; }
    private static SqliteCommand Command(SqliteConnection db, string sql, params (string, object)[] values)
    {
        var command = db.CreateCommand(); command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        return command;
    }
    public StaffLogin? Login(string username, string password)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var select = Command(db, "SELECT Id,Username,PasswordHash,Role,FailedAttempts,LockedUntil FROM StaffUsers WHERE Username=$name AND Id NOT IN (SELECT Id FROM DisabledStaff)", ("$name", username)); select.Transaction = tx;
        StaffUser? user = null; string hash = dummyHash; int failures = 0; long locked = 0;
        using (var reader = select.ExecuteReader()) if (reader.Read())
        {
            user = new(reader.GetString(0), reader.GetString(1), reader.GetString(3)); hash = reader.GetString(2);
            failures = reader.GetInt32(4); locked = reader.GetInt64(5);
        }
        var result = hasher.VerifyHashedPassword(username, hash, password);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (user is null || locked > now) return null;
        if (locked != 0) failures = 0;
        var success = result != PasswordVerificationResult.Failed;
        failures = success ? 0 : failures + 1;
        using var update = Command(db, "UPDATE StaffUsers SET FailedAttempts=$fail,LockedUntil=$locked WHERE Id=$id",
            ("$id", user.Id), ("$fail", failures), ("$locked", failures >= 5 ? now + 300 : 0L)); update.Transaction = tx; update.ExecuteNonQuery();
        // Issue the session under the same write lock as credential verification.
        // Otherwise a concurrent password change could be followed by an old-password session.
        var session = success ? CreateSession(db, tx, user) : null;
        tx.Commit(); return session is null ? null : new(user, session);
    }
    private static string CreateSession(SqliteConnection db, SqliteTransaction tx, StaffUser user)
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)); var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var clean = Command(db, "DELETE FROM StaffSessions WHERE ExpiresAt <= $now", ("$now", now)); clean.Transaction = tx; clean.ExecuteNonQuery();
        using var command = Command(db, "INSERT INTO StaffSessions(Id,UserId,ExpiresAt) VALUES($id,$user,$expires)", ("$id", id), ("$user", user.Id), ("$expires", now + 28800)); command.Transaction = tx; command.ExecuteNonQuery(); return id;
    }
    public bool ChangePassword(string sessionId, string currentPassword, string newPassword)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var select = Command(db, """
            SELECT u.Id,u.Username,u.PasswordHash,u.FailedAttempts,u.LockedUntil
            FROM StaffSessions s JOIN StaffUsers u ON u.Id=s.UserId
            WHERE s.Id=$session AND s.ExpiresAt>$now AND u.Id NOT IN (SELECT Id FROM DisabledStaff)
            """, ("$session", sessionId), ("$now", now));
        select.Transaction = tx;
        string id, username, hash; int failures; long locked;
        using (var reader = select.ExecuteReader())
        {
            if (!reader.Read()) return false;
            id = reader.GetString(0); username = reader.GetString(1); hash = reader.GetString(2);
            failures = reader.GetInt32(3); locked = reader.GetInt64(4);
        }
        if (locked > now) return false;
        if (locked != 0) failures = 0;
        if (hasher.VerifyHashedPassword(username, hash, currentPassword) == PasswordVerificationResult.Failed)
        {
            failures++;
            using var failed = Command(db, "UPDATE StaffUsers SET FailedAttempts=$fail,LockedUntil=$locked WHERE Id=$id",
                ("$id", id), ("$fail", failures), ("$locked", failures >= 5 ? now + 300 : 0L));
            failed.Transaction = tx; failed.ExecuteNonQuery(); tx.Commit(); return false;
        }
        using var update = Command(db, "UPDATE StaffUsers SET PasswordHash=$hash,FailedAttempts=0,LockedUntil=0 WHERE Id=$id",
            ("$id", id), ("$hash", hasher.HashPassword(username, newPassword)));
        update.Transaction = tx; update.ExecuteNonQuery();
        using var revoke = Command(db, "DELETE FROM StaffSessions WHERE UserId=$id", ("$id", id));
        revoke.Transaction = tx; revoke.ExecuteNonQuery(); tx.Commit(); return true;
    }
    public StaffUser? Session(string id)
    {
        using var db = Open(); using var command = Command(db,
            "SELECT u.Id,u.Username,u.Role FROM StaffSessions s JOIN StaffUsers u ON u.Id=s.UserId WHERE s.Id=$id AND s.ExpiresAt>$now AND u.Id NOT IN (SELECT Id FROM DisabledStaff)",
            ("$id", id), ("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        using var reader = command.ExecuteReader(); return reader.Read() ? new(reader.GetString(0), reader.GetString(1), reader.GetString(2)) : null;
    }
    public void Revoke(string id) { using var db = Open(); using var command = Command(db, "DELETE FROM StaffSessions WHERE Id=$id", ("$id", id)); command.ExecuteNonQuery(); }
    public static ClaimsPrincipal Principal(StaffUser user, string session) => new(new ClaimsIdentity(new[] {
        new Claim(ClaimTypes.NameIdentifier,user.Id), new Claim(ClaimTypes.Name,user.Username),
        new Claim(ClaimTypes.Role,user.Role), new Claim("session",session)
    }, "Cookies"));
}
