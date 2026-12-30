namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// Permission policy for the Office Control Engine.
/// Effective rights = project policy ∩ actual provider permissions;
/// no role may override a native provider denial.
/// Role presets are not runtime guarantees.
/// </summary>
public sealed class PermissionPolicy
{
    /// <summary>
    /// Evaluates whether a role is permitted to perform an action in a given scope,
    /// given the provider's actual capabilities. Returns the permitted flag and a
    /// reason explaining the decision.
    /// </summary>
    public (bool Permitted, string Reason) Evaluate(Role role, string action,
        string scope, ProviderCapability providerCapabilities)
    {
        // Native provider permissions are always authoritative and cannot be broadened.
        var providerRequired = action switch
        {
            "start_resume" => ProviderCapability.StartResume,
            "gate" => ProviderCapability.Gate,
            "cancel" => ProviderCapability.Cancel,
            "message" => ProviderCapability.Message,
            "acknowledge" => ProviderCapability.Acknowledge,
            "observe" => ProviderCapability.Observe,
            _ => ProviderCapability.None
        };

        if (providerRequired != ProviderCapability.None &&
            !providerCapabilities.HasFlag(providerRequired))
        {
            return (false, $"Provider does not support '{action}'; native permission restriction is authoritative.");
        }

        // Role preset evaluation.
        var roleCheck = role switch
        {
            Role.Intern => EvaluateIntern(action, scope),
            Role.Associate => EvaluateAssociate(action, scope),
            Role.Senior => EvaluateSenior(action, scope),
            Role.Specialist => EvaluateSpecialist(action, scope),
            Role.TeamLead => EvaluateTeamLead(action, scope),
            _ => (false, $"Unknown role {role}.")
        };

        return roleCheck;
    }

    private static (bool Permitted, string Reason) EvaluateIntern(string action, string scope)
    {
        // Intern: approved read-only tools within assigned scope; mutations need explicit authorization.
        if (IsReadOnly(action))
            return (true, "Intern: read-only action within assigned scope.");
        return (false, "Intern: mutations require explicit authorization and provider support.");
    }

    private static (bool Permitted, string Reason) EvaluateAssociate(string action, string scope)
    {
        // Associate: policy-allowed edits/tests in non-critical paths; writes outside
        // preauthorized scope, exports, sensitive actions need a stamp.
        if (IsNonCriticalWrite(action) && IsWithinScope(scope))
            return (true, "Associate: non-critical write within preauthorized scope.");
        if (IsExportOrSensitive(action))
            return (false, "Associate: exports and sensitive actions require a stamp.");
        return (false, "Associate: action outside preauthorized scope or critical path requires a stamp.");
    }

    private static (bool Permitted, string Reason) EvaluateSenior(string action, string scope)
    {
        // Senior: autonomous work within project boundaries; deploys, destructive commands,
        // permission changes, sensitive cross-session actions need a stamp.
        if (IsAutonomousWithinProject(action, scope))
            return (true, "Senior: autonomous work within project boundaries.");
        if (IsDeployOrDestructive(action))
            return (false, "Senior: deploys and destructive commands require a stamp.");
        return (false, "Senior: action outside autonomous project scope requires a stamp.");
    }

    private static (bool Permitted, string Reason) EvaluateSpecialist(string action, string scope)
    {
        // Specialist: one domain; anything outside domain needs a stamp.
        if (IsWithinDomain(action, scope))
            return (true, "Specialist: action within domain.");
        return (false, "Specialist: action outside domain requires a stamp.");
    }

    private static (bool Permitted, string Reason) EvaluateTeamLead(string action, string scope)
    {
        // Team Lead: supervises and delegates; structural changes or spawning agents beyond
        // limits need a stamp.
        if (IsSupervisionOrDelegation(action))
            return (true, "Team Lead: supervision or delegation within limits.");
        if (IsStructuralChange(action))
            return (false, "Team Lead: structural changes or spawning beyond limits require a stamp.");
        return (false, "Team Lead: action requires a stamp.");
    }

    private static bool IsReadOnly(string action) =>
        action is "read" or "observe" or "list" or "view";

    private static bool IsNonCriticalWrite(string action) =>
        action is "edit" or "test" or "update";

    private static bool IsExportOrSensitive(string action) =>
        action is "export" or "sensitive" or "credentials";

    private static bool IsWithinScope(string scope) => !string.IsNullOrEmpty(scope);

    private static bool IsAutonomousWithinProject(string action, string scope) =>
        action is "edit" or "test" or "build" or "review" && IsWithinScope(scope);

    private static bool IsDeployOrDestructive(string action) =>
        action is "deploy" or "destroy" or "delete" or "permission_change";

    private static bool IsWithinDomain(string action, string scope) =>
        scope.Equals(action + "-domain", StringComparison.OrdinalIgnoreCase) ||
        scope.Equals(action, StringComparison.OrdinalIgnoreCase);

    private static bool IsSupervisionOrDelegation(string action) =>
        action is "delegate" or "supervise" or "assign";

    private static bool IsStructuralChange(string action) =>
        action is "spawn" or "restructure" or "reassign";
}
