using CornerOffice.Cockpit.Engine;
using CornerOffice.Cockpit.Adapters.ClaudeCode;
using CornerOffice.Cockpit.Adapters.Observe;
using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Contracts;

var builder = WebApplication.CreateBuilder(args);
var access = new LocalAccess(Environment.GetEnvironmentVariable("CORNER_OFFICE_ACCESS_TOKEN"));

// Office Control Engine — localhost-only binding by default (spec security requirement).
builder.WebHost.ConfigureKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 5173));

// Office SQLite (separate from Agents Observe observe.db).
var dbPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "CornerOffice.Cockpit", "office.db");
var overridePath = Environment.GetEnvironmentVariable("CORNER_OFFICE_DB_PATH");
if (!string.IsNullOrWhiteSpace(overridePath))
{
    if (!Path.IsPathFullyQualified(overridePath)) throw new InvalidOperationException("CORNER_OFFICE_DB_PATH must be absolute.");
    dbPath = Path.GetFullPath(overridePath);
}
Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
var connectionString = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();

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

// Fail closed before controller or database access.
app.Use((context, next) => access.InvokeAsync(context, next));

app.MapControllers();

var probe = app.Services.GetRequiredService<IEnumerable<IProviderAdapter>>();
foreach (var adapter in probe)
{
    await adapter.ProbeHealthAsync();
}

app.Run();
