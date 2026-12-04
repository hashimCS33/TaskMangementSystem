# Formal Handoff — Phase 2 (UI/UX Design) → Phase 3 (Frontend Implementation — Stack A)

- **Date:** 2026-11-29
- **From:** UI/UX Design Team (`uiux-lead`) via Coordinator
- **To:** Frontend Team (`frontend-lead`)
- **Project:** Task Management System (`TaskFlow` Pilot v1)
- **Target Project Directory:** `C:\Users\hashiem\Desktop\TaskManagementSystem`
- **Approved Stack:** **Stack A** — ASP.NET Core MVC (.NET 10), Razor Views / Partials / View Components / Tag Helpers, Tailwind CSS v4 (`tailwindcss@4.3.5` + `@tailwindcss/cli@4.3.5`, MIT)

---

## 1. Approved Inputs Provided
- Design System & Tokens: `docs/03-design/design-language.md`, `docs/03-design/design-decisions.md`, `design-systems/tokens/tokens.css`
- Page & Component Specs: `docs/03-design/pages.md`, `docs/03-design/components.md`
- Frozen v3 Visual Reference Previews:
  - `docs/03-design/previews/dashboard-preview.html`
  - `docs/03-design/previews/auth-and-forms-preview.html`
  - `docs/03-design/previews/admin-users-preview.html`
  - `docs/03-design/previews/taskflow-interactive-prototype.html`
- Independent QA Review v3 (PASS **4.56 / 5**, lowest category `4.5`): `docs/05-quality/design-review-pilot-previews-v3.md`
- Approved Functional & Scope Requirements (Gate 1): `docs/01-requirements/functional-requirements.md`, `docs/01-requirements/scope.md`, `docs/01-requirements/user-stories.md`

## 2. Approvals Recorded
- **Gate 1 (Requirements & Planning):** Approved by Owner on `2026-11-28`.
- **Gate 2 (UI/UX Design):** Approved by Owner on `2026-11-29` (`"I approve Gate 2."`) with explicit instructions below.

## 3. Scope of Phase 3 — Milestone 1 (PILOT PAGE ONLY)
Per CodeVerse Pilot Page Protocol and explicit owner direction:
1. **Scaffold clean solution structure** at `C:\Users\hashiem\Desktop\TaskManagementSystem`:
   - `TaskManagementSystem.sln`
   - `src/TaskManagementSystem.Web/` (ASP.NET Core MVC .NET 10 web project — ready for Phase 4 Clean Architecture projects `Domain`, `Application`, `Infrastructure` to be added cleanly).
2. **Design Tokens & Tailwind CSS v4 Pipeline:**
   - Install ONLY vetted, pinned `tailwindcss@4.3.5` and `@tailwindcss/cli@4.3.5` (MIT) with `--ignore-scripts --no-fund`; verify `npm audit` = 0 vulnerabilities.
   - Define all *Architectural Paper-Stone & Aegean-Ink* v3 tokens inside `Styles/app.css` via `@import "tailwindcss";`, `@source "../Views/**/*.cshtml";`, and `@theme { ... }`. Compile to `wwwroot/css/app.css`.
   - **Zero hard-coded hex colors** inside `.cshtml` views; **zero external CDN links**; **zero Bootstrap**.
3. **Implement ONLY the Dashboard Pilot Page first (`_Layout.cshtml`, partials/components, `DashboardController`, `Views/Dashboard/Index.cshtml`, strongly-typed ViewModels, in-memory simulated view data for Phase 3):**
   - Exact v3 visual fidelity: full-height `#12141A` obsidian sidebar (`>=1280px`), slide-over drawer (`<1280px`) with `Escape` + focus restoration, non-uniform **Operational Pulse** hero KPI card + segmented bar + 3 compact tiles (`In Progress`, `Completed`, `Overdue`), filter toolbar (Search, Status, Priority, Assignee [Admin only], Reset), stacked task cards (`<1024px`), 6-column table (`>=1024px`), native `<dialog>` Delete confirmation (`Escape` + focus restoration), semantic landmarks (`skip-link`, `header`, `nav`, `main`, single `<h1>`), WCAG 2.2 AA contrast.
   - **Owner Condition — Subtle `"Created by you"` Ownership Indicator:** Display a calm, subtle `"Created by you"` ownership badge/tag on task rows/cards where the current user created the task (`IsCreatedByCurrentUser`) and is not the assignee (or clearly clarified ownership without visual clutter), preserving `FR-RBAC-02` / `FR-RBAC-03` (`User` sees/edits/deletes tasks they created OR are assigned to).
   - **Owner Condition — Remaining Responsive & Polish Fixes (from QA Review v3 & 320px check):**
     1. At `320px`: prevent `Dashboard` topbar title truncation (`Dashb...`) and `All Assignees` select truncation (`All Assignee`).
     2. In `error` state: use neutral stone badge tint (not emerald) on the `Unavailable` pill.
     3. In `loading` state: render `—` or skeleton on the sidebar task count badge instead of stale numbers.
     4. At `768px` stacked task cards: balanced horizontal alignment for assignee/deadline metadata and `[View] [Edit] [Delete]` buttons.
   - Support `?state=default|loading|empty|error` and `?role=admin|user` (temporary Phase 3 Pilot preview query params for verifying all 5 states & both roles cleanly before Phase 4 wires real Identity/DB!).
4. **STOP after Pilot Page verification** and wait for explicit Owner approval before implementing Login, Register, Task Create/Edit/Details, Admin User Management, or 403/500 pages!

## 4. Mandatory Carry-Forward Requirements for Phase 4 (Backend) & Phase 7 (QA)
*(Recorded explicitly per Owner's Gate 2 approval so they are never lost across phases):*
- **Phase 4 (Backend Lead):** Enforce server-side authorization (`Admin` OR `CreatedByUserId == currentUserId` OR `AssignedToUserId == currentUserId`) inside EVERY relevant CQRS Command & Query Handler (`GetTaskByIdQuery`, `UpdateTaskCommand`, `DeleteTaskCommand`, `UpdateTaskStatusCommand`, `AssignTaskCommand`, etc.) — never rely on UI filtering alone (`FR-RBAC-02`, `FR-RBAC-03`, `FR-RBAC-06`).
- **Phase 4 / Phase 7 (QA Lead):** Write `WebApplicationFactory` integration tests covering unauthorized (HTTP 403) attempts for: viewing another user's task, editing, deletion, status updates, reassignment, and Admin User Management access.

## 5. Constraints
- Keep `C:\Users\hashiem\Desktop\CodeVerse\.agents\` untouched.
- Do NOT perform further capability upgrades or redesign `docs/03-design/previews/`.
- Do NOT install any unapproved NuGet or npm packages (Rule 11).
- English LTR only; NO Kanban board.

## 6. Definition of Done (Phase 3 — Pilot Page)
- `tailwindcss` compiles `Styles/app.css` → `wwwroot/css/app.css` cleanly (`npm audit`: 0 vulns).
- `dotnet build` succeeds with **0 Warnings, 0 Errors**.
- Playwright verification against live ASP.NET Core MVC server passes across `320px`, `375px`, `768px`, `1280px`, and `200% zoom`: **0px overflow**, **0 clipped controls/containers**, **0 severe WCAG 2.2 AA axe violations** across `default`, `loading`, `empty`, `error`, and `user` role views, keyboard skip-link + drawer + `<dialog>` focus return, and **0 hard-coded hex colors** in `.cshtml`.
- Independent QA Visual Review (`qa-lead`) passes at **>= 4.5 / 5** with **no category < 4.0**.
- Owner inspects and explicitly approves the Pilot Page before remaining Phase 3 views begin.
