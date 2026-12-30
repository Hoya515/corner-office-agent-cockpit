# Corner Office Agent Cockpit — Full Spec

**Vision:** A multi-agent manager that makes you *feel like the boss in a corner office*, not a SOC analyst staring at a gray dashboard. Your agents are employees; you manage them from a big desk with an in-tray, a red-ink stamp, an org chart on the wall, and a window onto the fleet.

**Technical foundation:** Build on **[Agents Observe](https://github.com/simple10/agents-observe)** (Claude Code hooks → SQLite API server → React dashboard) as the event capture layer, then wrap it in the corner-office frontend. No agent instrumentation needed — Claude Code hooks already stream every tool call, subagent spawn, and file edit.

---

## 1. The Office Metaphor (UI Layout)

The screen is one continuous office scene, not a grid of widgets.

### Your Desk (center stage)
Your personal command surface, always visible.

| Element | Purpose |
|---------|---------|
| **Nameplate** | Your name + title ("The Boss"). Personal, editable. |
| **In-Tray** | A stack of papers = items awaiting *your* decision. Each paper: agent name, task one-liner, risk/confidence flag, time waiting. Click a paper to open it for review. |
| **Red Ink Stamp** | The star interaction. Three physical stamps: **APPROVED**, **REJECTED**, **NEEDS REVISION**. Click → satisfying stamp animation + sound → decision recorded → paper moves to out-tray. |
| **Out-Tray** | Completed, signed-off work. Searchable history of what you've approved. |
| **Phone** | Escalations & urgent alerts. Blinking light = something needs you *now* (stuck agent, error loop, runaway cost). |
| **Intercom / Buzzer** | Quick direct message to one agent, or broadcast to the whole team. |
| **Notepad** | Your private scratchpad / reminders to self. |

### The Office Floor (around your desk)
Each agent gets a **cubicle / desk station** arranged around your desk.

| Element | Purpose |
|---------|---------|
| **Agent desk** | Name + title/role (Intern, Associate, Senior, Specialist, Team Lead). |
| **Status light** | Green = busy working; Yellow = waiting on you; Red = stuck/error; Blue = idle/on break; Gray = offline. |
| **Current task** | One-line task description above the desk. |
| **Progress** | A real task checklist (done/in-progress/blocked) — *no fake percentage bars*. |
| **Call button** | Buzz that agent's intercom. |

### The Org Chart (on the wall)
A hierarchy view behind your desk showing who reports to whom. You at the top. Team leads mid-level. Interns at the bottom. Click any node to jump to that agent's desk.

### The Corner Window (background / perimeter)
The view outside your office = fleet health, told as **weather**:
- **Sunny** = all agents green, nothing stuck
- **Cloudy** = a few yellow (waiting on you)
- **Stormy** = red agents, errors, escalations
- **Night** = everyone offline / after hours

### The Filing Cabinet (sidebar / drawer)
Team memory: approved work history, past decisions, reusable templates, agent performance notes. Immutable once filed (like the vault convention: sources are immutable).

---

## 2. Agent Hierarchy & Roles

You're the Boss. Agents are employees with clear roles:

| Role | What they can do | What needs your stamp |
|------|-----------------|----------------------|
| **Intern** | Read files, run read-only searches | Everything — every write/edit/command needs approval |
| **Associate** | Edits in non-critical paths, tests | File writes, shell commands, exports |
| **Senior** | Most autonomous work | Deploys, destructive commands, cross-session messaging |
| **Specialist** | One domain (OCR, export, camera, import) | Anything outside their domain |
| **Team Lead** | Spawns/supervises interns/associates | Structural changes, new agent spawns |

Each agent has:
- Name, title/role, avatar (subtle — avoid cute anthropomorphism per Swarm UI anti-patterns)
- Permissions level
- Current status + task
- Performance / decision history (how often you approve/reject them)
- "Hired on" date

---

## 3. Boss Decision Mechanics (the fun part)

This is what separates a cockpit from a dashboard. You don't *watch* agents; you *decide* on them.

### A. Stamp Decisions (in-tray)
When an agent finishes a task or reaches a gate, a paper lands in your in-tray. You:
- **APPROVED** → agent proceeds / work is filed
- **REJECTED** → work is sent back with a note (typed into a "marginalia" box)
- **NEEDS REVISION** → agent must redo specific parts; you mark which

Each stamp is recorded with timestamp + your comment. Stamp sounds + animation for satisfaction.

### B. Veto a Single Step (intervention)
Stop one specific tool call or action mid-run without killing the whole agent. Like pulling an employee aside mid-task. ("Don't run that rm command.")

### C. Mid-Run Correction
Give an agent new instructions without stopping them. Course-correct in real time.

### D. Promote / Fire
- **Promote:** raise an agent's permissions, let them spawn sub-agents, take on more autonomy.
- **Fire:** remove/delete an agent. Their desks clears, tasks reassign or cancel. (With confirmation — you don't fire by accident.)

### E. Reassign
Move a task from one agent's desk to another's.

### F. Call / Meeting
- **Intercom:** direct message to one agent.
- **Team meeting:** broadcast to all agents at once.

### G. Approval Batching
Batch related approvals so you don't get approval fatigue on trivial items (per Swarm UI guidance: gate on reversibility + blast radius, not importance).

---

## 4. Technical Architecture

### Capture layer (reuse)
**Agents Observe** already does this:
```
Claude Code Hooks → observe_cli.mjs → API Server (SQLite) → React Dashboard
```
- Hooks: PreToolUse, PostToolUse, Notification, etc.
- Event stream stored in SQLite (`observe.db`)
- WebSocket pushes live events to clients
- Agent hierarchy (parent/child subagents) captured automatically

### Corner Office Frontend (new)
A React (or Electron desktop) app that:
1. Connects to the Agents Observe API / WebSocket (or reads the SQLite directly)
2. Renders the office scene (desk, cubicles, org chart, window)
3. Maps events to office state:
   - New agent spawned → new desk appears, "hired" notification
   - Agent starts a task → status light green, task appears
   - Agent finishes + needs approval → paper lands in in-tray
   - Agent errors → status light red, phone blinks
   - Agent idle → status light blue, moves to "break room" area
4. Sends boss decisions back:
   - Stamp decision → POST to API → agent receives instruction via hooks/cross-session messaging
   - Veto → inject stop signal into the running agent
   - Promote/fire → update agent record + permissions

### Deployment options
- **Plugin:** Install as a Claude Code plugin alongside Agents Observe (single `claude plugin install`)
- **Desktop app:** Electron wrapper, runs locally, reads `~/.agents-observe/` or plugin data dir
- **Web:** Localhost React dashboard (port 4981 pattern)

---

## 5. Data Model (extensions to Agents Observe)

| Table | Key Fields |
|-------|-----------|
| `employees` (agents) | id, name, role/title, permissions_level, status, created_at, last_active, parent_id (reports to) |
| `desks` (workstations) | id, employee_id, location_x, location_y (office layout), status_light_color |
| `tasks` (assignments) | id, employee_id, description, status (pending/in-progress/blocked/done), approval_status, created_at, decided_at, decided_by, decision_comment |
| `decisions` (stamps) | id, task_id, decision_type (approved/rejected/needs_revision), comment, stamped_at, stamped_by |
| `escalations` (phone alerts) | id, severity, message, acknowledged_at, acknowledged_by |
| `messages` (intercom) | id, from_employee_id, to_employee_id (null = broadcast), content, sent_at, read_at |

---

## 6. Implementation Roadmap

### Phase 1 — Foundation (Week 1)
- Fork/clone Agents Observe as the backend
- Stand up the corner-office React frontend connected to its API/WebSocket
- Render: your desk + in-tray (empty), agent cubicles appearing as agents spawn
- Status lights mapping to agent states

### Phase 2 — The Stamp (Week 2)
- In-tray: papers appear when agents finish tasks needing approval
- Red stamp: APPROVED / REJECTED / NEEDS REVISION with animation + sound
- Decision recorded and sent back to agent
- Out-tray history

### Phase 3 — Org Chart & Hierarchy (Week 2-3)
- Org chart on the wall; click to jump to agent desk
- Role/permissions model (Intern → Team Lead)
- Promote / fire actions

### Phase 4 — Communications (Week 3)
- Intercom direct messages
- Team broadcast
- Phone escalations with blinking light

### Phase 5 — Window & Filing Cabinet (Week 3-4)
- Corner window weather = fleet health
- Filing cabinet: approved history, past decisions, templates

### Phase 6 — Polish (Week 4+)
- Stamp sounds, animations, desk clutter (mug, plant, nameplate)
- Themes (corner office corner suite vs. home office)
- "You're fired" confirmation with drama

---

## 7. What Makes It "Fun" (Design Principles)

From the Swarm UI research, the anti-patterns to **avoid**:
- ❌ "Fancier chat log" dashboards
- ❌ Over-animation (constant motion degrades anomaly-spotting)
- ❌ Fake progress bars for unknown-length processes
- ❌ Cute names/avatars that make failures harder to reason about
- ❌ Hiding cost/token usage

The **boss** principles to **embrace**:
- ✅ Decide, don't just monitor — the core loop is *stamp → act*
- ✅ Three altitudes of observability (fleet → run → step) via the window → desk → cubicle
- ✅ Gate approvals on reversibility + blast radius, not importance
- ✅ Treat it like an inbox you're pulled back to (Linear-style), not a screen you stare at
- ✅ Show evidence (actual tool calls / file edits), not confidence scores

---

## 8. Immediate Next Steps

1. **Clone Agents Observe** and get it running locally (`just start` or `just dev`) to see the event stream and dashboard.
2. **Choose frontend approach:** React web app (fastest) vs. Electron desktop (feels more like a real "app on your machine").
3. **Build Phase 1:** desk + cubicles + status lights connected to live events.
4. **Decide on a name** for the project (something boss-y: "Corner Office," "Chief," "The Desk," "Office Hours," etc.).

---

**Sources:**
- Agents Observe (technical foundation): https://github.com/simple10/agents-observe
- Swarm UI / Agent Cockpit design principles: https://usevibestack.com/blog/ui-for-multi-agent-systems
- Claude Code agent-view / parallel agents docs: https://code.claude.com/docs/en/agent-view and https://code.claude.com/docs/en/agents
- Nimbalyst (open-source agent manager): https://nimbalyst.com/
- AgentsRoom (desktop + mobile agent dashboard): https://agentsroom.dev/multi-agent-dashboard
- AGENTRA visual inspiration: https://dribbble.com/shots/27981859-AGENTRA-AI-Agent-Operations-Dashboard-UI-UX-Design-Motion
- AgentOS design system: https://www.figma.com/community/file/1668287900487266061/agentos-ai-agent-dashboard-design-system
