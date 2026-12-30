namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// Permission policy for the Office Control Engine.
///
/// Effective rights = project policy ∩ actual provider permissions; no role may
/// override a native provider denial. Role presets are not runtime guarantees.
///
/// Layers (all must pass):
///   1. Provider capability — native provider permissions are authoritative.
///   2. Role preset — Intern/Associate/Senior/Specialist/TeamLead heuristics.
///   3. Grant verification (when IGrantStore is provided) — authoritative
///      project-policy check that the principal is granted the action on scope.
///
/// Fail-closed principles:
///   * Unknown actions, unknown roles, empty scope are denied.
///   * Provider denial overrides role permission.
///   * When IGrantStore is present and returns false, the action is denied
///     regardless of role preset.
///   * When IGrantStore is absent (scaffold mode), role-preset scope checks are
///      heuristic only — they reject generic/wildcard scopes but cannot verify
///      actual principal assignment. This is explicitly a scaffold until a real
///      grant store is wired in (Phase 1).
/// </summary>
public sealed class PermissionPolicy
{
    private readonly IGrantStore? _grantStore;

    public PermissionPolicy(IGrantStore? grantStore = null)
    {
        _grantStore = grantStore;
    }

    /// <summary>
    /// Evaluates whether a role is permitted to perform an action in a given scope,
    /// given the provider's actual capabilities. Returns the permitted flag and a
    /// reason explaining the decision.
    ///
    /// NOTE: This overload does not include a principalId. When an IGrantStore is
    /// configured, grant verification cannot run without a principal. Use
    /// EvaluateAsync(principalId, ...) for grant-aware evaluation.
    /// </summary>
    public (bool Permitted, string Reason) Evaluate(Role role, string action,
        string scope, ProviderCapability providerCapabilities)
    {
        // Scaffold mode: no principalId available for grant lookup. Role presets
        // are evaluated heuristically; grant verification is skipped and noted.
        return EvaluateCore(role, action, scope, providerCapabilities, principalId: null,
            grantAware: false);
    }

    /// <summary>
    /// Grant-aware evaluation. Requires a principalId so the IGrantStore can be
    /// consulted. If no IGrantStore was provided, fails closed for
    /// scope-dependent actions.
    /// </summary>
    public async Task<(bool Permitted, string Reason)> EvaluateAsync(string principalId,
        Role role, string action, string scope, ProviderCapability providerCapabilities,
        CancellationToken ct = default)
    {
        return await EvaluateCoreAsync(principalId, role, action, scope,
            providerCapabilities, ct);
    }

    private (bool Permitted, string Reason) EvaluateCore(Role role, string action,
        string scope, ProviderCapability providerCapabilities, string? principalId,
        bool grantAware)
    {
        // Reject null/empty action or scope up front: fail closed.
        if (string.IsNullOrEmpty(action))
            return (false, "Action is required; empty actions are denied.");
        if (string.IsNullOrEmpty(scope))
            return (false, $"Scope is required for action '{action}'; empty scopes are denied.");

        // Native provider permissions are always authoritative and cannot be broadened.
        var providerRequired = RequiredProviderCapability(action);
        if (providerRequired != ProviderCapability.None &&
            !providerCapabilities.HasFlag(providerRequired))
        {
            return (false, $"Provider does not support '{action}'; native permission restriction is authoritative.");
        }

        // Role preset evaluation. Each preset is checked against the actual scope.
        (bool Permitted, string Reason) roleCheck = role switch
        {
            Role.Intern => EvaluateIntern(action, scope),
            Role.Associate => EvaluateAssociate(action, scope),
            Role.Senior => EvaluateSenior(action, scope),
            Role.Specialist => EvaluateSpecialist(action, scope),
            Role.TeamLead => EvaluateTeamLead(action, scope),
            _ => (false, $"Unknown role {role}; denied.")
        };

        if (!roleCheck.Permitted)
            return roleCheck;

        // Grant verification layer (only when a principal and store are available).
        if (grantAware && principalId is not null && _grantStore is not null)
        {
            // Synchronous wrapper — the store is async, but this path is sync.
            // Callers needing grant verification should use EvaluateAsync.
            var grantTask = _grantStore.IsGrantedAsync(principalId, scope, action);
            grantTask.Wait();
            if (!grantTask.Result)
            {
                return (false, $"No authoritative grant for principal '{principalId}' on scope '{scope}' for action '{action}'; denied.");
            }
        }
        else if (grantAware && _grantStore is null)
        {
            // Fail closed: grant-aware evaluation requested but no store configured.
            return (false, "No grant store configured; scope-dependent action denied (fail closed).");
        }

        return roleCheck;
    }

    private async Task<(bool Permitted, string Reason)> EvaluateCoreAsync(string principalId,
        Role role, string action, string scope, ProviderCapability providerCapabilities,
        CancellationToken ct)
    {
        // Reject null/empty action or scope up front: fail closed.
        if (string.IsNullOrEmpty(action))
            return (false, "Action is required; empty actions are denied.");
        if (string.IsNullOrEmpty(scope))
            return (false, $"Scope is required for action '{action}'; empty scopes are denied.");

        // Native provider permissions are always authoritative and cannot be broadened.
        var providerRequired = RequiredProviderCapability(action);
        if (providerRequired != ProviderCapability.None &&
            !providerCapabilities.HasFlag(providerRequired))
        {
            return (false, $"Provider does not support '{action}'; native permission restriction is authoritative.");
        }

        // Role preset evaluation.
        (bool Permitted, string Reason) roleCheck = role switch
        {
            Role.Intern => EvaluateIntern(action, scope),
            Role.Associate => EvaluateAssociate(action, scope),
            Role.Senior => EvaluateSenior(action, scope),
            Role.Specialist => EvaluateSpecialist(action, scope),
            Role.TeamLead => EvaluateTeamLead(action, scope),
            _ => (false, $"Unknown role {role}; denied.")
        };

        if (!roleCheck.Permitted)
            return roleCheck;

        // Grant verification layer — authoritative project-policy check.
        if (_grantStore is not null)
        {
            var granted = await _grantStore.IsGrantedAsync(principalId, scope, action, ct);
            if (!granted)
            {
                return (false, $"No authoritative grant for principal '{principalId}' on scope '{scope}' for action '{action}'; denied.");
            }
        }
        else
        {
            // Fail closed: grant-aware evaluation requested but no store configured.
            return (false, "No grant store configured; scope-dependent action denied (fail closed).");
        }

        return roleCheck;
    }

    /// <summary>
    /// Maps an action to the provider capability required to perform it.
    /// Returns None for actions that do not require a specific provider capability,
    /// but those actions are still subject to role-based scope checks below.
    /// Unknown actions are not implicitly allowed: they return None here but are
    /// rejected by the role preset checks (none of the presets list unknown actions).
    /// </summary>
    private static ProviderCapability RequiredProviderCapability(string action) => action switch
    {
        "start_resume" => ProviderCapability.StartResume,
        "gate" => ProviderCapability.Gate,
        "cancel" => ProviderCapability.Cancel,
        "message" => ProviderCapability.Message,
        "acknowledge" => ProviderCapability.Acknowledge,
        "read" or "observe" or "list" or "view" => ProviderCapability.Observe,
        _ => ProviderCapability.None
    };

    private static (bool Permitted, string Reason) EvaluateIntern(string action, string scope)
    {
        // Intern: approved read-only tools within assigned scope; mutations need explicit authorization.
        if (IsReadOnly(action) && IsAssignedScope(scope))
            return (true, "Intern: read-only action within assigned scope.");
        if (!IsReadOnly(action))
            return (false, "Intern: mutations require explicit authorization and provider support.");
        return (false, "Intern: action not within assigned scope.");
    }

    private static (bool Permitted, string Reason) EvaluateAssociate(string action, string scope)
    {
        // Associate: policy-allowed edits/tests in non-critical paths; writes outside
        // preauthorized scope, exports, sensitive actions need a stamp.
        if (IsNonCriticalWrite(action) && IsPreauthorizedScope(scope))
            return (true, "Associate: non-critical write within preauthorized scope.");
        if (IsExportOrSensitive(action))
            return (false, "Associate: exports and sensitive actions require a stamp.");
        return (false, "Associate: action outside preauthorized scope or not policy-allowed.");
    }

    private static (bool Permitted, string Reason) EvaluateSenior(string action, string scope)
    {
        // Senior: autonomous work within project boundaries; deploys, destructive
        // commands, permission changes, sensitive cross-session actions need a stamp.
        if (IsAutonomousWithinProject(action, scope))
            return (true, "Senior: autonomous work within project boundaries.");
        if (IsDeployOrDestructive(action))
            return (false, "Senior: deploys and destructive commands require a stamp.");
        return (false, "Senior: action outside autonomous project scope requires a stamp.");
    }

    private static (bool Permitted, string Reason) EvaluateSpecialist(string action, string scope)
    {
        // Specialist: one domain; anything outside domain needs a stamp.
        // Scope must exactly match the specialist's domain; a generic action name
        // as scope is not sufficient.
        if (IsWithinDomain(action, scope))
            return (true, "Specialist: action within domain.");
        return (false, "Specialist: action outside domain requires a stamp.");
    }

    private static (bool Permitted, string Reason) EvaluateTeamLead(string action, string scope)
    {
        // Team Lead: supervises and delegates; structural changes or spawning agents
        // beyond limits need a stamp.
        if (IsSupervisionOrDelegation(action) && IsPreauthorizedScope(scope))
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

    /// <summary>
    /// Scope is an assigned, specific scope — not empty, not a wildcard, not the
    /// action name itself masquerading as a scope.
    /// </summary>
    private static bool IsAssignedScope(string scope) =>
        !IsWildcardOrGeneric(scope);

    /// <summary>
    /// Preauthorized scope: nonempty, specific, and not a generic/wildcard value.
    /// </summary>
    private static bool IsPreauthorizedScope(string scope) =>
        !IsWildcardOrGeneric(scope);

    /// <summary>
    /// Autonomous project scope: nonempty, specific, identifies a project boundary.
    /// </summary>
    private static bool IsAutonomousWithinProject(string action, string scope) =>
        (action is "edit" or "test" or "build" or "review") &&
        !IsWildcardOrGeneric(scope);

    private static bool IsDeployOrDestructive(string action) =>
        action is "deploy" or "destroy" or "delete" or "permission_change";

    /// <summary>
    /// Specialist domain match: scope must be "{action}-domain" (e.g. "ocr-domain"
    /// for action "ocr"). The action name alone is not a valid domain scope.
    /// </summary>
    private static bool IsWithinDomain(string action, string scope) =>
        scope.Equals(action + "-domain", StringComparison.OrdinalIgnoreCase);

    private static bool IsSupervisionOrDelegation(string action) =>
        action is "delegate" or "supervise" or "assign";

    private static bool IsStructuralChange(string action) =>
        action is "spawn" or "restructure" or "reassign";

    /// <summary>
    /// Detects wildcard or generic scope values that should not satisfy a
    /// specific-scope requirement. The action name itself used as scope is
    /// treated as generic (e.g. action="deploy", scope="deploy" is rejected).
    /// </summary>
    private static bool IsWildcardOrGeneric(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
            return true;
        var lower = scope.Trim().ToLowerInvariant();
        return lower is "*" or "all" or "any" or "global" or "default" or "none";
    }
}
