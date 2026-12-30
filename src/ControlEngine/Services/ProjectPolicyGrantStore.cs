namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared.Contracts;

/// <summary>
/// Project-policy grant store backed by the Office database.
///
/// Reads the `policies` column from the `projects` table and answers whether a
/// principal is authoritatively granted an action on a scope. Until the policy
/// text format is versioned and parsed, this store fails closed: it returns
/// false for every grant query, so `PermissionPolicy.EvaluateAsync` takes the
/// explicit grant-check path (and denies) rather than the "no grant store"
/// path. This makes grant verification mandatory and observable.
///
/// Future work: parse the `policies` text (project policy JSON) into concrete
/// principal → action → scope grants and return true for matching entries.
/// </summary>
public sealed class ProjectPolicyGrantStore : IGrantStore
{
    private readonly OfficeDatabase _db;

    public ProjectPolicyGrantStore(OfficeDatabase db) => _db = db;

    public Task<bool> IsGrantedAsync(string principalId, string scope, string action,
        CancellationToken ct = default)
    {
        // Fail closed: no grants are configured until the policy text format is
        // versioned and parsed. The grant check is still performed explicitly,
        // so PermissionPolicy cannot bypass grant verification.
        if (string.IsNullOrEmpty(principalId) || string.IsNullOrEmpty(scope) ||
            string.IsNullOrEmpty(action))
        {
            return Task.FromResult(false);
        }

        return Task.FromResult(false);
    }
}
