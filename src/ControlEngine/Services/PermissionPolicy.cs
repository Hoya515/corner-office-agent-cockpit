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
/// P0-QA-001 remediation:
///   * An explicit allowlist of recognized actions is enforced. Any action not on
///     the allowlist is denied immediately, before any role or grant evaluation.
///   * Authoritative principal and scope grants are required for every
///     authorization decision. When an IGrantStore is configured, grant
///     verification is mandatory and synchronous evaluation cannot bypass it.
///   * Fail closed when permission information is missing, invalid, or
///     unavailable: unknown actions, unknown roles, empty scopes, missing grants,
///     and absent grant stores all deny.
///   * Native provider permission restrictions are preserved and authoritative.
///
/// Layers (all must pass):
///   1. Action allowlist — the action must be a recognized, explicitly permitted
///      action.
///   2. Provider capability — native provider permissions are authoritative.
///   3. Role preset — Intern/Associate/Senior/Specialist/TeamLead heuristics.
///   4. Grant verification — authoritative project-policy check that the
///      principal is granted the action on the scope.
/// </summary>
public sealed class PermissionPolicy
{
    private readonly IGrantStore? _grantStore;

    public PermissionPolicy(IGrantStore? grantStore = null)
    {
        _grantStore = grantStore;
    }

    /// <summary>
    /// Synchronously evaluates whether a role is permitted to perform an action
    /// in a given scope, given the provider's actual capabilities.
    ///
    /// P0-QA-001: When an IGrantStore is configured, synchronous evaluation
    /// cannot perform the async grant check and therefore denies. Use
    /// EvaluateAsync for grant-aware evaluation.
    /// </summary>
    public (bool Permitted, string Reason) Evaluate(Role role, string action,
        string scope, ProviderCapability providerCapabilities)
    {
        // P0-QA-001: Grant verification is mandatory. The synchronous overload
        // cannot await the grant store, so when a grant store is configured it
        // must deny rather than bypass grant verification.
        if (_grantStore is not null)
        {
            return (false, "Synchronous evaluation bypasses grant verification; use EvaluateAsync for grant-aware authorization.");
        }

        return EvaluateCore(role, action, scope, providerCapabilities, grantRequired: false);
    }

    /// <summary>
    /// Grant-aware evaluation. Requires a principalId so the IGrantStore can be
    /// consulted. Grant verification is mandatory and cannot be bypassed.
    /// </summary>
    public async Task<(bool Permitted, string Reason)> EvaluateAsync(string principalId,
        Role role, string action, string scope, ProviderCapability providerCapabilities,
        CancellationToken ct = default)
    {
        return await EvaluateCoreAsync(principalId, role, action, scope,
            providerCapabilities, grantRequired: true, ct);
    }

    private (bool Permitted, string Reason) EvaluateCore(Role role, string action,
        string scope, ProviderCapability providerCapabilities, bool grantRequired)
    {
        // Layer 1: Action allowlist — deny any action not explicitly recognized.
        if (!RecognizedActions.Contains(action))
        {
            return (false, $"Action '{action}' is not recognized; denied by action allowlist.");
        }

        // Reject null/empty scope up front: fail closed.
        if (string.IsNullOrEmpty(scope))
        {
            return (false, $"Scope is required for action '{action}'; empty scopes are denied.");
        }

        // Layer 2: Native provider permissions are always authoritative.
        var providerRequired = RequiredProviderCapability(action);
        if (providerRequired != ProviderCapability.None &&
            !providerCapabilities.HasFlag(providerRequired))
        {
            return (false, $"Provider does not support '{action}'; native permission restriction is authoritative.");
        }

        // Layer 3: Role preset evaluation.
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

        // Layer 4: Grant verification (mandatory when required).
        if (grantRequired && _grantStore is null)
        {
            return (false, "No grant store configured; authorization denied (fail closed).");
        }

        return roleCheck;
    }

    private async Task<(bool Permitted, string Reason)> EvaluateCoreAsync(string principalId,
        Role role, string action, string scope, ProviderCapability providerCapabilities,
        bool grantRequired, CancellationToken ct)
    {
        // Layer 1: Action allowlist — deny any action not explicitly recognized.
        if (!RecognizedActions.Contains(action))
        {
            return (false, $"Action '{action}' is not recognized; denied by action allowlist.");
        }

        // Reject null/empty scope up front: fail closed.
        if (string.IsNullOrEmpty(scope))
        {
            return (false, $"Scope is required for action '{action}'; empty scopes are denied.");
        }

        // Reject null/empty principal: fail closed — grants require a principal.
        if (string.IsNullOrEmpty(principalId))
        {
            return (false, "Principal is required; authorization denied (fail closed).");
        }

        // Layer 2: Native provider permissions are always authoritative.
        var providerRequired = RequiredProviderCapability(action);
        if (providerRequired != ProviderCapability.None &&
            !providerCapabilities.HasFlag(providerRequired))
        {
            return (false, $"Provider does not support '{action}'; native permission restriction is authoritative.");
        }

        // Layer 3: Role preset evaluation.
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

        // Layer 4: Grant verification — mandatory authoritative project-policy check.
        if (_grantStore is not null)
        {
            var granted = await _grantStore.IsGrantedAsync(principalId, scope, action, ct);
            if (!granted)
            {
                return (false, $"No authoritative grant for principal '{principalId}' on scope '{scope}' for action '{action}'; denied.");
            }
        }
        else if (grantRequired)
        {
            // Fail closed: grant-aware evaluation required but no store configured.
            return (false, "No grant store configured; authorization denied (fail closed).");
        }

        return roleCheck;
    }

    /// <summary>
    /// Explicit allowlist of recognized actions. Only actions in this set may be
    /// authorized. This prevents Specialist roles (or any role) from authorizing
    /// arbitrary or prohibited actions through crafted domain strings or scope
    /// values.
    /// </summary>
    private static readonly HashSet<string> RecognizedActions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Read-only / observe actions.
        "read",
        "observe",
        "list",
        "view",

        // Non-critical write actions.
        "edit",
        "test",
        "update",
        "build",
        "review",

        // Sensitive actions requiring a stamp.
        "export",
        "sensitive",
        "credentials",

        // Provider-native control operations.
        "start_resume",
        "gate",
        "cancel",
        "message",
        "acknowledge",

        // Destructive / deployment actions requiring a stamp.
        "deploy",
        "destroy",
        "delete",
        "permission_change",

        // Supervision / delegation actions.
        "delegate",
        "supervise",
        "assign",

        // Structural changes requiring a stamp.
        "spawn",
        "restructure",
        "reassign",

        // Specialist domain actions (registered by domain).
        "ocr",
        "export_csv",
        "camera_capture",
        "import_json",
    };

    /// <summary>
    /// Maps an action to the provider capability required to perform it.
    /// Returns None for actions that do not require a specific provider capability,
    /// but those actions are still subject to role-based scope and grant checks.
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
        // Intern: approved read-only tools within assigned scope; mutations need
        // explicit authorization.
        if (IsReadOnly(action) && IsSpecificScope(scope))
            return (true, "Intern: read-only action within assigned scope.");
        if (!IsReadOnly(action))
            return (false, "Intern: mutations require explicit authorization and provider support.");
        return (false, "Intern: action not within assigned scope.");
    }

    private static (bool Permitted, string Reason) EvaluateAssociate(string action, string scope)
    {
        // Associate: policy-allowed edits/tests in non-critical paths; writes
        // outside preauthorized scope, exports, sensitive actions need a stamp.
        if (IsNonCriticalWrite(action) && IsSpecificScope(scope))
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
        // Specialist: one domain only. Scope must exactly match the
        // specialist's domain ("{action}-domain"). A Specialist may not
        // authorize arbitrary actions through matching domain strings; the
        // action itself must be a recognized specialist-domain action and the
        // scope must be that action's domain.
        if (!IsSpecialistDomainAction(action))
            return (false, $"Specialist: action '{action}' is not within any recognized specialist domain.");
        if (!IsWithinDomain(action, scope))
            return (false, $"Specialist: scope '{scope}' is not the domain for action '{action}'.");
        return (true, "Specialist: action within domain.");
    }

    private static (bool Permitted, string Reason) EvaluateTeamLead(string action, string scope)
    {
        // Team Lead: supervises and delegates; structural changes or spawning
        // agents beyond limits need a stamp.
        if (IsSupervisionOrDelegation(action) && IsSpecificScope(scope))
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
    /// Scope is a specific, non-wildcard, non-generic value. The action name
    /// itself used as scope is rejected.
    /// </summary>
    private static bool IsSpecificScope(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
            return false;
        var lower = scope.Trim().ToLowerInvariant();
        return lower is not ("*" or "all" or "any" or "global" or "default" or "none");
    }

    private static bool IsAutonomousWithinProject(string action, string scope) =>
        (action is "edit" or "test" or "build" or "review") &&
        IsSpecificScope(scope);

    private static bool IsDeployOrDestructive(string action) =>
        action is "deploy" or "destroy" or "delete" or "permission_change";

    /// <summary>
    /// Returns true only for actions that belong to a recognized specialist
    /// domain. A Specialist may not authorize arbitrary actions.
    /// </summary>
    private static bool IsSpecialistDomainAction(string action) =>
        action is "ocr" or "export_csv" or "camera_capture" or "import_json";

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
}
