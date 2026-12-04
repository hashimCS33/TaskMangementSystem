# Phase 4 Backend Execution Plan — Task Management System (Pilot v1)

> **Status:** Revised Proposal — **Awaiting Owner Approval** (zero backend code written, zero NuGet packages installed).  
> **Project Directory:** `C:\Users\hashiem\Desktop\TaskManagementSystem`  
> **Style Standard:** `.agents/plugins/codeverse/skills/owner-coding-style/SKILL.md` (clear, readable, low-abstraction C# without reproducing learning-repo mistakes).

---

## 1. Architecture & Owner Coding Style Alignment

```
TaskManagementSystem.sln
├── src/
│   ├── TaskManagementSystem.Domain/           # 0 NuGet packages: TaskItem, TaskPriority, TaskStatus
│   ├── TaskManagementSystem.Application/      # 0 NuGet packages: Result<T>, PagedResult<T>, interfaces, 10 vertical slices
│   │   ├── Common/                            # Result.cs, PagedResult.cs, ValidationResult.cs
│   │   ├── Interfaces/                        # IApplicationDbContext.cs, ICurrentUserService.cs, IIdentityUserService.cs
│   │   └── Features/
│   │       ├── Tasks/                         # 3-file slices (Command/Query + Handler + Plain C# Validator)
│   │       │   ├── GetDashboardTasks/         # Role-scoped, search/filter/pagination, computed KPIs
│   │       │   ├── GetTaskById/               # Ownership/Admin auth guard
│   │       │   ├── CreateTask/                # Past-date rejection (TimeProvider/UtcNow), User self-assign
│   │       │   ├── UpdateTask/                # Ownership/Admin auth guard, concurrency check, Admin-only assignee
│   │       │   ├── UpdateTaskStatus/          # Ownership/Admin auth guard, concurrency check
│   │       │   ├── AssignTask/                # Admin-only, active assignee validation
│   │       │   └── DeleteTask/                # Ownership/Admin auth guard
│   │       └── AdminUsers/                    # 3-file slices (Admin-only)
│   │           ├── GetUsers/                  # Search/role/status filters + summary counts
│   │           ├── UpdateUserRole/            # Transactional Last-Active-Admin guard
│   │           └── ToggleUserStatus/          # Transactional Last-Active-Admin guard + immediate session invalidation
│   ├── TaskManagementSystem.Infrastructure/   # AppDbContext (IdentityDbContext), ApplicationUser, EF configs, IdentityUserService, migrations, startup Admin seeder
│   └── TaskManagementSystem.Web/              # Existing Stack A Razor UI wired to real Identity & direct DI Handlers (MockWorkspaceStore removed)
└── tests/
    ├── TaskManagementSystem.UnitTests/        # xUnit: plain C# validators, domain rules, handlers, concurrency & Last-Active-Admin logic
    └── TaskManagementSystem.IntegrationTests/ # WebApplicationFactory + SQLite: Auth, RBAC 403s, CSRF, escalation, deactivation, concurrency, query count
```

### Explicit Architectural & Style Decisions
- **Clean Architecture Boundary (`Application` ↔ `Infrastructure`):** `Application` has **zero** dependency on EF Core or ASP.NET Core Identity. User/role/deactivation operations go through `IIdentityUserService` (defined in `Application`, implemented in `Infrastructure`). `TaskItem` stores `CreatedByUserId` (`string`) and `AssignedToUserId` (`string?`) only.
- **Direct DI Vertical Slices (No MediatR, No AutoMapper):** Concrete Handlers and plain C# Validators are registered explicitly in `Program.cs` (`AddScoped<...>()`) and injected directly into Controllers. DTOs use manual `private static ... ToDto(...)` helpers.
- **Context-Dependent Repository Choice:** Generic Repository + Unit of Work is intentionally omitted here because Vertical Slice CQRS (`NFR-MAINT-01`) uses thin `IApplicationDbContext` (`DbSet<TaskItem>` + `SaveChangesAsync`) directly, avoiding double-abstraction over EF Core.
- **Plain C# Validators (Zero Third-Party Validation Packages):** Each slice's `*Validator.cs` is a plain, testable C# class returning `Dictionary<string, string[]>` (or `ValidationResult`) using `TimeProvider` / `DateOnly.FromDateTime(DateTime.UtcNow)` — zero `FluentValidation` dependency.
- **Owner Mistake Corrections Enforced:**
  - Thread `CancellationToken cancellationToken = default` through every async method.
  - Consistent constructor style per file (explicit traditional constructors preferred for clarity).
  - Domain-neutral `Result` / `Result<T>` (`Success`, `ValidationFailure`, `Forbidden`, `NotFound`, `Conflict`, `Failure`) — never return HTTP status codes or list-wrapped single entities (`List[0]`) from Application/Services.
  - No `try/catch` control flow in controllers; unhandled faults route to `/Error/500`.
  - No manual `DbContext.Dispose()` on DI-scoped contexts; no fake `Task.FromResult` async wrappers.

---

## 2. ASP.NET Core Identity, Authentication & OWASP Security

- **User & Role Model:** `ApplicationUser : IdentityUser` with `FullName` (`MaxLength(120)`) and `IsActive` (`bool`, default `true`). Strictly two roles: `Admin` and `User` (`FR-RBAC-01`).
- **Password & Lockout Policy (Aligned with Gate 1 & UI):**
  - `RequiredLength = 8`, `RequireUppercase = true`, `RequireLowercase = true`, `RequireDigit = true`, `RequireNonAlphanumeric = false`, `RequireUniqueEmail = true`.
  - Lockout enabled: `MaxFailedAccessAttempts = 5`, `DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5)`, `AllowedForNewUsers = true`.
  - Always create users via `UserManager.CreateAsync(user, password)` (`NFR-SEC-01`) — never manual `PasswordHasher.HashPassword`.
- **Self-Registration (`FR-AUTH-01`, `FR-RBAC-05`):** Always assigns `User` role server-side (ignores any submitted role field) and signs in immediately without email confirmation.
- **Deactivated User Blocking & Immediate Session Invalidation (`FR-AUTH-03`):**
  - Login checks `user.IsActive` before signing in and returns the deactivated-account error without issuing a cookie.
  - Deactivating a user calls `UserManager.UpdateSecurityStampAsync(user)` **and** `CookieAuthenticationEvents.OnValidatePrincipal` checks `IsActive` on authenticated requests (immediately rejecting the principal and calling `SignOutAsync()`).
- **Cookie & Transport Hardening (`NFR-SEC-04`):** `HttpOnly = true`, `SameSite = SameSiteMode.Lax`, `SecurePolicy = CookieSecurePolicy.SameAsRequest` (Development) / `CookieSecurePolicy.Always` (Production), `SlidingExpiration = true`, `LoginPath = "/Account/Login"`, `AccessDeniedPath = "/Error/403"`. Validate `returnUrl` with `Url.IsLocalUrl(returnUrl)` (prevents open redirects).
- **CSRF Protection (`NFR-SEC-02`):** `[ValidateAntiForgeryToken]` on 100% of state-changing POST actions.
- **Server-Side Authorization in Every Handler (`FR-RBAC-02`, `FR-RBAC-03`, `FR-RBAC-06`):**
  - `CanAccessTask(task, user)` = `user.IsAdmin || task.CreatedByUserId == user.UserId || task.AssignedToUserId == user.UserId`.
  - Enforced inside `GetTaskById`, `UpdateTask`, `UpdateTaskStatus`, `DeleteTask`; unauthorized attempts return `Result.Forbidden()` → HTTP `403` (`/Error/403`) without leaking entity data.
  - `AssignTask`, `GetUsers`, `UpdateUserRole`, `ToggleUserStatus` enforce `Admin` role both at `[Authorize(Roles = "Admin")]` and inside the Handler.
- **Transactional Last-Active-Admin Safeguard (`FR-RBAC-05`):** Admin role demotion and Admin account deactivation execute inside an explicit database transaction (re-counting active Admins inside the transaction before committing) to prevent concurrent race conditions from leaving `0` active Admins.
- **Startup Admin Seeder:** Idempotent seeder reads initial Admin email/password from configuration (`dotnet user-secrets` / environment variables in Development — never committed to `appsettings.json`, never logged).

---

## 3. Database Integrity, Concurrency & EF Core Best Practices

- **Entity Configuration (`IEntityTypeConfiguration<TaskItem>`):**
  - `Id` (`int` PK), `Code` (`string`, `MaxLength(20)`, **unique index**, e.g. `TSK-101`), `Title` (`MaxLength(200)`, required), `Description` (`MaxLength(2000)`, optional), `Priority` (enum), `Status` (enum), `Deadline` (`DateOnly?`), `CreatedByUserId` (`string`, required), `AssignedToUserId` (`string?`), `CreatedAtUtc` (`DateTime`), `UpdatedAtUtc` (`DateTime`), `ConcurrencyStamp` (`Guid`, `.IsConcurrencyToken()`).
- **Referential Integrity:** Foreign keys from `TaskItem.CreatedByUserId` and `TaskItem.AssignedToUserId` to `AspNetUsers.Id` configured with `DeleteBehavior.Restrict` (avoids SQL Server multiple-cascade-path errors; accounts are deactivated, not hard-deleted).
- **Optimistic Concurrency:** `ConcurrencyStamp` (`Guid`) is rotated on every update and verified on `UpdateTask` / `UpdateTaskStatus` (works identically on both SQL Server and SQLite). `DbUpdateConcurrencyException` maps cleanly to `Result.Conflict(...)` and displays a user-facing reload prompt.
- **Indexes & Query Efficiency (`NFR-PERF-02`, `NFR-SCAL-01`):**
  - Indexes on `Code` (unique), `AssignedToUserId`, `CreatedByUserId`, `Status`, and `Deadline`.
  - All read queries use `.AsNoTracking()`, SQL-side filtering/pagination (`Skip`/`Take`), and selective `.Select(...)` projections (`<= 3` EF Core queries per Dashboard request; lazy loading disabled).
- **SQL Server Migration Verification:** Generate initial EF Core migration and verify `dotnet ef database update` against local SQL Server (`(localdb)\mssqllocaldb`).

---

## 4. Exact NuGet Dependencies (Verified via NuGet v3 API — Not Installed)

| Package | Version | License | Target Project(s) | Purpose | Known Vulnerabilities (NuGet v3 Check `2026-11-29`) |
|---|---|---|---|---|---|
| `Microsoft.EntityFrameworkCore.SqlServer` | `10.0.15` | MIT | `Infrastructure` | Official EF Core SQL Server provider (.NET 10) | `0 known advisories` |
| `Microsoft.EntityFrameworkCore.Design` | `10.0.15` | MIT | `Web` (`PrivateAssets=all`) | EF Core migrations CLI tooling | `0 known advisories` |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | `10.0.15` | MIT | `Infrastructure` | Official ASP.NET Core Identity EF Core store | `0 known advisories` |
| `Microsoft.NET.Test.Sdk` | `18.12.0` | MIT | `UnitTests`, `IntegrationTests` | Official .NET test host | `0 known advisories` |
| `xunit` | `2.9.3` | Apache-2.0 | `UnitTests`, `IntegrationTests` | Unit & integration test framework | `0 known advisories` |
| `xunit.runner.visualstudio` | `3.1.5` | Apache-2.0 | `UnitTests`, `IntegrationTests` | `dotnet test` discovery & execution for xUnit | `0 known advisories` |
| `Microsoft.AspNetCore.Mvc.Testing` | `10.0.15` | MIT | `IntegrationTests` | Official `WebApplicationFactory<Program>` host | `0 known advisories` |
| `Microsoft.EntityFrameworkCore.Sqlite` | `10.0.15` | MIT | `IntegrationTests` | Isolated relational DB for HTTP integration tests | `0 known advisories` |

- `TaskManagementSystem.Domain` and `TaskManagementSystem.Application`: **0 NuGet packages**.
- **Post-install gate:** Run `dotnet list package --vulnerable --include-transitive` and confirm **0 vulnerable packages** (including transitive dependencies).

---

## 5. Implementation Milestones

1. **Milestone 1 (Domain, Application Contracts & Infrastructure):** Create `Domain`, `Application`, `Infrastructure` projects; `TaskItem`, `Result<T>`, `IApplicationDbContext`, `IIdentityUserService`, `AppDbContext`, `ApplicationUser`, `TaskItemConfiguration`, SQL Server migration (`dotnet ef database update`), Identity + Cookie + Lockout setup, and idempotent startup Admin seeder.
2. **Milestone 2 (10 Vertical Slices & Web Wiring):** Implement all 7 `Tasks/*` and 3 `AdminUsers/*` 3-file slices (with plain C# validators and server-side auth), wire `AccountController`, `DashboardController`, `TasksController`, and `AdminUsersController` to real Identity/Handlers, and remove `MockWorkspaceStore`.
3. **Milestone 3 (Unit, Integration & Security Test Suites):** Implement `UnitTests` and `IntegrationTests` (`WebApplicationFactory`), run full test & vulnerability verification, and present evidence for Gate 4.

---

## 6. Measurable Testing & Security Acceptance Criteria (Gate 4 Definition of Done)

| # | Criterion | Verification Method & Pass Threshold |
|---|---|---|
| **AC-1** | Clean solution build & zero vulnerable packages | `dotnet build` = **0 Warnings, 0 Errors**; `dotnet list package --vulnerable --include-transitive` = **0 vulnerabilities**. |
| **AC-2** | Clean Architecture conformance | `Domain` has 0 project/NuGet refs; `Application` has 0 refs to `Infrastructure`, EF Core, or Identity; every feature has 3 files (Command/Query + Handler + Plain C# Validator). |
| **AC-3** | Unit tests (Validators, Domain, Handlers) | **100% pass** in `UnitTests`: empty/overlong title, past-deadline rejection on Create, valid optional/future deadline, ownership authorization, concurrency conflict, Last-Active-Admin guard. |
| **AC-4** | Unauthorized access (`403`) integration tests | `WebApplicationFactory` verifies HTTP **403** (zero data leakage) when a standard `User` attempts to: view, edit, delete, update status, or reassign another user's task, or access `/Admin/Users`, `/Admin/Users/UpdateRole`, or `/Admin/Users/ToggleStatus`. |
| **AC-5** | Auth, deactivation & security controls | Integration tests verify: self-registration creates `User` (even if `Role=Admin` is posted); deactivated user blocked on login **and** rejected on next request with existing cookie; POST without antiforgery token returns **400**; external `returnUrl` on Login is ignored; lockout triggers after 5 failed logins. |
| **AC-6** | Transactional Last-Active-Admin & Concurrency | Integration tests verify: demoting/deactivating sole active Admin is rejected; succeeds once a second active Admin exists; stale `ConcurrencyStamp` edit returns conflict without silent overwrite. |
| **AC-7** | Database, pagination & query efficiency | `dotnet ef database update` succeeds against local SQL Server (`(localdb)\mssqllocaldb`); Dashboard renders with server-side pagination and **<= 3 EF Core queries** (`AsNoTracking()`). |
