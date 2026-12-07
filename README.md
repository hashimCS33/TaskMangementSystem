# TaskFlow — Task Management System

**TaskFlow** is a full-stack ASP.NET Core MVC (`.NET 10`) task management platform engineered with **Clean Architecture**, **3-file Vertical Slice CQRS** (explicit dependency injection, zero MediatR/AutoMapper/FluentValidation), **ASP.NET Core Identity RBAC**, **EF Core 10 + SQL Server**, and **Tailwind CSS v4**. Built and verified end-to-end with unit tests, real SQL Server integration tests, Playwright browser E2E tests, an independent security audit, and 10,000-task scalability and 15-minute soak benchmarks.

![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![ASP.NET Core MVC](https://img.shields.io/badge/ASP.NET%20Core-MVC%20%2B%20Identity-0078D4)
![EF Core 10](https://img.shields.io/badge/EF%20Core-10.0.15-512BD4)
![SQL Server](https://img.shields.io/badge/SQL%20Server-T--SQL-CC2927?logo=microsoftsqlserver&logoColor=white)
![Tailwind CSS v4](https://img.shields.io/badge/Tailwind%20CSS-v4-06B6D4?logo=tailwindcss&logoColor=white)
![Tests](https://img.shields.io/badge/Tests-39%2F39%20Passing-16A34A)
![Playwright E2E](https://img.shields.io/badge/Playwright%20E2E-15%2F15%20Passing-16A34A)

![TaskFlow Admin Workspace Dashboard](docs/screenshots/dashboard-admin.png)

---

## Key Capabilities

- **Authentication & Session Hardening:** ASP.NET Core Identity with PBKDF2 password hashing, immediate session invalidation on account deactivation or role change (`CookieAuthenticationEvents.OnValidatePrincipal` + `SecurityStamp` rotation), built-in IP rate limiting on auth endpoints (`10 req / 60s`), strict `script-src 'self'` CSP, anti-CSRF tokens on every mutating `POST` (including logout), and Kestrel server header suppression.
- **Server-Side RBAC & Ownership Enforcement:** Two roles (`Admin`, `User`) enforced in both MVC controllers and all 10 Application vertical-slice handlers with IDOR protection and an atomic **Last-Active-Admin** safeguard (`Serializable` transaction + SQL Server `sp_getapplock`).
- **Task Lifecycle & Optimistic Concurrency:** SQL Server sequence-backed task codes (`TSK-101+`), priority & status workflows, automatic overdue detection, optimistic concurrency (`ConcurrencyStamp`) verified under 2-way same-stamp races and 200-request conflict bursts, and accessible native `<dialog>` delete confirmation.
- **Scoped KPI Dashboard & Filtering:** Single SQL-grouped KPI summary strip (`Total`, `To Do`, `In Progress`, `Done`, `Overdue`), free-text search across title/description/code, multi-facet filtering (status, priority, assignee), and server-side pagination (`<= 25` items/page).
- **Responsive & Accessible UI:** Server-rendered Razor views styled with Tailwind CSS v4 (zero frontend JS frameworks), keyboard-accessible Escape-closable mobile navigation drawer, and zero horizontal overflow across desktop (`1440px`), tablet (`768px`), and mobile (`375px`/`390px`).

---

## UI Screenshots

| Admin Workspace Dashboard | Task Details & Quick Actions |
|---|---|
| ![Admin Dashboard](docs/screenshots/dashboard-admin.png) | ![Task Details](docs/screenshots/task-details.png) |
| *Scoped KPI pulse strip, overdue highlights, search, filters, and paginated task queue.* | *Concurrency-protected quick status updates, metadata, and Admin quick reassignment.* |

| Create New Task | Admin User Management & Last-Admin Guard |
|---|---|
| ![Create Task](docs/screenshots/create-task.png) | ![Admin User Management](docs/screenshots/admin-users.png) |
| *Validated form with live character counters, past-deadline rejection, and active-user assignee selector.* | *Role management, Active/Deactivated toggles, and atomic Last-Active-Admin protection.* |

| Workspace Sign In | Responsive Mobile Dashboard (`390×844`) |
|---|---|
| ![Sign In](docs/screenshots/login.png) | <img src="docs/screenshots/dashboard-mobile.png" alt="Mobile Dashboard" width="280" /> |
| *Clean authentication flow with password visibility toggle and rate-limited endpoints.* | *Mobile card layout with zero horizontal overflow and Escape-closable drawer.* |

---

## Architecture Overview

TaskFlow follows **Clean Architecture** with strict inward dependency direction and **3-file Vertical Slice CQRS** (every feature consists of a `Command`/`Query` record, a `Handler`, and a plain C# `Validator` registered explicitly in `Program.cs` — no MediatR, AutoMapper, or reflection scanning):

```text
TaskManagementSystem.sln
├── src/
│   ├── TaskManagementSystem.Domain/          # Pure entities & enums (0 NuGet packages)
│   ├── TaskManagementSystem.Application/     # 10 3-file Vertical Slices + interfaces (0 NuGet packages)
│   ├── TaskManagementSystem.Infrastructure/  # EF Core 10, SQL Server migrations, Identity, TaskStore
│   └── TaskManagementSystem.Web/             # ASP.NET Core MVC Controllers, Razor Views, Tailwind CSS v4
├── tests/
│   ├── TaskManagementSystem.UnitTests/       # 18 xUnit tests covering all 10 slices & domain rules
│   ├── TaskManagementSystem.IntegrationTests/# 21 xUnit + WebApplicationFactory tests on real SQL Server
│   └── e2e/
│       └── phase7-e2e.mjs                    # 15 Playwright real-browser E2E + SQL Server DB assertions
├── benchmarks/
│   ├── scripts/                              # Load, 10k scalability, 15m soak, concurrency race & SQL timing
│   ├── sql/                                  # Idempotent migration SQL + 10k seed script
│   └── results/                              # Raw saved benchmark & SQL verification outputs
└── docs/
    ├── 01-requirements/                      # Functional & non-functional requirements, personas, user stories
    ├── 02-plan/                              # Project plan
    ├── 05-backend/                           # Backend execution plan & checkpoint
    ├── 05-quality/                           # Final QA & Release Readiness Report + checkpoint
    ├── 06-security/                          # Independent Security Audit & Re-Verification Report
    ├── 07-performance/                       # Performance Baseline & Post-Optimization Report
    ├── screenshots/                          # Portfolio UI screenshots
    ├── handoffs/                             # Phase handoff records
    └── status/                               # Approval ledger & activity log
```

---

## Verified Engineering & Benchmark Results

All metrics below are reproducible from a fresh clone using the commands in [Quick Start & Verification](#quick-start--verification) and backed by raw outputs in [`benchmarks/results/`](benchmarks/results/).

| Verification Area | Result | Evidence |
|---|---|---|
| **Build & Automated Tests** | **0 Warnings, 0 Errors · 39/39 Passed** | `18` Unit + `21` real SQL Server Integration tests (IDOR, CSRF, lockout, last-admin lock, concurrency race, SQL KPI exactness, query-count guards) |
| **Playwright Browser E2E** | **15/15 Passed** | Real Chromium flows + live SQL Server row checks; `0` console page errors, `0` CSP violations |
| **Security & Dependencies** | **PASS · 0 Vulnerabilities** | `0` vulnerable NuGet packages (6 projects), `0` npm prod vulnerabilities; `SEC-001`–`SEC-010` remediated & independently re-verified |
| **10,000-Task Pure SQL (`NFR-SCAL-01`)** | **0.45–6.23 ms Avg** (`2.00–8.54 ms` P95) | Indexed dashboard count/page, filtered status+priority, SQL-grouped KPI, and task details on isolated 10k-row DB (`benchmarks/results/phase7-sql-10k-timing.txt`) |
| **Concurrent Write & Conflict Throughput** | **730 req/s writes · 1,308 req/s conflicts** | `POST /Tasks/UpdateStatus` writes P95 `14.82 ms` (`200/200` DB-verified); stale-stamp conflicts P95 `13.87 ms` (`200/200` rejected); 2-way same-stamp race verified `1 write + 1 conflict` |
| **15-Minute Sustained Soak (10k Tasks)** | **127,577 HTTP 200 · 0.00% Errors** | 12 VUs over 900s: `141.75 req/s`, P50 `33.44 ms`, P95 `74.99 ms`, P99 `91.10 ms`, bounded memory (`WS 187–222 MB`, steady `42–48` threads) |

### Known Limitations & Production Checklist

- **Free-Text Search at 10,000+ Rows:** Leading-wildcard `LIKE '%term%'` search across `Description (NVARCHAR(2000))` averages `~135 ms` pure SQL (`Q6a + Q6b`) and `640 ms` P50 under 25-VU concurrency on 10k rows; SQL Server Full-Text Search is recommended before high-volume production search workloads.
- **Production Deployment Prerequisites:** Before deploying publicly, configure production `AllowedHosts`, TLS SQL Server connection string via secret manager/Key Vault, `UseForwardedHeaders()` behind a reverse proxy for per-client rate limiting, persistent ASP.NET Core Data Protection keys, and bootstrap Admin password rotation. See [Section 8 of the Final QA Report](docs/05-quality/final-qa-release-readiness-report.md#8-production-deployment-prerequisites-required-before-public-production).

---

## Quick Start & Verification

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) (`10.0.x`)
- SQL Server 2022 LocalDB (`(localdb)\mssqllocaldb`) or SQL Server instance + `sqlcmd`
- EF Core CLI (`dotnet tool install --global dotnet-ef`)
- Node.js `>= 20` (optional: Tailwind CSS v4 rebuild, Playwright E2E, and benchmark scripts)

### 1. Configure Local Bootstrap Admin (`dotnet user-secrets`)

> **Note:** The credentials below are **local development / test-only credentials** — never use them in production. All test and benchmark scripts support `TASKFLOW_*` environment variable overrides.

```powershell
cd src/TaskManagementSystem.Web
dotnet user-secrets init
dotnet user-secrets set "SeedAdmin:FullName" "Workspace Admin"
dotnet user-secrets set "SeedAdmin:Email" "admin@taskflow.io"
dotnet user-secrets set "SeedAdmin:Password" "AdminPass123!"
```

### 2. Apply SQL Server Migrations

```powershell
dotnet ef database update --project src/TaskManagementSystem.Infrastructure --startup-project src/TaskManagementSystem.Web
```

*(An idempotent 4-migration production deployment script is also available at [`benchmarks/sql/idempotent-migrations.sql`](benchmarks/sql/idempotent-migrations.sql).)*

### 3. Build & Run Automated Tests

```powershell
dotnet build TaskManagementSystem.sln
dotnet test TaskManagementSystem.sln --verbosity minimal
```

Expected output: **0 Warnings, 0 Errors** · **39 Passed, 0 Failed, 0 Skipped** (`18` Unit + `21` Integration).

### 4. Run Locally on HTTPS

```powershell
dotnet run --project src/TaskManagementSystem.Web --launch-profile https
```

- **HTTPS:** `https://localhost:7290`
- **HTTP:** `http://localhost:5038`

### 5. Optional: Security Scans, Tailwind Rebuild, Playwright E2E & Benchmarks

<details>
<summary>Expand verification & benchmark commands</summary>

**Dependency vulnerability scans:**
```powershell
dotnet list TaskManagementSystem.sln package --vulnerable --include-transitive
cd src/TaskManagementSystem.Web
npm audit --omit=dev
```

**Rebuild Tailwind CSS v4 assets:**
```powershell
cd src/TaskManagementSystem.Web
npm ci
npm run css:build
```

**Run real-browser Playwright E2E tests** (with the HTTPS server running on `https://localhost:7290`):
```powershell
npm install --no-save playwright
npx playwright install chromium
node tests/e2e/phase7-e2e.mjs
```

**Run performance, 10k-task scalability, concurrency race & soak benchmarks:**
- 500-task Before/After Load Benchmark: `powershell -ExecutionPolicy Bypass -File benchmarks/scripts/perf-baseline.ps1`
- 2,500-task Scalability & SQL Execution Plans (`SHOWPLAN_TEXT`): `powershell -ExecutionPolicy Bypass -File benchmarks/scripts/perf-scale-and-plan.ps1`
- 10,000-task Pure SQL Timing (`NFR-SCAL-01`): `node benchmarks/scripts/phase7-sql-10k-timing.mjs`
- 10,000-task Scalability, Split `UpdateStatus` & 15-Minute Soak: `node benchmarks/scripts/phase7-final-10k-soak.mjs`
- 2-Way Same-Stamp Concurrency Race Verification: `node benchmarks/scripts/phase7-concurrency-race-verify.mjs`
- Stale-Stamp Typed-GUID SQL Verification: `node benchmarks/scripts/phase7-b2-verify.mjs`

</details>

---

## Engineering Documentation & Audit Reports

- **Requirements & User Stories:** [`docs/01-requirements/`](docs/01-requirements/)
- **Independent Security Audit & Re-Verification (`PASS`):** [`docs/06-security/security-audit-report.md`](docs/06-security/security-audit-report.md)
- **Performance Baseline & Post-Optimization (`OPT-001`–`OPT-005`):** [`docs/07-performance/performance-baseline-report.md`](docs/07-performance/performance-baseline-report.md)
- **Final QA & Release Readiness Report:** [`docs/05-quality/final-qa-release-readiness-report.md`](docs/05-quality/final-qa-release-readiness-report.md)
- **Raw Benchmark & SQL Verification Outputs:** [`benchmarks/results/`](benchmarks/results/)
