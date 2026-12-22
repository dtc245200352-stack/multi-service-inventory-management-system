using Microsoft.AspNetCore.Server.Kestrel.Core;
using Stockflow.InventoryService;
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
{
    var grpcPort = builder.Configuration.GetValue("GrpcPort", 5182);
    if (builder.Configuration.GetValue<bool>("ContainerNetwork"))
        options.ListenAnyIP(grpcPort, listener => listener.Protocols = HttpProtocols.Http2);
    else
        options.ListenLocalhost(grpcPort, listener => listener.Protocols = HttpProtocols.Http2);
    options.ListenLocalhost(builder.Configuration.GetValue("HealthPort", 5181), listener => listener.Protocols = HttpProtocols.Http1);
});
if (string.IsNullOrWhiteSpace(builder.Configuration["InternalServiceKey"]) || builder.Configuration["InternalServiceKey"]!.Length < 32)
    throw new InvalidOperationException("InternalServiceKey must have at least 32 characters. Use scripts/run.py for local setup.");
builder.Services.AddGrpc(options => options.Interceptors.Add<ServiceKeyInterceptor>()); builder.Services.AddSingleton<InventoryStore>();
var app = builder.Build(); app.Services.GetRequiredService<InventoryStore>();
app.MapGrpcService<InventoryGrpc>();
app.MapGet("/health", () => new { service = "Inventory.Service", status = "alive", database = "inventory.db", transport = "gRPC HTTP/2" });
app.Run();
