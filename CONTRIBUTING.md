# Team, contributions and review protocol

## Contributors and responsibilities

| Contributor | Role | Responsibilities |
|---|---|---|
| Jason (Hoya515) | Project Owner / Boss | Product decisions, prioritization, explicit approvals, final merge authority |
| Claude | Developer | Design implementation, isolated code changes, self-review, tests and remediation |
| ChatGPT (Rune) | Independent QA engineer and planning contributor | Architecture/plan review, independent testing, regression analysis, exact-head verification and QA findings |

This is the project role roster, not a grant of GitHub access or an assertion that AI assistants have separate GitHub user accounts. Agent contributions may be made through an authorized connection; record the actual actor and AI assistance accurately. Do not invent a co-author email, use another identity, or equate an agent display name with authenticated review authority.

Rune's GitHub App (`rune-qa-hoya515[bot]`) has successfully authenticated to create a planning PR (#2); ongoing QA automation and provider integration are deferred until Corner Office is ready and the Owner authorizes wiring. Until then, use independent manual ChatGPT review sessions for developer PRs and Claude or another independent reviewer for Rune-authored changes. App registration and PR creation alone do not prove automated QA, enforceable role separation, or approval eligibility.

All contributors follow the same repository process. A planning contribution authored by QA must be independently reviewed by someone other than its author; ChatGPT must not sign off on its own planning or implementation changes. The Owner decides how to obtain independent review when roles share an account or when an automated reviewer cannot submit distinct GitHub approval.

The [FCC profile](docs/fcc-development-routing.md) proposes Inkling for lead development and Nemotron Super for bounded independent worktrees. Record requested and verified actual routes (or unknown), checkpoint and isolate parallel work, and preserve native permissions. A fallback is not an independent reviewer. Rune remains a separate ChatGPT QA/planning contributor, not an FCC model; Rune-authored contributions require another independent reviewer and Owner approval.

## Work protocol

1. Open an issue describing goal, scope, acceptance criteria, dependencies, risk, priority, and any Owner decision required.
2. Obtain scope approval before implementation; a newly opened feature request is not authorization. Create a scoped branch/worktree based on the verified main revision, avoiding existing uncommitted work.
3. Developer implements, adds targeted tests, runs the applicable suite, and opens a PR with exact changes, evidence, known limitations and corresponding issue.
4. QA independently checks the exact head SHA and findings. Distinguish tests executed from evidence supplied by the developer; report inability to execute or verify.
5. Developer responds to findings and pushes a new head. Old QA approval and any previous Owner decision no longer authorize the updated revision. QA does not duplicate reviews for an unchanged head unless explicitly asked.
6. Owner reviews independent QA, required checks and open conversations before deciding APPROVED / REJECTED / NEEDS REVISION for that head.
7. Merge only with authorized approval at the current head. Revalidate immediately before merge and enforce an expected-head guard where available; otherwise use an explicit manual merge workflow. Archive verified outcome and evidence. Do not claim merged until GitHub confirms it.

Maintain kanban status labels: new tickets enter `status: dev-impl` for visibility (not authorization), then `status: qa-review` on submission and `status: owner-approved` only after exact-head Owner approval. Use `status: blocked` for stalled work; replace the previous status label at each transition. Maintain the explicit Owner / Developer / QA sign-off sections in the PR template.

Templates are documentation, not branch protection or an enforcement mechanism. Verify actual permissions/rulesets and required checks during Phase 0. Keep all state changes attributable, timestamped and linked to the actual review or commit. Never give a reviewer permission to merge merely by checking a box.

## Development standards (initial)

- Follow the [specification](corner-office-agent-cockpit-spec.md) and [acceptance gates](docs/roadmap-and-acceptance.md). Do not start the next phase until Owner approves the completed gate.
- Keep scope small; record decisions and tradeoffs in the repository.
- Preserve existing work; use isolated branches/worktrees and avoid shared mutable workspaces.
- Never commit credentials, tokens, raw private transcripts, personal data, production SQLite files or secrets. Sanitize logs and test fixtures. The repo is public.
- Treat generated text and tool events as untrusted. Respect native provider permissions and platform constraints.
- Add unit tests, deterministic event fixtures, real temporary SQLite integration tests and security regressions for behavior changes.
- Update docs and acceptance criteria as implementation changes. Record exact commit, runtime versions, commands, results and any untested scenarios.
- Obtain explicit authorization before running live provider smoke tests involving private data, elevated permissions or irreversible changes.
- If upstream code is copied, preserve its license and attribution. Establish a documented dependency pin and update/testing process.

## Planning contributions

The initial office concept, workflow and specification were developed with Claude; the pre-build architecture, safety and QA plan extension was contributed by ChatGPT (Rune) at the Owner's request. This attribution does not represent a separate GitHub account or a claim of executed validation.
