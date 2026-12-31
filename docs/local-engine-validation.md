# Local engine validation (stabilization candidate)

This is a developer handoff, not an independent QA stamp or a Phase 0 exit decision.

## Safe local startup

Requirements: Windows, .NET 9 SDK/runtime, terminal. Keep the engine on loopback. Use a unique disposable absolute database path for smoke tests. The engine requires a secret at launch; do not commit it, put it in URLs, or share it. For development, generate the secret in the current process using a cryptographically secure random generator. The local HTTP API requires an Authorization bearer header for every request. The browser UI and persistent per-install credential provisioning are not delivered in this branch; a local secret is not a multi-user identity or a GitHub authorization grant.

PowerShell 5.1-compatible example (run from the repository root, no actual secret embedded):

    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    $env:CORNER_OFFICE_ACCESS_TOKEN = [Convert]::ToBase64String($bytes)
    $env:CORNER_OFFICE_DB_PATH = Join-Path (Get-Location) "local-smoke/office.db"
    dotnet run --project src/ControlEngine --configuration Release --no-launch-profile

Shut down with Ctrl+C. Clear the two process environment variables when finished. For a client in the same process environment, send Authorization: Bearer followed by the generated secret; never log the header. The engine listens at http://127.0.0.1:5173. An unauthenticated request must return 401; a wrong browser origin must return 403. The launch command does not start or control Claude or Codex agents.

## Acceptance status and scope

- P0-01: pinned upstream baseline remains documented in the roadmap; live Agents Observe schema/event integration is not validated.
- P0-02: Windows .NET SDK 9.0.321 tested using an isolated database, local authenticated project create/list, rejected unauthorized and cross-origin requests. Clean installer and live telemetry setup remain unverified.
- P0-03/P0-04: provider-native start/resume, gating, interrupt, messages and telemetry ingestion are not implemented or validated. Keep unsupported controls disabled. Hosted ChatGPT remains a manual GitHub handoff.
- P0-05: GitHub PR creation demonstrated; distinct authenticated review identity, required checks and exact-head merge enforcement remain to be confirmed. Manual Owner merge only.
- P0-06: local API access requires an operator secret supplied at process startup; no remote exposure or autonomous agent mutation is approved. Conflicting approval evidence fails closed until trusted reconciliation is implemented. Existing pre-repair verified command records have no reliable provenance; the one-time repair conservatively preserves them as uncertain and requires operator review. No external effect is replayed as a result of this migration.
- P0-07: .NET 9/SQLite engine remains the baseline; UI and provider-control integrations are not implemented. Real filesystem aliases, worktree containment, provider execution, local credential provisioning and a multi-user authorization model remain excluded pending validation.

No Phase 1+ implementation, live provider control, or production data migration should proceed before independent QA and the Owner's exact-revision approval of the gate or explicit exclusions.
