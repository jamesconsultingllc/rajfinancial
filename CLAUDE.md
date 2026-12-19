# Claude AI Assistant Instructions

> **Read and follow [`AGENTS.md`](AGENTS.md) at the repository root first.**
> AGENTS.md is the single source of truth for shared rules, methodology, security, a11y, i18n,
> tech stack, structure, and conventions.
> This file contains **Claude-specific** workflow instructions only.

---

## Approval Required

**NEVER commit changes without explicit user approval.** Always:
1. Describe what changes you plan to make
2. Wait for user confirmation before committing
3. If in doubt, ask first

---

## When Starting Work

1. Read `session.md` to understand where we left off
2. Read the ADO work item for full task context
3. Check feature docs and plans for context:
   - `docs/features/` — Feature specification documents
   - `docs/plans/` — Implementation plans

---

## Branch Plans (Work-Item-Attached)

**Convention (2026-04-18 onward):** Implementation plans for a feature/bugfix branch are appended to the **Description field of the corresponding ADO work item** (not posted as a comment, not stored as `IMPLEMENTATION_PLAN.md` at repo root).

### Rules

1. Before starting work on a feature/bugfix branch, append an implementation plan section to the Description of the parent Feature or Task work item.
2. The plan section should contain:
   - A clear heading (e.g., `## Implementation Plan`)
   - Goal / scope (1–2 lines)
   - Numbered task checklist with checkboxes
   - Files to create/modify
   - Testing requirements
   - Acceptance criteria
3. As work progresses, **edit the Description** to check items off. Do not use comments for plan progress — keep the plan in one place.
4. **Do not** commit `IMPLEMENTATION_PLAN.md` or similar transient planning files to the repo.
5. Persistent design/architecture plans still live under `docs/plans/` (these describe multi-phase initiatives, not branch-level tasks).

### Why

- Plan is always visible at the top of the work item, not buried in a comment thread
- Checklist progress is visible at a glance
- No stale planning files lingering in branches or getting merged to `develop`
- Persistent architecture plans stay under `docs/plans/`; ephemeral branch plans stay on the work item

---

## Links

- **Project Instructions**: [AGENTS.md](AGENTS.md)
- **Copilot Instructions**: [.github/copilot-instructions.md](.github/copilot-instructions.md)
- **Feature Docs**: [docs/features/](docs/features/) (all feature specifications)
- **Implementation Plans**: [docs/plans/](docs/plans/) (phased implementation plans)
- **Entity Architecture**: [docs/features/12-entity-structure.md](docs/features/12-entity-structure.md)
- **Entity Implementation Plan**: [docs/plans/2026-03-08-entity-restructure.md](docs/plans/2026-03-08-entity-restructure.md)

## Shared Engineering Team

**Project profile:** RAJ Financial is a financial-planning monorepo with a React/Vite web SPA in `src/Client` (the [only supported client](docs/TEAM.md#project-profile)), a .NET 10 Azure Functions API, shared .NET contracts, Bicep infrastructure, and .NET/TypeScript test suites. The web app targets Azure Static Web Apps; the standalone API targets Azure Functions Consumption, with Azure SQL, Storage, Key Vault, monitoring, Entra External ID, and AI Foundry resources represented in Bicep. Explicit environments are dev/prod plus Static Web Apps previews; staging and formal data-residency requirements are unconfirmed.

Read [AGENTS.md](AGENTS.md) first. The shared project profile, full cross-platform role playbooks, specialist rationale, workflow, and invocation guidance are maintained in [docs/TEAM.md](docs/TEAM.md). The workflow is: Planner scopes; Architect and Designer propose; implement a focused vertical slice; relevant Security, Accessibility, Localization, QA, and platform specialists review; Code Reviewer independently reviews; then report evidence, risks, assumptions, and follow-ups. Security/privacy and accessibility requirements take precedence over convenience; ask the user about unresolved material trade-offs.

Claude-native profiles are in `.claude/agents/`; Copilot profiles are in `.github/agents/`. For assistants without native agent support, apply the named role playbook directly and do not claim separate agents were spawned. Use only relevant roles and keep reviewers/auditors read-only.
