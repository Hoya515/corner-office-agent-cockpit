using CornerOffice.Cockpit.Adapters.ClaudeCode;
using CornerOffice.Cockpit.Adapters.Observe;
using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Contracts;

var builder = WebApplication.CreateBuilder(args);

// Office Control Engine — localhost-only binding by default (spec security requirement).
builder.WebHost.UseUrls("http://127.0.0.1:5173");

// Office SQLite (separate from Agents Observe observe.db).
var dbPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "CornerOffice.Cockpit", "office.db");
Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
var connectionString = $"Data Source={dbPath}";

// Register the Office database as a singleton (SQLite WAL mode, single writer).
builder.Services.AddSingleton(new OfficeDatabase(connectionString));

// Durable stores and queues.
builder.Services.AddSingleton<IApprovalStore, ApprovalStore>();
builder.Services.AddSingleton<IEventStore, EventStore>();
builder.Services.AddSingleton<ICommandQueue, CommandQueue>();

// Policy engine and scheduler. A grant store is registered so that
// PermissionPolicy.EvaluateAsync performs explicit grant verification
// (fail-closed when no grants are configured) instead of taking the
// "no grant store" short-circuit path.
builder.Services.AddSingleton<IGrantStore, ProjectPolicyGrantStore>();
builder.Services.AddSingleton<PermissionPolicy>(sp =>
    new PermissionPolicy(sp.GetRequiredService<IGrantStore>()));
builder.Services.AddSingleton<Scheduler>(sp => new Scheduler(sp.GetRequiredService<OfficeDatabase>()));

// Phase 1: local foundation services.
builder.Services.AddSingleton<ProjectService>();
builder.Services.AddSingleton<EmployeeService>();
builder.Services.AddSingleton<SessionService>();
builder.Services.AddSingleton<TaskService>();
builder.Services.AddSingleton<RunService>();
builder.Services.AddSingleton<RecoveryService>(sp => new RecoveryService(
    sp.GetRequiredService<OfficeDatabase>(),
    sp.GetRequiredService<IEventStore>(),
    sp.GetRequiredService<IApprovalStore>(),
    sp.GetRequiredService<ICommandQueue>()));

// Provider adapters (telemetry-only observe; Claude Code local control).
builder.Services.AddSingleton<IProviderAdapter, ObserveAdapter>();
builder.Services.AddSingleton<IProviderAdapter, ClaudeCodeAdapter>();

builder.Services.AddControllers();

var app = builder.Build();

// --- Security middleware ---

// 1. Localhost-only: reject any non-loopback host. Defense in depth beyond UseUrls.
app.Use(async (context, next) =>
{
    var host = context.Request.Host.Host;
    if (!host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
        !host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
        !host.Equals("::1", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsync("Control endpoints are localhost-only.");
        return;
    }
    await next();
});

// 2. Origin/CSRF protection for browser clients.
//    Reject cross-origin requests to mutating endpoints (POST/PUT/DELETE/PATCH)
//    unless they carry a matching Origin or same-origin Referer.
//    GET/HEAD/OPTIONS are read-only and exempt.
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method) ||
        HttpMethods.IsHead(context.Request.Method) ||
        HttpMethods.IsOptions(context.Request.Method))
    {
        await next();
        return;
    }

    var origin = context.Request.Headers.Origin.ToString();
    var referer = context.Request.Headers.Referer.ToString();
    var host = context.Request.Host.Host;

    bool sameOrigin =
        !string.IsNullOrEmpty(origin) &&
        (origin.Equals($"http://{host}", StringComparison.OrdinalIgnoreCase) ||
         origin.Equals($"http://{host}:5173", StringComparison.OrdinalIgnoreCase));

    bool sameReferer =
        !string.IsNullOrEmpty(referer) &&
        (referer.StartsWith($"http://{host}/", StringComparison.OrdinalIgnoreCase) ||
         referer.StartsWith($"http://{host}:5173/", StringComparison.OrdinalIgnoreCase));

    if (!sameOrigin && !sameReferer)
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsync("Cross-origin request blocked; missing matching Origin or Referer.");
        return;
    }

    await next();
});

// 3. Per-install authorization placeholder.
//    Spec: "per-install authorization for control endpoints" is enforced at the
//    deployment layer. That layer is not yet implemented in this tree. All control
//    endpoints currently proceed past the middleware above; Phase 1 must add the
//    per-install authorization check here before exposing mutating endpoints to
//    any caller beyond the local operator.

app.MapControllers();

var probe = app.Services.GetRequiredService<IEnumerable<IProviderAdapter>>();
foreach (var adapter in probe)
{
    await adapter.ProbeHealthAsync();
}

app.Run();
