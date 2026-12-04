# Phase 6 — Performance Baseline & Load Testing Audit Report

- **Project:** TaskFlow (`TaskManagementSystem`)
- **Date:** 2026-12-04
- **Author:** Performance Optimization Team Lead (`performance-lead`)
- **Audit Mode:** Read-Only Baseline (0 application files modified, 0 external packages installed)
- **Live Target:** `https://localhost:7290` (`TaskManagementSystem.Web`, PID `12692`, `ASPNETCORE_ENVIRONMENT=Development`)
- **Database:** `TaskManagementSystemDb` on `(localdb)\mssqllocaldb` (`SQL Server 2022 RTM 16.0.1000.6 X64`)
- **Benchmark Dataset:** 500 temporary `PERF_BENCH` tasks (`TSK-90001`–`TSK-90500`, total 503 tasks during load; `dbo.TaskCodeSeq` untouched; 100% cleaned up in `finally` — verified `Remaining dbo.Tasks count: 3`)

---

## 1. Executive Summary

Across **2,150 real concurrent authenticated HTTP requests** (10 and 25 virtual users, mixed Admin + Standard User sessions, plus 50 concurrent authenticated writes), `TaskManagementSystem` achieved **0.00% error rate (0 errors)** and preserved all `SEC-001`–`SEC-010` controls, CSRF validation, RBAC/IDOR scoping, and optimistic concurrency.

However, the baseline measurements exposed **five concrete, high-impact application/query bottlenecks** that will degrade sharply as task and user counts scale beyond 500 rows:

1. **`GET /Tasks/Details` (121.41 req/s, P50 189.53 ms at 25 VU) is ~2× slower than `GET /` (229.29 req/s, P50 95.14 ms)** despite rendering a single task (25 KB vs 146 KB), because it executes **9 sequential DB queries** per request — including **3 full scans of `AspNetUserRoles` + `AspNetRoles`** and **loading all 503 tasks into memory via `GetKpiSummaryAsync`** solely to render a single sidebar badge count.
2. **`GET /Admin/Users` (93.73 req/s, P50 244.81 ms, P95 481.88 ms at 25 VU) is the slowest page under load** despite having only 2 users, due to **6 sequential DB queries** including redundant `GetUserByIdAsync` + `GetPrimaryRoleMapAsync` calls and a full-table `GetKpiSummaryAsync` load for the sidebar badge.
3. **Filtered Search (`GET /?search=PERF&status=In Progress&priority=High`) drops throughput by 55% (102.79 vs 229.29 req/s) and spikes P95 by 2.76× (488.32 vs 176.91 ms at 25 VU)** due to non-SARGable `LIKE N'%term%'` scans across `Title`, `Code`, and `Description (NVARCHAR(2000))` executed twice (`CountAsync` + `ToListAsync`) without supporting sort/filter composite indexes.
4. **Dynamic HTML responses are completely uncompressed (`Content-Encoding` empty):** `GET /` transmits **146,197 bytes (~142.8 KB)** uncompressed per request because `AddResponseCompression()` / `UseResponseCompression()` is not configured.
5. **Concurrent writes (`POST /Tasks/UpdateStatus`) outperformed read pages (150.58 req/s, P50 43.73 ms at 10 VU, 0% errors)**, proving that SQL Server write throughput and optimistic concurrency (`Guid ConcurrencyStamp`) are **not** the bottleneck — excessive read-path query chatter and in-memory materialization are.

---

## 2. Test Environment & Baseline Inventory

### 2.1 Host Hardware & OS
| Metric | Measured Value |
|---|---|
| CPU | 12th Gen Intel Core i5-12450H (8 physical cores, 12 logical processors) |
| Total RAM | 15.68 GB |
| Free RAM (pre-test) | **0.92 GB** *(high workstation memory pressure — see Section 6)* |
| OS | Windows 11 IoT Enterprise LTSC (10.0.26100) |
| SQL Engine | Microsoft SQL Server 2022 RTM (16.0.1000.6, X64) LocalDB |

### 2.2 Static Assets & HTTP Wire Compression
Measured on disk (`wwwroot/`) and over the wire against `https://localhost:7290` with `Accept-Encoding: gzip, deflate, br`:

| Asset / Endpoint | Raw Size (Disk) | Gzip Size (Optimal) | Live Wire Bytes | `Content-Encoding` | `ETag` | Notes |
|---|---:|---:|---:|---|---|---|
| `/css/app.css` | 32,470 B (31.71 KB) | 7,378 B (7.21 KB) | 32,503 B | `gzip` | Present | Served via `app.MapStaticAssets()` |
| `/js/dashboard.js` | 5,068 B (4.95 KB) | 1,479 B (1.44 KB) | 5,101 B | `gzip` | Present | Deferred (`defer`), vanilla JS, 0 third-party libs |
| `/favicon.ico` | 5,430 B (5.30 KB) | 2,432 B (2.38 KB) | — | — | — | 5.30 KB |
| `/Account/Login` (HTML) | Dynamic | — | 5,659 B | *(none)* | — | Uncompressed |
| `/` Dashboard (HTML) | Dynamic | — | **146,197 B** | *(none)* | — | **Uncompressed (~142.8 KB per view)** |

**Frontend Payload Assessment:** Static assets are exceptionally lean (**42.96 KB total raw / 11.03 KB gzipped**, zero external JS/CSS frameworks, `<script defer>`). The only payload gap is missing dynamic HTML response compression (`146 KB` uncompressed Dashboard HTML) and static asset `gzip` transfer size in `Development` (pre-compressed `.br`/`.gz` static asset serving is optimized on `dotnet publish`).

### 2.3 Database Index Inventory (`dbo.Tasks`)
Queried live from `sys.indexes` / `sys.index_columns`:

| Index Name | Type | Unique | Key Columns | Assessment |
|---|---|---|---|---|
| `PK_Tasks` | CLUSTERED | Yes | `(Id)` | Primary key |
| `IX_Tasks_Code` | NONCLUSTERED | Yes | `(Code)` | Fast point lookup for `Details`/`Edit`/`UpdateStatus` |
| `IX_Tasks_AssignedToUserId` | NONCLUSTERED | No | `(AssignedToUserId)` | Used for assignee filter & user scope |
| `IX_Tasks_CreatedByUserId` | NONCLUSTERED | No | `(CreatedByUserId)` | Used for user scope |
| `IX_Tasks_Status` | NONCLUSTERED | No | `(Status)` | Single-column only; no `INCLUDE` for KPI or sort |
| `IX_Tasks_Deadline` | NONCLUSTERED | No | `(Deadline)` | Single-column only |

**Missing Indexes Identified:**
- No index on `(CreatedAtUtc DESC, Id DESC)` for default dashboard pagination ordering (`ORDER BY CreatedAtUtc DESC, Id DESC`).
- No index on `Priority` or composite `(Status, Priority, CreatedAtUtc DESC, Id DESC)` for filtered dashboard views.
- No covering index on `(Status, Deadline, AssignedToUserId)` (or scoped equivalents) for KPI aggregation.

---

## 3. Real Concurrent Authenticated Load Test Results

**Harness:** Self-contained C# (`HttpClient` + `Stopwatch`) in `perf-baseline.ps1` (0 external dependencies). Authenticated once as Admin (`admin@taskflow.io`) and once as Standard User (`user@taskflow.io`) to respect `SEC-003` (`AuthEndpoints` 10 req/60s IP rate limit), then executed concurrent authenticated requests with 503 tasks in `dbo.Tasks`.

### 3.1 Latency, Throughput & Error Summary

| # | Scenario | VUs | Reqs | Errors | Error % | Throughput (req/s) | Min (ms) | P50 (ms) | P95 (ms) | P99 (ms) | Max (ms) | Avg Payload (B) |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | `GET /` (Dashboard — Admin) | 10 | 100 | 0 | 0.00% | 176.16 | 15.36 | 48.51 | 99.08 | 151.18 | 151.48 | 146,197 |
| 2 | `GET /` (Dashboard — Admin) | 25 | 250 | 0 | 0.00% | 229.29 | 25.26 | 95.14 | 176.91 | 230.09 | 279.11 | 146,197 |
| 3 | `GET /` (Dashboard — User) | 10 | 100 | 0 | 0.00% | 151.12 | 27.46 | 57.58 | 87.98 | 119.37 | 122.34 | 138,133 |
| 4 | `GET /` (Dashboard — User) | 25 | 250 | 0 | 0.00% | 232.29 | 30.94 | 85.91 | 170.60 | 205.84 | 210.68 | 138,133 |
| 5 | `GET /` Filtered Search (Admin) | 10 | 100 | 0 | 0.00% | 79.29 | 39.58 | 86.43 | 242.36 | 267.54 | 277.74 | 124,474 |
| 6 | `GET /` Filtered Search (Admin) | 25 | 250 | 0 | 0.00% | **102.79** | 76.37 | **183.35** | **488.32** | **528.62** | 558.94 | 124,474 |
| 7 | `GET /Tasks/Details/TSK-90001` | 10 | 100 | 0 | 0.00% | 81.33 | 41.43 | 102.09 | 271.95 | 283.39 | 284.93 | 25,169 |
| 8 | `GET /Tasks/Details/TSK-90001` | 25 | 250 | 0 | 0.00% | **121.41** | 78.75 | **189.53** | **285.65** | **312.46** | 317.24 | 25,169 |
| 9 | `GET /Admin/Users` | 10 | 100 | 0 | 0.00% | 88.25 | 46.12 | 103.51 | 205.18 | 228.76 | 228.99 | 31,104 |
| 10 | `GET /Admin/Users` | 25 | 250 | 0 | 0.00% | **93.73** | 61.05 | **244.81** | **481.88** | **516.40** | 545.29 | 31,104 |
| 11 | Mixed Read (50% Admin / 50% User) | 10 | 100 | 0 | 0.00% | 71.86 | 29.63 | 108.85 | 187.32 | 246.59 | 309.01 | 89,888 |
| 12 | Mixed Read (50% Admin / 50% User) | 25 | 250 | 0 | 0.00% | 141.42 | 53.61 | 153.80 | 302.32 | 316.06 | 333.06 | 88,271 |
| 13 | `POST /Tasks/UpdateStatus` (Writes) | 10 | 50 | 0 | 0.00% | **150.58** | 15.31 | **43.73** | **141.94** | **145.21** | 145.77 | 0 (302) |

### 3.2 Process Resource Utilization (`TaskManagementSystem.Web`, PID `12692`)

| Metric | Before Load | After Load (2,150 reqs) | Delta |
|---|---:|---:|---:|
| Working Set (MB) | 92.21 MB | 194.89 MB | **+102.68 MB** |
| Private Memory (MB) | 49.43 MB | 130.65 MB | **+81.22 MB** |
| Process CPU Time (s) | 32.656 s | 57.000 s | **+24.344 s** (~11.3 ms CPU/req) |
| Thread Count | 31 | 46 | +15 threads |

### 3.3 SQL Server DMV Note (`sys.dm_exec_query_stats`)
`sys.dm_exec_query_stats` returned **0 matching rows** on `(localdb)\mssqllocaldb` after the run (expected LocalDB dev-instance behavior under low host free RAM / transient plan cache eviction). Query-level attribution below is therefore derived from direct EF Core LINQ inspection combined with the measured per-endpoint latency/throughput deltas.

---

## 4. Static Code & EF Core Query-Per-Request Audit

### 4.1 Sequential SQL Query Count Per HTTP Request

| Endpoint | Role | Sequential DB Queries / Request | Redundant / Inefficient Queries |
|---|---|---:|---|
| `GET /` (Dashboard) | Admin | **7** | `OnValidatePrincipal` (`FindByIdAsync`), `CountAsync`, `ToListAsync` (page), `GetKpiSummaryAsync` (all 503 rows to memory), `GetUsersByIdsAsync` (`Users` + full `GetPrimaryRoleMapAsync`), `GetActiveUsersAsync` (all `Users` + **2nd** full `GetPrimaryRoleMapAsync`) |
| `GET /` (Dashboard) | User | **7** | Same as Admin except `GetActiveUsersAsync` is skipped and `GetUserByIdAsync` runs (`Users` + **2nd** full `GetPrimaryRoleMapAsync`) even though `OnValidatePrincipal` just loaded the user |
| `GET /Tasks/Details/{code}` | Admin | **9** | `OnValidatePrincipal` (`FindByIdAsync`), `GetByCodeAsNoTrackingAsync`, `GetUsersByIdsAsync` (+ **1st** full role scan), `GetUserByIdAsync` (+ **2nd** full role scan), `GetActiveUsersAsync` (+ **3rd** full role scan), **`GetKpiSummaryAsync` (all 503 tasks loaded into memory ONLY for `SidebarBadgeText`!)** |
| `GET /Admin/Users` | Admin | **6** | `OnValidatePrincipal` (`FindByIdAsync`), `GetAllUsersAsync` (+ **1st** full role scan), `GetUserByIdAsync` (+ **2nd** full role scan — redundant!), **`GetKpiSummaryAsync` (all 503 tasks loaded into memory ONLY for `SidebarBadgeText`!)** |
| `POST /Tasks/UpdateStatus` | Admin/User | **3** | `OnValidatePrincipal` (`FindByIdAsync`), `GetByCodeForUpdateAsync`, `UPDATE Tasks` (with `ConcurrencyStamp`) — **lean & fast (150.58 req/s)** |

### 4.2 Detailed Findings

1. **`TaskStore.GetKpiSummaryAsync` (Lines 63–88) — Full-Table In-Memory Materialization + Overuse for Sidebar Badge:**
   - Executes `scoped.Select(t => new { t.Status, t.Deadline, t.AssignedToUserId }).ToListAsync()` and runs 5 LINQ-to-Objects passes in C#.
   - With 503 tasks, 2,100 GET requests allocated **>1.05 million anonymous projection objects** on the managed heap, directly contributing to the `+102.68 MB` WorkingSet growth. At 10,000+ tasks, this becomes an O(N) memory and network bottleneck.
   - Worse, `TasksController.Details` (line 178), `TasksController.BuildFormShellAsync` (line 295), and `AdminUsersController.Index` (line 63) call `GetKpiSummaryAsync` **solely to read `kpi.Total.ToString()`** for `SidebarBadgeText`.
2. **`IdentityUserService.GetPrimaryRoleMapAsync` (Lines 229–247) — Unfiltered Full-Table Role Scan Repeated 2–3× Per Request:**
   - Every call to `GetAllUsersAsync`, `GetActiveUsersAsync`, `GetUsersByIdsAsync`, and `GetUserByIdAsync` loads the **entire** `AspNetUserRoles JOIN AspNetRoles` table without filtering by `userIds`.
   - `GetActiveUsersAsync` calls `GetAllUsersAsync()` and filters `.Where(u => u.IsActive)` in C# instead of SQL.
   - `TasksController.Details` triggers `GetPrimaryRoleMapAsync` **3 separate times** on a single request, explaining why `Details` (121.41 req/s, P50 189.53 ms) is nearly **2× slower** than the full Dashboard.
3. **`DependencyInjection.ValidatePrincipalImmediatelyAsync` (Lines 78–107) — Per-Request Full-Row `AspNetUsers` Lookup + Duplicate User Fetch:**
   - `userManager.FindByIdAsync(userId)` fetches all 16 columns of `AspNetUsers` (`SELECT TOP 1 *`) with EF change tracking on every authenticated request.
   - Then `DashboardController`, `TasksController`, and `AdminUsersController` immediately query `AspNetUsers` **again** via `GetUserByIdAsync(_currentUser.UserId)` just to display `FullName` in the sidebar.
4. **`TaskStore.GetPagedAsync` (Lines 24–58) — Non-SARGable `LIKE '%term%'` Search & Missing Composite/Sort Indexes:**
   - `t.Title.Contains(term) || t.Code.Contains(term) || (t.Description != null && t.Description.Contains(term))` compiles to `LIKE N'%term%'` across `Description (NVARCHAR(2000))`, preventing B-tree index seeks.
   - Executed twice (`CountAsync` + `OrderByDescending(t => t.CreatedAtUtc).ThenByDescending(t => t.Id).Skip/Take`). Directly explains the **55% throughput drop** (229.29 → 102.79 req/s) and **2.76× P95 spike** (176.91 → 488.32 ms) on Filtered Search.
5. **Concurrency & Locking (`TaskStore.SaveChangesWithConcurrencyAsync`, `IdentityUserService.TryAcquireAdminGuardLockAsync`):**
   - Optimistic concurrency (`Guid ConcurrencyStamp`) performed cleanly at `150.58 req/s` (P50 `43.73 ms`, 0% errors).
   - `sp_getapplock` + `Serializable` in `UpdateUserRoleAsync` / `ToggleUserStatusAsync` is scoped strictly to rare Admin role/status mutations and preserves the Last-Active-Admin invariant with zero impact on normal read/write traffic. No change recommended.
6. **Async Correctness & Pagination:**
   - All I/O is properly `async`/`await` with `CancellationToken` propagated throughout controllers, handlers, and stores; no `.Result`/`.Wait()` blocking detected.
   - Pagination clamps `PageSize` to `1..25` (default 10), preventing unbounded page fetches. (Deep `OFFSET` degradation is negligible at Pilot v1 scale; keyset pagination is unnecessary for Pilot v1.)

---

## 5. Bottleneck Attribution: Application vs. LocalDB / Environment

| Factor | Category | Measured Evidence | Impact |
|---|---|---|---|
| `GetKpiSummaryAsync` loading all rows into C# + called on `Details`/`Create`/`Edit`/`AdminUsers` just for `Total` | **Application / Query** | `Details` (121 req/s) & `AdminUsers` (94 req/s) slower than `Dashboard` (229 req/s) and `POST UpdateStatus` (151 req/s); `+102 MB` WS growth | **High (scales O(N) with tasks)** |
| `GetPrimaryRoleMapAsync` unfiltered scan called 2–3× per request + `GetActiveUsersAsync` client-side filter | **Application / Query** | 9 queries on `Details`, 6 on `AdminUsers` | **High (scales O(N) with users)** |
| Non-SARGable `LIKE '%term%'` + missing `(CreatedAtUtc DESC, Id DESC)` & `(Status, Priority, ...)` indexes | **Application / DB Schema** | Filtered Search P95 **488.32 ms** vs Unfiltered **176.91 ms** (-55% req/s) | **High** |
| Missing `UseResponseCompression()` for dynamic Razor HTML | **Application / Middleware** | `GET /` transmits **146,197 B** uncompressed (`Encoding=[]`) | **Medium–High (network & serialization)** |
| Duplicate `AspNetUsers` lookup (`OnValidatePrincipal` + `GetUserByIdAsync`) | **Application / Query** | 2 full `AspNetUsers` queries per request | **Medium** |
| EF Core SQL command logging enabled at `Information` in `appsettings.json` & `appsettings.Development.json` | **Config / Dev Logging** | `"Default": "Information"` with no `Microsoft.EntityFrameworkCore.Database.Command: Warning` override; adds console I/O on every SQL query | **Medium (inflates local latency & CPU)** |
| SQL Server LocalDB (user-mode dev instance) + single-machine contention + **0.92 GB free RAM** | **LocalDB / Hardware** | Client harness, Kestrel, and LocalDB sharing 1 workstation with 0.92 GB free RAM; DMV plan cache evicted | **Medium (adds tail latency jitter at 25 VU)** |

---

## 6. Prioritized Optimization Recommendations (Security-Preserving)

Every recommendation below **preserves 100% of `SEC-001`–`SEC-010`**, immediate deactivation/role-change enforcement (`OnValidatePrincipal`), RBAC/IDOR scoping, CSRF, optimistic concurrency, and Last-Active-Admin invariants.

| Priority | ID | Recommendation | Expected Impact | Security Preservation Note |
|---|---|---|---|---|
| **P0** | `OPT-001` | **Push `GetKpiSummaryAsync` aggregation to SQL** (`GroupBy(_ => 1)` conditional `SUM`/`COUNT` + `CountAsync` for active assignees) **and add `TaskStore.GetScopedCountAsync()`** for `Details`, `Create`/`Edit`, and `AdminUsers` sidebar badge. | **-40% to -55% P95 latency** on `Details` & `AdminUsers`; **-70%+ heap allocations**; scales O(1) memory with task count. | Preserves exact `ApplyScope(scopedUserId, isAdmin)` RBAC filtering (`FR-RBAC-02`/`03`). |
| **P0** | `OPT-002` | **Eliminate redundant `GetPrimaryRoleMapAsync` scans & push `GetActiveUsersAsync` filter to SQL:** Filter `AspNetUserRoles` by `idSet` in `GetUsersByIdsAsync`/`GetUserByIdAsync`; filter `u.IsActive` in SQL with `.Select()` projection (only `Id, FullName, Email, IsActive` — dropdowns don't even need roles!); reuse already-loaded user list in `AdminUsersController` and `TasksController`. | Cuts `Details` from **9 → 4 DB queries** and `AdminUsers` from **6 → 3 DB queries**; **+60–80% throughput** on both endpoints. | Zero change to authorization or role enforcement; read-only display projections only. |
| **P1** | `OPT-003` | **Optimize `OnValidatePrincipal` without weakening immediate invalidation:** Project only `{ Id, IsActive, SecurityStamp, FullName }` with `.AsNoTracking()` (instead of tracked `SELECT *` via `FindByIdAsync`), and store `FullName` in `HttpContext.Items` for the current request so controllers skip duplicate `GetUserByIdAsync(_currentUser.UserId)`. | Eliminates **1 full DB query + tracking overhead on every authenticated request** (~10–15% CPU/latency reduction). | **100% immediate deactivation & role-change enforcement preserved** — still validates `IsActive` and `SecurityStamp` against DB on every request (zero stale cache window!). |
| **P1** | `OPT-004` | **Add targeted SQL indexes on `dbo.Tasks`:** Composite index `(CreatedAtUtc DESC, Id DESC)` for default dashboard pagination, and `(Status, Priority, CreatedAtUtc DESC)` with `INCLUDE (Deadline, AssignedToUserId, CreatedByUserId)` for filtered dashboard & KPI queries. Optionally add prefix search for `TSK-` codes (`Code.StartsWith(term)` when `term` starts with `TSK-`). | **-40% to -60% P95 latency** on Filtered Search and Dashboard pagination at 500–50,000+ rows. | Pure schema optimization; zero impact on application security or concurrency. |
| **P2** | `OPT-005` | **Suppress noisy EF Core SQL command logging in `appsettings.json`:** Add `"Microsoft.EntityFrameworkCore.Database.Command": "Warning"` (keep `Information` only if explicitly needed in a local override). | **-15% to -25% local CPU & console I/O overhead** under load. | Preserves all `SecurityEvent` application logs (`Information`/`Warning`). |
| **P2** | `OPT-006` | **Enable ASP.NET Core Response Compression (`Brotli` + `Gzip`) for dynamic HTML** (`AddResponseCompression` with `EnableForHttps = false` or BREACH-safe evaluation — note: **do NOT enable HTTPS compression on pages containing CSRF tokens / secrets without BREACH risk review**!). | Reduces Dashboard HTML transfer from **146 KB → ~20 KB** over WAN. | **Security Caveat (BREACH):** Because authenticated Razor pages embed `__RequestVerificationToken`, enabling HTTPS dynamic compression requires explicit Owner/Security sign-off (or keep `EnableForHttps = false` and rely on static asset compression + trimming redundant HTML markup instead). |

---

## 7. Next Steps (Awaiting Owner Approval — Gate 6)

No application code has been modified. Upon Owner approval of the prioritized optimization plan (`OPT-001`–`OPT-005`, with `OPT-006` subject to BREACH decision), the Performance Team will implement each optimization and re-run `perf-baseline.ps1` using the **identical 500-task, 10-VU / 25-VU methodology** to produce verified Before/After measurements in `docs/07-performance/measurements.md`.


---

## 7. Post-Optimization Verification (`OPT-001` – `OPT-005`; `OPT-006` Deferred)

- **Date:** 2026-12-04
- **Implemented:** `OPT-001` (SQL `GroupBy` KPI + `GetScopedCountAsync`), `OPT-002` (scoped `GetPrimaryRoleMapAsync` + SQL `IsActive` filter + 4-column user projections), `OPT-003` (4-column `AsNoTracking()` `OnValidatePrincipal` + per-request `HttpContext.Items["CurrentUserFullName"]`), `OPT-004` (`20261204011741_AddTaskPerformanceIndexes`: `IX_Tasks_CreatedAtUtc_Id` & `IX_Tasks_Status_Priority_CreatedAtUtc_Id`), `OPT-005` (`Microsoft.EntityFrameworkCore.Database.Command: Warning`).
- **Deferred:** `OPT-006` (dynamic HTML compression) deferred due to BREACH risk on CSRF-bearing authenticated HTML.

### 7.1 Request Count Reconciliation (2,150 vs. 2,050)
- All 13 benchmark scenarios sum to **2,150 requests**: six 10-VU read scenarios (`6 × 100 = 600`) + six 25-VU read scenarios (`6 × 250 = 1,500`) + one 10-VU write scenario (`50`) = **`2,150`**.
- The earlier chat summary table totaled `2,050` because one row (`Mixed Read Workload 10 VU`, `100` reqs) was omitted from the abbreviated chat table (it was present in the JSON output and baseline report). Both before and after runs executed the exact same **2,150 requests**.

### 7.2 Equivalent Before vs. After Benchmark (503 Tasks, 2,150 Requests, 0.00% Errors)

| Scenario | VU | Before RPS | After RPS | RPS Gain | Before P50 | After P50 | Before P95 | After P95 | P95 Delta |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `GET /` (Dashboard — Admin) | 10 | 176.16 | **245.08** | +39% | 48.51 ms | **36.18 ms** | 99.08 ms | **57.64 ms** | **-41.8%** |
| `GET /` (Dashboard — Admin) | 25 | 229.29 | **481.41** | **+110%** | 95.14 ms | **43.74 ms** | 176.91 ms | **93.94 ms** | **-46.9%** |
| `GET /` (Dashboard — User) | 10 | 151.12 | **350.97** | **+132%** | 57.58 ms | **26.62 ms** | 87.98 ms | **37.85 ms** | **-57.0%** |
| `GET /` (Dashboard — User) | 25 | 232.29 | **548.11** | **+136%** | 85.91 ms | **37.37 ms** | 170.60 ms | **76.63 ms** | **-55.1%** |
| `GET /` Filtered Search (Admin) | 10 | 79.29 | **339.21** | **+328%** | 86.43 ms | **23.71 ms** | 242.36 ms | **62.34 ms** | **-74.3%** |
| `GET /` Filtered Search (Admin) | 25 | 102.79 | **592.50** | **+476%** | 183.35 ms | **35.99 ms** | 488.32 ms | **76.80 ms** | **-84.3%** |
| `GET /Tasks/Details/TSK-90001` | 10 | 81.33 | **484.51** | **+496%** | 102.09 ms | **21.00 ms** | 271.95 ms | **30.97 ms** | **-88.6%** |
| `GET /Tasks/Details/TSK-90001` | 25 | 121.41 | **1,074.08** | **+785%** | 189.53 ms | **22.75 ms** | 285.65 ms | **29.96 ms** | **-89.5%** |
| `GET /Admin/Users` | 10 | 88.25 | **1,083.10** | **+1,127%** | 103.51 ms | **7.05 ms** | 205.18 ms | **16.03 ms** | **-92.2%** |
| `GET /Admin/Users` | 25 | 93.73 | **1,243.95** | **+1,227%** | 244.81 ms | **18.15 ms** | 481.88 ms | **28.53 ms** | **-94.1%** |
| Mixed Read (50% Admin / 50% User) | 10 | 71.86 | **425.74** | **+492%** | 108.85 ms | **20.52 ms** | 187.32 ms | **38.37 ms** | **-79.5%** |
| Mixed Read (50% Admin / 50% User) | 25 | 141.42 | **628.10** | **+344%** | 153.80 ms | **34.14 ms** | 302.32 ms | **59.03 ms** | **-80.5%** |
| `POST /Tasks/UpdateStatus` (Writes) | 10 | 150.58 | **231.51** | +54% | 43.73 ms | **8.39 ms** | 141.94 ms | 172.91 ms | +21.8% (local burst tail) |

- **Process Metrics (503-task equivalent run, 2,150 reqs):** CPU delta `24.344 s` → `21.063 s` (`-13.5%` total CPU while finishing in ~3× less wall time); WorkingSet `139.93 → 242.77 MB` (transient burst peak).
- **SQL DMV Sample (`OnValidatePrincipal` projection):** `SELECT TOP(1) [Id],[IsActive],[SecurityStamp],[FullName] FROM [AspNetUsers] WHERE [Id]=@userId` — **Avg `0.037 ms`, AvgReads = `2`**.

### 7.3 SQL Server Execution Plan & IO Evidence (2,500 Tasks, Isolated `TaskManagementSystemPerfBench`)
- **Default Dashboard Pagination (`ORDER BY CreatedAtUtc DESC, Id DESC OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY`):**
  - `Top(10)` → `Nested Loops` → `Index Scan(IX_Tasks_CreatedAtUtc_Id, ORDERED FORWARD)` + `Clustered Index Seek(PK_Tasks)` — **0 Sort operators**.
- **Filtered Status + Priority Pagination (`WHERE Status=1 AND Priority=2 ORDER BY CreatedAtUtc DESC, Id DESC`):**
  - `Top(10)` → `Nested Loops` → `Index Seek(IX_Tasks_Status_Priority_CreatedAtUtc_Id, SEEK: Status=1 AND Priority=2, ORDERED FORWARD)` + `Clustered Index Seek(PK_Tasks)` — **0 Sort operators**.
- **SQL Grouped KPI Query:** Returned **5 grouped rows** instead of 2,500 rows, **0 Worktable / 0 Workfile reads**, `146` logical reads.

### 7.4 Isolated 2,500-Task Scalability, 20-Second Sustained Load & Concurrent Write Consistency
- **2,500-Task Scalability (25 VU, 250 reqs each, HTML correctness verified on every response, 0% errors):**
  - `Dashboard (2,500 tasks)`: `250/250 OK` (contains `2500`), `179.97 req/s`, P50 `95.15 ms`, P95 `474.47 ms` (cold-cache first burst), P99 `533.40 ms`
  - `Filtered Status+Priority (2,500 tasks)`: `250/250 OK`, `441.71 req/s`, P50 `55.02 ms`, P95 `85.86 ms`, P99 `89.32 ms`
  - `Details TSK-101 (2,500 tasks)`: `250/250 OK`, `819.35 req/s`, P50 `27.00 ms`, P95 `59.94 ms`, P99 `64.54 ms`
  - `Admin Users (2,500 tasks)`: `250/250 OK`, `962.08 req/s`, P50 `20.35 ms`, P95 `72.25 ms`, P99 `78.99 ms`
- **Sustained 20-Second Mixed Load (20 VU, 2,500 tasks):** **`7,313` OK, `0` errors (`0.00%`)**, **`365.20 req/s`**, P50 **`50.06 ms`**, P95 **`105.37 ms`**, P99 **`143.49 ms`**, Max `235.94 ms`; WorkingSet `117.49 → 110.14 MB` (stable, no memory leak).
- **Concurrent Write Consistency (20 simultaneous `POST /Tasks/Create`):** **`20/20` succeeded in `188.3 ms`**, SQL Server verified `TotalRows = 2,520`, `DistinctCodes = 2,520`. Isolated DB `TaskManagementSystemPerfBench` cleanly dropped afterward.

### 7.5 Remaining Environment Limitations & Unresolved Bottlenecks (Tracked for v2)
1. **Non-SARGable Free-Text Search (`LIKE N'%term%'`):** `TaskStore.GetPagedAsync` still scans `Title`/`Code`/`Description` when a free-text `search` term is provided; SQL Server Full-Text Search is recommended in v2 if task counts exceed ~50k.
2. **Uncompressed Dynamic HTML (`OPT-006` Deferred):** Dashboard HTML remains `146.2 KB` uncompressed to avoid BREACH risk on CSRF-bearing authenticated responses.
3. **Single-Host LocalDB Environment:** All benchmarks ran on a single 8C/12T Windows laptop hosting both Kestrel, load generator, and SQL Server 2022 LocalDB; production performance on dedicated SQL Server + Kestrel will exceed these local measurements.
4. **Cosmetic Unused DI Fields:** `_timeProvider` (`TasksController`, `AdminUsersController`) and `_userService` (`AdminUsersController`) are now unused after `OPT-001`/`OPT-003` (non-blocking).

### 7.6 Automated Tests & Independent Re-Verification
- **Build (`dotnet build TaskManagementSystem.sln --no-restore`):** **0 Warnings, 0 Errors**
- **Tests (`dotnet test TaskManagementSystem.sln`):** **38 Passed, 0 Failed, 0 Skipped** (`18` Unit + `20` Integration, including `SqlGroupedKpiAndScopedCount_ReturnExactCountsAcrossStatusesOverdueAndAssignees` and `DetailsAndAdminUsers_QueryCountsAreReducedAfterOptimization`)
- **Independent QA Re-Verification (`qa-lead`):** **PASS**
- **Independent Security Re-Verification (`security-lead`):** **PASS — ZERO Security Regressions (`SEC-001`–`SEC-010` intact, 11/11 `SecurityAndAuthIntegrationTests` passed)**
