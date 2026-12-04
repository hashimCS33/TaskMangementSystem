# Project Plan — Task Management System (Pilot v1)

> **Status**: Finalized for **Gate 1** Approval  
> **Project Directory**: `C:\Users\hashiem\Desktop\TaskManagementSystem`  
> **Target Stack**: ASP.NET Core MVC (.NET 10), ASP.NET Core Identity, EF Core, SQL Server, Clean Architecture + Vertical Slice Architecture + CQRS.

---

## Sprint Structure

### Sprint 1 — UI/UX Design & Frontend Implementation (Phases 2–3)
| Milestone | Team | Tasks | Definition of Done |
|---|---|---|---|
| M1.1: Design System & Pages | UI/UX Team | English (LTR) visual identity, color/type tokens, Login, Register, Dashboard (KPI cards + task table + search/filters, no Kanban), Task Details/Create/Edit, Admin User Management (default, empty, loading, error states) + responsive breakpoints | Owner approves at **GATE 2**; design frozen |
| M1.2: Frontend Pilot Page | Frontend Team | `_Layout.cshtml`, CSS design tokens, Dashboard pilot page (`Dashboard/Index.cshtml`) | Owner approves pilot at **GATE 3** |
| M1.3: Remaining MVC Views | Frontend Team | Login, Register, Task Create/Edit/Details/Delete confirmation, Admin User Management view, validation partials | All views match frozen design & pass WCAG AA basics |

### Sprint 2 — Backend Architecture, Auth, RBAC & Task Slices (Phase 4)
| Milestone | Team | Tasks | Definition of Done |
|---|---|---|---|
| M2.1: Solution & Library Setup | Backend Team | Clean Architecture solution at `C:\Users\hashiem\Desktop\TaskManagementSystem` (`Domain`, `Application`, `Infrastructure`, `Web`, `Tests`), library proposal & ADR, EF Core + SQL Server `DbContext` + Identity setup + Admin seeder | Owner approves plan & libraries at **GATE 4** |
| M2.2: Auth & Admin User Management Slices | Backend Team | Self-Registration (`User` role, immediate sign-in), Login (block deactivated), Logout, Admin User List, Change Role, Deactivate/Reactivate (with privilege-escalation & last-active-admin guards) | Unit tests for handlers/validators pass |
| M2.3: Task CRUD & Dashboard Slices | Backend Team | Vertical slices (3 files each: Command/Query + Handler + Validator) for Create (optional deadline, reject past dates), Update, Delete, GetById, Dashboard KPIs + Search/Filter Table (scoped by `User` ownership/assignment or `Admin`) | Build passes, all unit + integration tests pass |

### Sprint 3 — Security, Performance & Release Audit (Phases 5–7)
| Milestone | Team | Tasks | Definition of Done |
|---|---|---|---|
| M3.1: Security Audit & Hardening | Security Team | OWASP Top 10 audit, privilege-escalation & last-admin verification, CSRF/XSS/SQLi checks, security headers, dependency scan, fix & re-verify | Owner approves at **GATE 5**; 0 Critical/High open |
| M3.2: Performance Optimization | Performance Team | EF Core query review (`AsNoTracking`, projections, indexes on `AssignedToUserId`/`Status`/`Deadline`), pagination, before/after measurements | Owner approves measurements at **GATE 6** |
| M3.3: QA & Release Readiness | QA & Audit Team | Full xUnit + `WebApplicationFactory` + E2E acceptance verification, Clean Architecture/CQRS conformance audit, design fidelity check | Owner approves release at **GATE 7** |
