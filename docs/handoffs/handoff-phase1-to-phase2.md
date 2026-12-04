# Handoff: Business Analysis Team → UI/UX Design Team

| Field | Value |
|---|---|
| Date | 2026-11-28 |
| Source Phase | Phase 1 — Requirements & Planning |
| Target Phase | Phase 2 — UI/UX Design |
| Source Lead | BA Lead |
| Target Lead | UI/UX Lead |
| Approved By | Owner, 2026-11-28 (Gate 1) |

## Inputs Provided

1. `docs/01-requirements/personas.md` — `Admin` and `User` personas.
2. `docs/01-requirements/scope.md` — Pilot v1 In-Scope & Out-of-Scope boundaries.
3. `docs/01-requirements/functional-requirements.md` — 19 numbered FRs (`FR-AUTH`, `FR-RBAC`, `FR-TASK`, `FR-DASH`).
4. `docs/01-requirements/non-functional-requirements.md` — 11 NFRs including WCAG 2.1 AA and responsiveness.
5. `docs/01-requirements/user-stories.md` — 8 Gherkin user stories (`US-01` to `US-08`).
6. `docs/02-plan/project-plan.md` — Master sprint and milestone plan.

## What Was Approved

- **Gate 1** approved by Owner on 2026-11-28 (see `docs/status/approval-ledger.md`).

## Constraints for Target Team

1. **English (LTR) interface only** — no Arabic RTL in v1.
2. **Roles**: Strictly `Admin` and `User`.
3. **Dashboard**: Must use KPI cards + searchable/filterable task table (**no Kanban board** in v1).
4. **States**: Every page must design **default, empty, loading, error, and validation states**.
5. **Responsive**: Desktop (`>=1280px`), Tablet (`768px`), Mobile (`375px`).
6. **Anti-AI-Look Mandate**: No purple gradient defaults, no generic stock hero layouts, no placeholder copy; justify every design choice.
7. **Visual Previews**: Provide actual visual HTML/CSS design previews in `docs/03-design/previews/` (without starting ASP.NET Core MVC frontend implementation).
8. **No external dependencies**: Do not install npm/NuGet packages. Use clean CSS/SVG icons or document any proposed font/icon choice for approval.

## Open Questions

None — all 10 Owner decisions were resolved at Gate 1.

## Definition of Done

1. `docs/03-design/design-language.md` — Colors (with WCAG contrast), typography, spacing, borders/shadows, iconography.
2. `docs/03-design/components.md` — Component specs with all states.
3. `docs/03-design/pages.md` — Page specs for Auth, Dashboard, Task CRUD, Admin User Management, and Error/403 (with desktop/mobile + all states).
4. `docs/03-design/design-decisions.md` — Justifications for key design choices.
5. `docs/03-design/previews/*.html` — Actual visual design preview files the Owner can open and inspect in a browser.
6. `docs/03-design/checkpoint-uiux.md` — Phase 2 checkpoint.

## Acknowledgment

- [x] Source Lead confirms all inputs are complete and accurate
- [x] Coordinator confirms handoff is valid
- [x] Target Lead confirms receipt and understanding
