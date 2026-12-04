# TaskFlow — Task Management System (Pilot v1 Audit Package)

ASP.NET Core MVC (`.NET 10`) task management application built with Clean Architecture, 3-file Vertical Slice CQRS (Command/Query + Handler + plain C# Validator, explicit DI, zero MediatR/AutoMapper/FluentValidation), ASP.NET Core Identity, EF Core (`10.0.15`), SQL Server, and Tailwind CSS v4.

> **Release Status:** **Pilot v1 Release Candidate — Gate 7 Pending Owner Approval.**
> All Gates 1–6 are approved by the Owner. Production deployment prerequisites are documented in [docs/05-quality/final-qa-release-readiness-report.md](docs/05-quality/final-qa-release-readiness-report.md#8-production-deployment-prerequisites-required-before-public-production).

---

## Repository Structure

```text
TaskManagementSystem.sln
├── src/
│   ├── TaskManagementSystem.Domain/          # Pure entities & enums (0 NuGet packages)
│   ├── TaskManagementSystem.Application/     # 10 3-file Vertical Slices + interfaces (0 NuGet packages)
│   ├── TaskManagementSystem.Infrastructure/  # EF Core, SQL Server migrations, Identity, TaskStore
│   └── TaskManagementSystem.Web/             # ASP.NET Core MVC Controllers, Razor Views, Tailwind CSS v4
├── tests/
│   ├── TaskManagementSystem.UnitTests/       # 18 xUnit tests (all 10 slices + domain)
│   ├── TaskManagementSystem.IntegrationTests/# 20 xUnit + WebApplicationFactory tests on real SQL Server
│   └── e2e/
│       └── phase7-e2e.mjs                    # 15 Playwright real-browser E2E + SQL Server DB checks
├── benchmarks/
│   ├── scripts/                              # Concurrent load, 10k scalability, 15m soak, B2 SQL verify
│   ├── sql/                                  # Idempotent migration SQL + 10k seed/verification SQL
│   └── results/                              # Raw saved benchmark & SQL verification outputs
└── docs/
    ├── 01-requirements/                      # Phase 1 functional/non-functional requirements & user stories
    ├── 02-plan/                              # Project plan
    ├── 05-backend/                           # Phase 4 backend plan & checkpoint
    ├── 05-quality/                           # Phase 7 Final QA & Release Readiness Report + checkpoint
    ├── 06-security/                          # Phase 5 Security Audit & Re-Verification Report + checkpoint
    ├── 07-performance/                       # Phase 6 Performance Baseline & Post-Opt Report + checkpoint
    ├── handoffs/                             # Formal inter-team phase handoffs
    └── status/                               # Approval ledger & activity log
```

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) (`10.0.x`)
- SQL Server 2022 LocalDB (`(localdb)\mssqllocaldb`) or SQL Server instance + `sqlcmd`
- EF Core CLI (`dotnet tool install --global dotnet-ef`)
- Node.js `>= 20` (for Tailwind CSS v4 asset build, Playwright E2E, and Node.js load scripts)

---

## Reproduction Instructions

### 1. Configure Local Bootstrap Admin (via `dotnet user-secrets` — never commit secrets)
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
*(An idempotent production deployment SQL script is also provided in `benchmarks/sql/idempotent-migrations.sql`.)*

### 3. Build & Run All Automated Tests (Unit + Real SQL Server Integration)
```powershell
dotnet build TaskManagementSystem.sln
dotnet test TaskManagementSystem.sln --verbosity minimal
```
Expected result: **0 Warnings, 0 Errors**; **38 Passed, 0 Failed, 0 Skipped** (`18` Unit + `20` Integration).

### 4. Security Dependency Scans
```powershell
dotnet list TaskManagementSystem.sln package --vulnerable --include-transitive
cd src/TaskManagementSystem.Web
npm audit --omit=dev
```
Expected result: **0 vulnerable NuGet packages** across all 6 projects; **0 npm production vulnerabilities**.

### 5. Rebuild Tailwind CSS v4 (Optional)
```powershell
cd src/TaskManagementSystem.Web
npm ci
npm run css:build
```

### 6. Run the Application Locally on HTTPS
```powershell
dotnet run --project src/TaskManagementSystem.Web --launch-profile https
```
- **HTTPS:** `https://localhost:7290`
- **HTTP:** `http://localhost:5038`

### 7. Run Real-Browser Playwright E2E Tests
With the HTTPS server running on `https://localhost:7290` (and Playwright installed):
```powershell
node tests/e2e/phase7-e2e.mjs
```
Expected result: **15/15 PASSED** with `0` console page errors, `0` CSP violations, and live SQL Server DB mutation checks.

### 8. Reproduce Performance, 10,000-Task Scalability, B2 Concurrency SQL & 15-Minute Soak Tests
- **500-task Before/After Load Benchmark:** `powershell -ExecutionPolicy Bypass -File benchmarks/scripts/perf-baseline.ps1`
- **2,500-task Scalability & SQL Execution Plans (`SHOWPLAN_TEXT`):** `powershell -ExecutionPolicy Bypass -File benchmarks/scripts/perf-scale-and-plan.ps1`
- **10,000-task Scalability (`NFR-SCAL-01`), Split `UpdateStatus` & 15-Minute Populated Soak (isolated DB):**
  `node benchmarks/scripts/phase7-final-10k-soak.mjs`
- **Targeted B2 Typed-GUID & Direct SQL Status/Stamp Verification:**
  `node benchmarks/scripts/phase7-b2-verify.mjs`
- **Raw Saved Outputs:** See `benchmarks/results/final-10k-soak-results.txt` and `benchmarks/results/phase7-b2-sql-verify.txt`.

---

## Audit Reports & Governance Artifacts
- **Requirements:** `docs/01-requirements/`
- **Security Audit & Re-Verification (`PASS`):** `docs/06-security/security-audit-report.md`
- **Performance Baseline & Post-Optimization (`OPT-001`–`OPT-005`):** `docs/07-performance/performance-baseline-report.md`
- **Final QA & Release Readiness (`PASS FOR GATE 7 — PILOT V1`):** `docs/05-quality/final-qa-release-readiness-report.md`
- **Approval Ledger & Checkpoints:** `docs/status/approval-ledger.md`, `docs/05-backend/checkpoint-backend.md`, `docs/06-security/checkpoint-security.md`, `docs/07-performance/checkpoint-perf.md`, `docs/05-quality/checkpoint-qa.md`
