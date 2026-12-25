using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Grpc.Core.Interceptors;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Grpc.Core;
using Grpc.Net.Client;
using Stockflow.Contracts;
using Stockflow.Orders;
var builder = WebApplication.CreateBuilder(args);
var host = builder.Configuration.GetValue<bool>("ContainerNetwork") ? "0.0.0.0" : "localhost";
builder.WebHost.UseUrls($"http://{host}:{builder.Configuration.GetValue("Port", 5180)}");
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 128 * 1024);
builder.Services.AddProblemDetails();
var keyDirectory = Path.Combine(Path.GetFullPath(builder.Configuration["DataDirectory"] ?? "data"), "keys");
Directory.CreateDirectory(keyDirectory);
if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(keyDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keyDirectory)).SetApplicationName("Stockflow");
builder.Services.AddAntiforgery(o => { o.HeaderName = "X-CSRF-TOKEN"; o.Cookie.Name = "Stockflow.Csrf"; o.Cookie.SameSite = SameSiteMode.Strict; });
builder.Services.AddSingleton<AuthStore>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o => {
    o.Cookie.Name = "Stockflow.Session"; o.Cookie.HttpOnly = true; o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return ctx.Response.WriteAsJsonAsync(new { title = "Vui lòng đăng nhập." }); };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return ctx.Response.WriteAsJsonAsync(new { title = "Tài khoản không có quyền thực hiện thao tác này." }); };
    o.Events.OnValidatePrincipal = ctx => {
        var session = ctx.Principal?.FindFirst("session")?.Value ?? "";
        var user = ctx.HttpContext.RequestServices.GetRequiredService<AuthStore>().Session(session);
        if (user is null) ctx.RejectPrincipal(); else ctx.ReplacePrincipal(AuthStore.Principal(user, session));
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization(o => {
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    o.AddPolicy("AdminOnly", p => p.RequireRole("Admin"));
    o.AddPolicy("Catalog", p => p.RequireRole("Admin", "Warehouse"));
    o.AddPolicy("Stock", p => p.RequireRole("Admin", "Warehouse"));
    o.AddPolicy("Sales", p => p.RequireRole("Admin", "Sales"));
});
var serviceKey = builder.Configuration["InternalServiceKey"];
if (string.IsNullOrWhiteSpace(serviceKey) || serviceKey.Length < 32) throw new InvalidOperationException("InternalServiceKey must have at least 32 characters.");
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow);
builder.Services.AddSingleton(GrpcChannel.ForAddress(builder.Configuration["InventoryUrl"] ?? "http://localhost:5182"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Telemetry>();
builder.Services.AddSingleton<InventoryCircuitBreaker>();
builder.Services.AddSingleton(sp => new Inventory.InventoryClient(sp.GetRequiredService<GrpcChannel>()
    .Intercept(sp.GetRequiredService<Telemetry>(), sp.GetRequiredService<InventoryCircuitBreaker>(), new ServiceKeyClientInterceptor(serviceKey))));
builder.Services.AddSingleton<ServiceMonitor>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ServiceMonitor>());
builder.Services.AddSingleton<OrderStore>(); builder.Services.AddSingleton<OrderProcessor>(); builder.Services.AddHostedService<OrderRecovery>();
var app = builder.Build(); app.Services.GetRequiredService<OrderStore>(); app.Services.GetRequiredService<AuthStore>();
app.UseExceptionHandler();
app.Use(app.Services.GetRequiredService<Telemetry>().Track);
app.MapGet("/system/traces", (Telemetry traces) => traces.Read()).RequireAuthorization("AdminOnly");
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers.XContentTypeOptions = "nosniff";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; frame-ancestors 'none'; base-uri 'self'";
    ctx.Response.Headers.CacheControl = "no-store";
    // Reject cross-origin browser writes as an additional defense alongside CSRF tokens.
    if (ctx.Request.Method is "POST" or "PATCH" && ctx.Request.Headers.TryGetValue("Origin", out var origin) && !string.Equals(origin, $"{ctx.Request.Scheme}://{ctx.Request.Host}", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.StatusCode = 403; return;
    }
    try { await next(); }
    catch (BusinessError e) { await Results.Problem(statusCode: e.Status, title: e.Message).ExecuteAsync(ctx); }
    catch (RpcException ex)
    {
        var status = ex.StatusCode switch { StatusCode.InvalidArgument => 400, StatusCode.NotFound => 404, StatusCode.AlreadyExists or StatusCode.Aborted or StatusCode.FailedPrecondition => 409, _ => 503 };
        await Results.Problem(statusCode: status, title: status == 503 ? "Inventory Service chưa sẵn sàng. Hãy thử lại." : ex.Status.Detail).ExecuteAsync(ctx);
    }
});
app.UseDefaultFiles(); app.UseStaticFiles();
app.UseAuthentication(); app.UseAuthorization();
app.Use(async (ctx, next) => {
    // A different tab may have switched the shared session cookie to another staff member.
    // Identity and permissions still come exclusively from the authenticated session.
    if (ctx.User.Identity?.IsAuthenticated == true &&
        ctx.Request.Headers.TryGetValue("X-Stockflow-User", out var expected) &&
        !string.Equals(expected, ctxUserId(ctx), StringComparison.Ordinal))
    {
        await Results.Problem(statusCode: 401, title: "Tài khoản đã thay đổi ở thẻ khác. Tải lại trang để cập nhật.").ExecuteAsync(ctx);
        return;
    }
    if (ctx.Request.Method is "POST" or "PATCH" or "PUT" or "DELETE") {
        try { await ctx.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx); }
        catch (AntiforgeryValidationException) { await Results.Problem(statusCode: 400, title: "Phiên xác nhận không hợp lệ. Tải lại trang rồi thử lại.").ExecuteAsync(ctx); return; }
    }
    await next();
});
app.MapGet("/auth/csrf", (HttpContext ctx, IAntiforgery antiforgery) => Results.Ok(new { token = antiforgery.GetAndStoreTokens(ctx).RequestToken })).AllowAnonymous();
app.MapPost("/auth/login", async (LoginInput input, HttpContext ctx, AuthStore store) => {
    var username = input.Username?.Trim().ToLowerInvariant() ?? ""; var password = input.Password ?? "";
    var login = username.Length is >= 1 and <= 40 && password.Length is >= 1 and <= 128
        ? store.Login(username, password) : null;
    if (login is null) return Results.Problem(statusCode: 401, title: "Tên đăng nhập hoặc mật khẩu không đúng.");
    var oldSession = ctx.User.FindFirst("session")?.Value; if (oldSession is not null) store.Revoke(oldSession);
    await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AuthStore.Principal(login.User, login.SessionId));
    return Results.Ok(login.User);
}).AllowAnonymous();
app.MapGet("/auth/me", (HttpContext ctx) => Results.Ok(new { Id = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value, Username = ctx.User.Identity!.Name, Role = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.Role)!.Value }));
app.MapPost("/auth/logout", async (HttpContext ctx, AuthStore store) => {
    store.Revoke(ctx.User.FindFirst("session")!.Value); await ctx.SignOutAsync(); return Results.Ok(new { signedOut = true });
});
app.MapPost("/auth/password", async (PasswordChangeInput input, HttpContext ctx, AuthStore store) => {
    if (input.CurrentPassword is null || input.CurrentPassword.Length is < 1 or > 128 ||
        input.NewPassword is null || input.NewPassword.Length is < 12 or > 128 ||
        string.IsNullOrWhiteSpace(input.NewPassword) || input.NewPassword == input.CurrentPassword)
        return Results.Problem(statusCode: 400, title: "Mật khẩu mới cần 12–128 ký tự, không chỉ gồm khoảng trắng và phải khác mật khẩu hiện tại.");
    if (!store.ChangePassword(ctx.User.FindFirst("session")!.Value, input.CurrentPassword, input.NewPassword))
        return Results.Problem(statusCode: 400, title: "Mật khẩu hiện tại không đúng hoặc phiên đăng nhập không còn hợp lệ.");
    await ctx.SignOutAsync();
    return Results.Ok(new { signedOut = true, message = "Đã đổi mật khẩu và đăng xuất mọi phiên của tài khoản." });
});
app.MapGet("/health", () => new { service = "Orders.Service", status = "alive", database = "orders.db" }).AllowAnonymous();
app.MapGet("/health/ready", async (Inventory.InventoryClient inventory, CancellationToken ct) =>
{
    await inventory.PingAsync(new(), deadline: DateTime.UtcNow.AddSeconds(2), cancellationToken: ct);
    return Results.Ok(new { status = "ready", inventory = "connected via gRPC" });
}).AllowAnonymous();
app.MapGet("/products", async (Inventory.InventoryClient inventory, CancellationToken ct) =>
{
    var result = await inventory.ListProductsAsync(new(), deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
    return Results.Ok(result.Products.Select(ProductView));
});
app.MapGet("/products/{id:guid}/movements", async (Guid id, int? page, int? pageSize, Inventory.InventoryClient inventory, CancellationToken ct) =>
{
    var result = await inventory.ListStockMovementsAsync(new() { ProductId = id.ToString(), Page = page ?? 1, PageSize = pageSize ?? 10 },
        deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
    return Results.Ok(new { Items = result.Items.Select(m => new { m.Id, m.Delta, m.OrderId, m.Reason, m.CreatedAt, ActorId = m.Actor?.Id ?? "", ActorName = m.Actor?.Name ?? "" }), result.Total, result.Page, result.PageSize });
});
app.MapPost("/products", async (ProductInput input, HttpContext context, Inventory.InventoryClient inventory, CancellationToken ct) =>
{
    var product = await inventory.CreateProductAsync(new() { Sku = input.Sku ?? "", Name = input.Name ?? "", PriceVnd = input.PriceVnd, InitialStock = input.InitialStock, CategoryId = input.CategoryId ?? "", Unit = input.Unit ?? "", Image = input.Image ?? "", Actor = ActorFrom(context) }, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
    return Results.Created("/products", ProductView(product));
}).RequireAuthorization("Catalog");
app.MapPatch("/products/{id:guid}/stock", async (Guid id, AdjustmentInput input, HttpContext context, Inventory.InventoryClient inventory, CancellationToken ct) =>
{
    var product = await inventory.AdjustStockAsync(new() { ProductId = id.ToString(), Delta = input.Delta, ExpectedVersion = input.Version, Reason = input.Reason ?? "", Actor = ActorFrom(context) }, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
    return Results.Ok(ProductView(product));
}).RequireAuthorization("Stock");
app.MapPatch("/products/{id:guid}", async (Guid id, EditProductInput input, HttpContext context, Inventory.InventoryClient inventory, CancellationToken ct) => {
    var update = new ProductUpdate { ProductId = id.ToString(), Name = input.Name ?? "", PriceVnd = input.PriceVnd, IsActive = input.IsActive, ExpectedVersion = input.Version, Actor = ActorFrom(context) };
    if (input.CategoryId != null) update.CategoryId = input.CategoryId;
    if (input.Unit != null) update.Unit = input.Unit;
    if (input.Image != null) update.Image = input.Image;
    var product = await inventory.UpdateProductAsync(update, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
    return Results.Ok(ProductView(product));
}).RequireAuthorization("Catalog");
app.MapPost("/orders", async (CreateOrder input, HttpContext context, OrderStore store, OrderProcessor processor) =>
{
    var customer = input.CustomerName?.Trim(); var key = context.Request.Headers["Idempotency-Key"].ToString();
    if (string.IsNullOrEmpty(customer) || customer.Length is < 2 or > 100 || input.Items is null || input.Items.Count is < 1 or > 50 || input.Items.Any(i => i is null || !Guid.TryParse(i.ProductId, out _) || i.Quantity is < 1 or > 1000))
        return Results.Problem(statusCode: 400, title: "Tên khách cần 2–100 ký tự; đơn cần 1–50 sản phẩm, số lượng mỗi dòng 1–1000.");
    if (key.Length is < 8 or > 100 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        return Results.Problem(statusCode: 400, title: "Cần Idempotency-Key từ 8–100 ký tự chữ, số, dấu - hoặc _.");
    if (input.Items.Any(i => i.ExpectedPriceVnd is < 0 or > 1000000000000))
        return Results.Problem(statusCode: 400, title: "Giá xác nhận không hợp lệ.");
    var items = input.Items.Select(i => new OrderItem(Guid.Parse(i.ProductId).ToString(), i.Quantity, i.ExpectedPriceVnd)).OrderBy(i => i.ProductId, StringComparer.Ordinal).ToList();
    if (items.Select(i => i.ProductId).Distinct().Count() != items.Count) return Results.Problem(statusCode: 400, title: "Không được lặp sản phẩm trong một đơn.");
    var customerId = input.CustomerId ?? "";
    var canonical = customerId == "" ? JsonSerializer.Serialize(new { customer, items }) : JsonSerializer.Serialize(new { customer, items, customerId });
    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    // Scope idempotency to the authenticated staff account.
    key = ctxUserId(context) + ":" + key;
    var result = store.Create(key, hash, customer, items, ctxUserId(context), context.User.Identity!.Name!, customerId);
    if (result.Conflict) return Results.Problem(statusCode: 409, title: "Idempotency-Key đã được dùng cho nội dung khác.");
    System.Diagnostics.Activity.Current?.SetTag("order.id", result.Id);
    await processor.Process(result.Id, context.RequestAborted);
    var order = store.Get(result.Id)!;
    context.Response.Headers.Location = "/orders/" + order.Id;
    return Results.Json(order, statusCode: order.Status == "Pending" ? 202 : result.Created ? 201 : 200);
}).RequireAuthorization("Sales");
app.MapGet("/orders/{id:guid}", (Guid id, OrderStore store) => store.Get(id.ToString()) is { } order ? Results.Ok(order) : Results.Problem(statusCode: 404, title: "Không tìm thấy đơn hàng."));
app.MapGet("/orders/search", (string? q, string? status, int? page, int? pageSize, string? sort, OrderStore store) =>
{
    var query = q?.Trim() ?? ""; var state = status?.Trim() ?? "";
    var number = page ?? 1; var size = pageSize ?? 10;
    if (sort is not (null or "newest" or "oldest") || query.Length > 100 || state is not ("" or "Pending" or "Accepted" or "Rejected" or "Cancelling" or "Cancelled") || number is < 1 or > 1000000 || size is < 1 or > 100)
        return Results.Problem(statusCode: 400, title: "Bộ lọc không hợp lệ. Từ khóa tối đa 100 ký tự; trang 1–1000000, kích thước 1–100.");
    return Results.Ok(store.Search(query, state, number, size, sort == "oldest"));
});
app.MapGet("/orders/{id:guid}/events", (Guid id, OrderStore store) => store.Get(id.ToString()) is null ? Results.NotFound() : Results.Ok(store.Events(id.ToString())));
app.MapGet("/products/{id:guid}/events", async (Guid id, int? page, int? pageSize, Inventory.InventoryClient inventory, CancellationToken ct) => {
    var result = await inventory.ListProductEventsAsync(new() { ProductId = id.ToString(), Page = page ?? 1, PageSize = pageSize ?? 10 }, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
    return Results.Ok(new { Items = result.Items.Select(e => new { e.Id, e.Action, ActorId = e.Actor?.Id ?? "", ActorName = e.Actor?.Name ?? "", e.Reason, e.CreatedAt,
        Before = e.BeforeJson.Length == 0 ? null : ProductView(Google.Protobuf.JsonParser.Default.Parse<Product>(e.BeforeJson)), After = ProductView(Google.Protobuf.JsonParser.Default.Parse<Product>(e.AfterJson)) }), result.Total, result.Page, result.PageSize });
});
app.MapGet("/dashboard", async (OrderStore store, Inventory.InventoryClient inventory, CancellationToken ct) => {
    var orders = store.Summary();
    try {
        var summary = await inventory.GetSummaryAsync(new(), deadline: DateTime.UtcNow.AddSeconds(2), cancellationToken: ct);
        return Results.Ok(new { Orders = orders, InventoryAvailable = true, Inventory = (object)new { summary.Products, summary.ActiveProducts, summary.StockUnits, summary.LowStock, summary.OutOfStock, summary.GeneratedAt, Settings = new { summary.Settings.Name, summary.Settings.Low, summary.Settings.High }, Attention = summary.Attention.Select(ProductView) } });
    } catch (RpcException) when (!ct.IsCancellationRequested) {
        return Results.Ok(new { Orders = orders, InventoryAvailable = false, Inventory = (object?)null });
    }
});
app.MapGet("/orders", (OrderStore store) => Results.Ok(store.List()));
app.MapOperations();
app.Run();
static object ProductView(Product p) => new { p.Id, p.Sku, p.Name, p.PriceVnd, p.Stock, p.Version, p.IsActive, p.CategoryId, p.Unit, p.HasImage };
static Actor ActorFrom(HttpContext ctx) => new() { Id = ctxUserId(ctx), Name = ctx.User.Identity!.Name! };
static string ctxUserId(HttpContext ctx) => ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value;
public sealed record EditProductInput(string? Name, long PriceVnd, bool IsActive, long Version, string? CategoryId = null, string? Unit = null, string? Image = null);
public sealed record ProductInput(string? Sku, string? Name, long PriceVnd, int InitialStock, string? CategoryId = null, string? Unit = null, string? Image = null);
public sealed record AdjustmentInput(int Delta, long Version, string? Reason);
