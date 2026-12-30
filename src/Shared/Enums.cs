namespace CornerOffice.Cockpit.Shared;

/// <summary>
/// Employee role presets. Effective rights = project policy ∩ actual provider permissions;
/// no role may override a native provider denial.
/// </summary>
public enum Role
{
    Intern,
    Associate,
    Senior,
    Specialist,
    TeamLead
}

/// <summary>
/// Boss red-ink stamp outcomes. Immutable once recorded against a target revision fingerprint.
/// </summary>
public enum StampOutcome
{
    Approved,
    Rejected,
    NeedsRevision
}

/// <summary>
/// Agent desk status light. Green=busy, yellow=waiting on you, red=stuck/error,
/// blue=idle/on break, gray=offline or unknown. Confirmed offline is explicitly
/// distinguished from stale/disconnected telemetry.
/// </summary>
public enum StatusLight
{
    Green,   // busy
    Yellow,  // waiting on you
    Red,     // stuck / error
    Blue,    // idle / on break
    Gray,    // offline or unknown
}

/// <summary>
/// Corner-window fleet weather.
/// </summary>
public enum FleetWeather
{
    Sunny,    // all green
    Cloudy,   // few yellow
    Stormy,   // red agents / errors / escalations
    Night,    // everyone confirmed offline / after hours
    Fog,      // telemetry stale / unavailable; silence never implies healthy
}

/// <summary>
/// Provider capability categories validated separately per adapter (start/resume, observe,
/// gate, cancel, message, acknowledgement).
/// </summary>
[Flags]
public enum ProviderCapability
{
    None = 0,
    StartResume = 1,
    Observe = 2,
    Gate = 4,
    Cancel = 8,
    Message = 16,
    Acknowledge = 32,
    All = StartResume | Observe | Gate | Cancel | Message | Acknowledge,
}

public static class RolePresets
{
    public static string Title(this Role role) => role switch
    {
        Role.Intern => "Intern",
        Role.Associate => "Associate",
        Role.Senior => "Senior",
        Role.Specialist => "Specialist",
        Role.TeamLead => "Team Lead",
        _ => role.ToString()
    };

    public static string Scope(this Role role) => role switch
    {
        Role.Intern => "approved read-only tools within assigned scope; mutations need explicit authorization",
        Role.Associate => "policy-allowed edits/tests in non-critical paths; writes outside preauthorized scope, exports, sensitive actions need a stamp",
        Role.Senior => "autonomous work within project boundaries; deploys, destructive commands, permission changes, sensitive cross-session actions need a stamp",
        Role.Specialist => "one domain; anything outside domain needs a stamp",
        Role.TeamLead => "supervises and delegates to existing approved employees; structural changes or spawning agents beyond limits need a stamp",
        _ => ""
    };
}
