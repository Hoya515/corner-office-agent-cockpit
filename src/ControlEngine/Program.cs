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

// Policy engine and scheduler.
builder.Services.AddSingleton<PermissionPolicy>();
builder.Services.AddSingleton<Scheduler>();

// Provider adapters (telemetry-only observe; Claude Code local control).
builder.Services.AddSingleton<IProviderAdapter, ObserveAdapter>();
builder.Services.AddSingleton<IProviderAdapter, ClaudeCodeAdapter>();

builder.Services.AddControllers();

var app = builder.Build();

// Localhost-only: no remote binding. Per-install authorization for control endpoints
// is enforced at the deployment layer; origin/CSRF protection applies to browser clients.
app.Use(async (context, next) =>
{
    if (!context.Request.IsHttps &&
        !context.Request.Host.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
        !context.Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsync("Control endpoints are localhost-only.");
        return;
    }
    await next();
});

app.MapControllers();

var probe = app.Services.GetRequiredService<IEnumerable<IProviderAdapter>>();
foreach (var adapter in probe)
{
    await adapter.ProbeHealthAsync();
}

app.Run();
