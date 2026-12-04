# Phase 5 — Independent Security Audit Report: `TaskManagementSystem`

- **Audit Date:** 2026-12-04
- **Auditor:** CodeVerse Security Lead (`security-lead`)
- **Audit Mode:** Read-Only Independent Audit (No source code modified, no packages installed)
- **Target Codebase:** `C:\Users\hashiem\Desktop\TaskManagementSystem` (`Domain`, `Application`, `Infrastructure`, `Web`)
- **Live Target:** `https://localhost:7290` / `http://localhost:5038`
- **Framework / Stack:** ASP.NET Core MVC (.NET 10), Entity Framework Core, ASP.NET Core Identity, SQL Server, Tailwind CSS v4

---

## 1. Executive Verdict & Severity Summary

**Verdict: CONDITIONAL PASS (No Critical or High Vulnerabilities — 4 Medium Hardening Items Recommended Before Production)**

The application demonstrates strong foundational security engineering across Clean Architecture and Vertical Slice CQRS:
- Defense-in-depth RBAC and resource-level IDOR protection in both Controllers and all 10 Application Handlers.
- Immediate account deactivation and role-change enforcement via `CookieAuthenticationEvents.OnValidatePrincipal` and `SecurityStamp` rotation.
- Consistent CSRF protection (`[ValidateAntiForgeryToken]`) on all state-changing `POST` endpoints including `Logout`.
- Parameterized EF Core queries and zero unsafe XSS sinks (`@Html.Raw`, `innerHTML`, `eval`).
- Clean dependency posture: **0 vulnerable / 0 deprecated NuGet packages** and **0 npm vulnerabilities**, with **0 hardcoded secrets** in `src/`.

However, **4 Medium**, **5 Low**, and **1 Informational** findings were identified that should be remediated before production deployment (specifically: missing HTTP security headers, plaintext password echo in `Register.cshtml`, missing IP rate limiting on auth endpoints, and an unsafe `TaskCodeSeq` migration seed for non-empty databases).

| Severity | Count | Finding IDs |
|---|---:|---|
| **Critical** | 0 | — |
| **High** | 0 | — |
| **Medium** | 4 | `SEC-001`, `SEC-002`, `SEC-003`, `SEC-004` |
| **Low** | 5 | `SEC-005`, `SEC-006`, `SEC-007`, `SEC-008`, `SEC-009` |
| **Informational** | 1 | `SEC-010` |
| **Total** | **10** | — |

---

## 2. Verification & Scan Evidence Matrix

| Audit Area | Method | Result / Evidence |
|---|---|---|
| **NuGet Dependencies** | `dotnet list <proj>.csproj package --vulnerable --include-transitive` & `--deprecated` on all 4 `src` projects | **PASS** — 0 vulnerable, 0 deprecated packages (`Domain`, `Application`, `Infrastructure`, `Web`). Note: Solution-level `dotnet list TaskManagementSystem.sln` failed due to stray external project reference (`SEC-009`). |
| **npm Dependencies** | `npm audit --json` in `src/TaskManagementSystem.Web` | **PASS** — 0 vulnerabilities across 65 packages (1 prod, 65 dev). |
| **Secrets Scan** | Regex scan across all `src/` files (`.cs`, `.json`, `.cshtml`, `.js`, `.csproj`) | **PASS** — 0 hardcoded passwords, API keys, JWT secrets, or SQL credentials. `SeedAdmin` uses `dotnet user-secrets` (`UserSecretsId`). |
| **XSS Static Sink Scan** | Recursive scan of all `.cshtml` and `.js` for `Html.Raw`, `HtmlString`, `innerHTML`, `outerHTML`, `document.write`, `eval(`, `javascript:` | **PASS** — 0 matches. Razor auto-encodes all output; `dashboard.js` uses `textContent` exclusively. |
| **SQL Injection Static Scan** | Recursive scan of all `.cs` for `ExecuteSql`, `FromSql`, `SqlQuery`, `SqlCommand` | **PASS** — Only 2 `ExecuteSqlRawAsync` calls (`IdentityUserService.cs:256`, `TaskStore.cs:112`), both using static SQL strings with no user input and typed `SqlParameter` outputs. All other queries use parameterized EF Core LINQ. |
| **Live Security Headers Probe** | Live HTTP GET `https://localhost:7290/Account/Login` & `http://localhost:5038/Account/Login` | **FINDING (`SEC-001`, `SEC-005`)** — Missing `Content-Security-Policy`, `X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`; `Server: Kestrel` exposed; `.AspNetCore.Antiforgery.*` cookie missing `Secure` flag over HTTPS. |
| **Live Unauthenticated Access** | Live HTTP GET `/`, `/Tasks/Create`, `/Admin/Users` on `https://localhost:7290` | **PASS** — All 3 returned `302` redirecting to `https://localhost:7290/Account/Login?ReturnUrl=...`. |
| **Auth / RBAC / IDOR / CSRF / XSS Live POST Probes** | Attempted live authenticated PowerShell script against `https://localhost:7290` | **PARTIAL (Env Limit)** — Live authenticated POST probe script timed out waiting for OS-level unsandboxed command permission prompt (not retried per harness rules). All Auth, RBAC, IDOR, CSRF, Open-Redirect, Lockout, Immediate Deactivation, and Immediate Role-Change controls were independently verified via full static review of Controllers, Handlers, Views, `DependencyInjection.cs`, and `SecurityAndAuthIntegrationTests.cs` (13/13 integration tests in Phase 4). |

---

## 3. Detailed Findings

### [SEC-001] Missing HTTP Security Headers & Kestrel Server Banner Disclosure
- **Severity:** Medium
- **OWASP Category:** A05:2021 — Security Misconfiguration
- **Affected File(s):** `src/TaskManagementSystem.Web/Program.cs:16-75`
- **Evidence:** Live `GET https://localhost:7290/Account/Login` returned:
  ```text
  Content-Security-Policy : [MISSING]
  X-Content-Type-Options : [MISSING]
  X-Frame-Options : SAMEORIGIN   (emitted only by Antiforgery middleware on token pages)
  Referrer-Policy : [MISSING]
  Permissions-Policy : [MISSING]
  Strict-Transport-Security : [MISSING]  (Development mode; UseHsts() enabled in non-Dev)
  Server : Kestrel
  ```
- **Risk:** Without `Content-Security-Policy`, any future XSS regression has unrestricted script execution. Missing `X-Content-Type-Options: nosniff` permits MIME-sniffing attacks. Pages without antiforgery tokens lack `X-Frame-Options` clickjacking defense. `Server: Kestrel` exposes server technology to automated reconnaissance.
- **Recommended Fix:** In `Program.cs`, disable the Kestrel `Server` header and add a lightweight security headers middleware before `app.UseRouting()`:
  ```csharp
  builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

  // In middleware pipeline (before app.UseRouting()):
  app.Use(async (context, next) =>
  {
      context.Response.Headers["X-Content-Type-Options"] = "nosniff";
      context.Response.Headers["X-Frame-Options"] = "DENY";
      context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
      context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
      context.Response.Headers["Content-Security-Policy"] =
          "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
      await next();
  });
  ```

---

### [SEC-002] Plaintext Password & ConfirmPassword Echoed in HTML Response on Registration Validation Failure
- **Severity:** Medium
- **OWASP Category:** A02:2021 — Cryptographic Failures / A04:2021 — Insecure Design
- **Affected File(s):**
  - `src/TaskManagementSystem.Web/Views/Account/Register.cshtml:75-78`
  - `src/TaskManagementSystem.Web/Views/Account/Register.cshtml:118-120`
  - `src/TaskManagementSystem.Web/Controllers/AccountController.cs:100-143`
- **Evidence:**
  ```html
  <!-- Register.cshtml:75-78 -->
  <input asp-for="Password"
         id="reg-password"
         type="password"
         value="@Model.Password" ... />

  <!-- Register.cshtml:118-120 -->
  <input asp-for="ConfirmPassword"
         type="password"
         value="@Model.ConfirmPassword" ... />
  ```
- **Risk:** ASP.NET Core's `asp-for` TagHelper intentionally suppresses `value` on `type="password"` inputs so passwords are never echoed back in HTML. Explicitly adding `value="@Model.Password"` and `value="@Model.ConfirmPassword"` defeats this protection. On any registration validation error (e.g., duplicate email, invalid name), the user's plaintext password is sent back in the HTML response body—exposing it to browser View Source/DOM inspection, browser caching, reverse-proxy/WAF response logs, and shoulder surfing.
- **Recommended Fix:**
  1. Remove `value="@Model.Password"` (line 78) and `value="@Model.ConfirmPassword"` (line 120) from `Register.cshtml`.
  2. In `AccountController.Register` (POST), clear `model.Password = string.Empty; model.ConfirmPassword = string.Empty;` before returning `View(model)` on validation/creation errors.

---

### [SEC-003] Missing Rate Limiting on Authentication Endpoints (`/Account/Login`, `/Account/Register`)
- **Severity:** Medium
- **OWASP Category:** A07:2021 — Identification and Authentication Failures
- **Affected File(s):**
  - `src/TaskManagementSystem.Web/Program.cs:16-67`
  - `src/TaskManagementSystem.Web/Controllers/AccountController.cs:34-148`
- **Evidence:** Per-account lockout is properly configured (`MaxFailedAccessAttempts = 5`, `DefaultLockoutTimeSpan = 5 min`), but no ASP.NET Core rate limiter (`AddRateLimiter` / `UseRateLimiter` / `[EnableRateLimiting]`) is registered anywhere in `Program.cs` or `AccountController.cs`.
- **Risk:** Without IP-based rate limiting, attackers can perform low-and-slow password spraying across many accounts (staying under 5 attempts per email), mass-register spam accounts via `POST /Account/Register`, or intentionally trigger repeated 5-minute lockouts against known admin/user emails (lockout DoS).
- **Recommended Fix:** Use ASP.NET Core's built-in `System.Threading.RateLimiting` / `Microsoft.AspNetCore.RateLimiting` (zero external packages required):
  ```csharp
  builder.Services.AddRateLimiter(options =>
  {
      options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
      options.AddPolicy("auth", httpContext =>
          RateLimitPartition.GetFixedWindowLimiter(
              partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
              factory: _ => new FixedWindowRateLimiterOptions
              {
                  PermitLimit = 10,
                  Window = TimeSpan.FromMinutes(1),
                  QueueLimit = 0
              }));
  });
  ```
  Call `app.UseRateLimiter();` after `app.UseRouting();` and apply `[EnableRateLimiting("auth")]` to `AccountController.Login` (`[HttpPost]`) and `AccountController.Register` (`[HttpPost]`).

---

### [SEC-004] `TaskCodeSeq` Migration Unconditionally Starts at `101` — Unique-Key Collision Risk on Non-Empty Databases
- **Severity:** Medium
- **OWASP Category:** A08:2021 — Software and Data Integrity Failures / A04:2021 — Insecure Design
- **Affected File(s):**
  - `src/TaskManagementSystem.Infrastructure/Persistence/Migrations/20261129045049_AddTaskCodeSequence.cs:16-19`
  - `src/TaskManagementSystem.Infrastructure/Persistence/TaskStore.cs:103-119`
- **Evidence:**
  ```csharp
  migrationBuilder.CreateSequence<int>(
      name: "TaskCodeSeq",
      schema: "dbo",
      startValue: 101L);
  ```
  `TaskItemConfiguration.cs:64` enforces `builder.HasIndex(t => t.Code).IsUnique();`.
- **Risk:** If `AddTaskCodeSequence` is applied to any database that already contains tasks created under `InitialCreate` (e.g., `TSK-101`, `TSK-102`, ...), `NEXT VALUE FOR [dbo].[TaskCodeSeq]` returns `101`, generating duplicate code `TSK-101`. `SaveChangesAsync` throws an unhandled `DbUpdateException` (SQL Server unique constraint violation 2601/2627), causing HTTP 500 on every task creation until the sequence advances past the highest existing task code.
- **Recommended Fix:** Add a follow-up migration (or update pre-release migration) that resynchronizes `dbo.TaskCodeSeq` to `MAX(existing numeric suffix) + 1` (minimum `101`):
  ```sql
  DECLARE @nextVal INT;
  SELECT @nextVal = ISNULL(MAX(TRY_CAST(SUBSTRING([Code], 5, 20) AS INT)), 100) + 1
  FROM [dbo].[Tasks]
  WHERE [Code] LIKE 'TSK-%';

  IF @nextVal < 101 SET @nextVal = 101;
  DECLARE @sql NVARCHAR(200) = N'ALTER SEQUENCE [dbo].[TaskCodeSeq] RESTART WITH ' + CAST(@nextVal AS NVARCHAR(20)) + N';';
  EXEC sp_executesql @sql;
  ```

---

### [SEC-005] Antiforgery Cookie Missing `Secure` Flag Over HTTPS
- **Severity:** Low
- **OWASP Category:** A02:2021 — Cryptographic Failures / A05:2021 — Security Misconfiguration
- **Affected File(s):** `src/TaskManagementSystem.Web/Program.cs:18`
- **Evidence:** Live `GET https://localhost:7290/Account/Login` returned:
  ```text
  Set-Cookie: .AspNetCore.Antiforgery.P5yj_ze_twg=...; path=/; samesite=strict; httponly
  ```
  The `secure` flag is absent even on HTTPS because `AddAntiforgery` defaults to `CookieSecurePolicy.None`.
- **Risk:** If a client visits an HTTP endpoint on the same host (e.g., before HSTS preload or via misconfigured proxy), the antiforgery cookie could be transmitted in plaintext.
- **Recommended Fix:** Configure explicit antiforgery cookie hardening in `Program.cs`:
  ```csharp
  builder.Services.AddAntiforgery(options =>
  {
      options.Cookie.HttpOnly = true;
      options.Cookie.SameSite = SameSiteMode.Strict;
      options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
          ? CookieSecurePolicy.SameAsRequest
          : CookieSecurePolicy.Always;
  });
  ```

---

### [SEC-006] Wildcard `"AllowedHosts": "*"` in Base `appsettings.json`
- **Severity:** Low
- **OWASP Category:** A05:2021 — Security Misconfiguration
- **Affected File(s):** `src/TaskManagementSystem.Web/appsettings.json:8`
- **Evidence:** `"AllowedHosts": "*"` is set in the base production configuration file.
- **Risk:** If not overridden in production environment variables, ASP.NET Core accepts arbitrary `Host` headers, enabling Host Header Injection (poisoned links or cache poisoning behind reverse proxies).
- **Recommended Fix:** Set explicit production hostnames in `appsettings.Production.json` / deployment environment variables (e.g., `"AllowedHosts": "taskflow.example.com"`) and keep `localhost;127.0.0.1` in `appsettings.Development.json`.

---

### [SEC-007] `ErrorController` Performs Unprotected DB Query on 500 Errors & Accepts Unbounded Status Codes
- **Severity:** Low
- **OWASP Category:** A05:2021 — Security Misconfiguration / A04:2021 — Insecure Design
- **Affected File(s):** `src/TaskManagementSystem.Web/Controllers/ErrorController.cs:35-55`
- **Evidence:**
  1. Line 44: `Response.StatusCode = statusCode >= 400 ? statusCode : 500;` has no upper bound (`<= 599`), so `GET /Error/999` emits a non-standard HTTP status code `999`.
  2. Lines 50-52: `BuildModelAsync` awaits `_userService.GetUserByIdAsync(_currentUser.UserId, cancellationToken)` without `try/catch`. If a 500 error was triggered by a SQL Server outage, `/Error/500` throws a secondary unhandled exception inside the exception handler.
- **Recommended Fix:** Clamp `statusCode` to `statusCode is >= 400 and <= 599 ? statusCode : 500` and wrap `_userService.GetUserByIdAsync` in a `try/catch` that falls back to `User.Identity?.Name ?? "Guest"`.

---

### [SEC-008] Unauthenticated Email Enumeration on Registration
- **Severity:** Low
- **OWASP Category:** A07:2021 — Identification and Authentication Failures
- **Affected File(s):** `src/TaskManagementSystem.Web/Controllers/AccountController.cs:117-134`
- **Evidence:** `POST /Account/Register` surfaces ASP.NET Identity's `DuplicateEmail` / `DuplicateUserName` error messages directly to unauthenticated callers (`"Email '...' is already taken."`). (Note: `AccountController.Login` already properly returns a generic error banner and checks password before revealing deactivation.)
- **Risk:** Allows unauthenticated attackers to verify whether specific corporate emails have accounts in the workspace.
- **Recommended Fix:** Mitigate automated harvesting via `SEC-003` (IP rate limiting) for Pilot v1; in v2, adopt email-verification registration with a generic "If this email is eligible, check your inbox" response.

---

### [SEC-009] Broken External Project Reference in `TaskManagementSystem.sln` Breaks Solution-Wide Security Scanning
- **Severity:** Low
- **OWASP Category:** A05:2021 — Security Misconfiguration
- **Affected File(s):** `TaskManagementSystem.sln:22,106-117`
- **Evidence:**
  ```text
  Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "ShoolMangementCleanArchitecture", "..\..\..\..\D_Backup\tests backend\ShoolMangementCleanArchitecture\ShoolMangementCleanArchitecture.csproj", "{FB9950AC-0C96-41DF-964D-A35A0BBE6D4B}"
  ```
  Running `dotnet list TaskManagementSystem.sln package --vulnerable --include-transitive` exited with code `1` (`MSB3202: The project file ... was not found`).
- **Risk:** Breaks automated CI/CD builds and solution-level dependency/vulnerability scanning, and exposes local developer filesystem paths in source control.
- **Recommended Fix:** Remove the stray `ShoolMangementCleanArchitecture` project block and its `{FB9950AC-...}` configuration lines from `TaskManagementSystem.sln`.

---

### [SEC-010] Fail-Open UI Fallback in `_Layout.cshtml` & Missing Structured Security Event Logging (OWASP A09)
- **Severity:** Informational
- **OWASP Category:** A09:2021 — Security Logging and Monitoring Failures / Defense in Depth
- **Affected File(s):**
  - `src/TaskManagementSystem.Web/Views/Shared/_Layout.cshtml:6-10`
  - `src/TaskManagementSystem.Web/Controllers/AccountController.cs`
  - `src/TaskManagementSystem.Web/Controllers/AdminUsersController.cs`
- **Evidence:**
  1. `_Layout.cshtml:6-7` defaults `var isAdmin = shell?.IsAdmin ?? true;` and `var currentUserName = shell?.CurrentUserName ?? "Tariq Al-Mansoor";` when `Model` is not an `AppShellViewModel`. While server-side `[Authorize(Roles = "Admin")]` blocks unauthorized access, UI fallbacks should fail closed (`false`, `"Guest"`).
  2. Failed logins, lockouts, role changes, and user deactivations do not emit structured security audit logs via `ILogger`.
- **Recommended Fix:** Change `_Layout.cshtml` defaults to `false` / `"Guest"` / `"Standard User"`, and add structured `ILogger.LogWarning` / `LogInformation` events (without logging passwords or tokens) for failed logins, lockouts, and Admin user mutations.

---

## 4. Verified Strong Security Controls (No Issues Found)

- **Access Control & IDOR (OWASP A01):** All protected controllers carry `[Authorize]` or `[Authorize(Roles = "Admin")]`; all 10 Application Handlers independently enforce authentication, Admin role checks, and resource ownership (`IsAdmin || CreatedByUserId == UserId || AssignedToUserId == UserId`). Strict `[Bind(...)]` attributes prevent role/assignee overposting on `Register`, `Tasks/Create`, and `Tasks/Edit`.
- **Session & Identity Hardening (OWASP A07):** Password policy (`RequiredLength = 8`, upper/lower/digit), lockout (`5` attempts / `5 min`), `HttpOnly`, `SameSite=Lax`, `SecurePolicy = Always` (non-Dev), `8h` sliding expiration, `Url.IsLocalUrl` open-redirect guard, and immediate deactivation & role-change enforcement in `OnValidatePrincipal`.
- **CSRF Protection (OWASP A08):** `[ValidateAntiForgeryToken]` on every `POST` action (`Login`, `Register`, `Logout`, `Create`, `Edit`, `UpdateStatus`, `Reassign`, `Delete`, `UpdateRole`, `ToggleStatus`) matched by `@Html.AntiForgeryToken()` in all forms.
- **Injection & XSS Prevention (OWASP A03):** Parameterized EF Core LINQ throughout; 0 raw XSS sinks; `textContent` used in `dashboard.js`.
- **Database Integrity & Concurrency:** `ConcurrencyStamp` optimistic concurrency token on `TaskItem`, `DeleteBehavior.Restrict` on user FKs, and SQL Server `Serializable` transaction + `sp_getapplock` (`TaskFlow_AdminRoleGuard`) protecting the Last-Active-Admin invariant.
- **Supply Chain & Secrets (OWASP A06 / A02):** 0 vulnerable NuGet/npm packages, 0 hardcoded secrets in `src/`.

---

## 5. Recommended Next Steps (Awaiting Owner Approval at Gate 5)

1. Remediate the **4 Medium** findings (`SEC-001`–`SEC-004`) and **5 Low** findings (`SEC-005`–`SEC-009`) before production release.
2. Re-run `dotnet test` + live header/cookie/register-echo/rate-limit verification after remediation to formally close each finding with re-test evidence.


---

## 6. Re-Verification Addendum (2026-12-04)

- **Re-Verification Mode:** Independent, read-only code inspection + fresh solution-wide CLI & test execution.
- **Final Verdict:** **PASS** — All 9 remediated findings (`SEC-001`–`SEC-007`, `SEC-009`, `SEC-010`) are **VERIFIED FIXED**, and `SEC-008` is **MITIGATED (v1)** via `SEC-003` IP rate limiting.

### Independent Test & Tooling Execution
- `dotnet list TaskManagementSystem.sln package --vulnerable --include-transitive`: **PASS (Exit 0)** — 0 vulnerable packages across all 6 projects (`Web`, `Domain`, `Application`, `Infrastructure`, `UnitTests`, `IntegrationTests`).
- `dotnet test TaskManagementSystem.sln`: **PASS (Exit 0)** — `UnitTests`: **18/18 passed**; `IntegrationTests`: **18/18 passed** (including all 5 new security regression tests).

### Per-Finding Re-Verification Matrix

| ID | Original Severity | Status | Evidence (File:Line & Verification) |
|---|---|---|---|
| **SEC-001** | Medium | **VERIFIED FIXED** | `Program.cs:21` disables Kestrel `Server` header (`AddServerHeader = false`). `Program.cs:102-117` emits `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy`, and `Content-Security-Policy` (`script-src 'self'`, `frame-ancestors 'none'`, `object-src 'none'`). Verified by passing `SecurityHeaders_ArePresent_AndKestrelServerHeaderIsAbsent` (`SecurityAndAuthIntegrationTests.cs:268-286`). |
| **SEC-002** | Medium | **VERIFIED FIXED** | `Register.cshtml:75-83` and `117-124` removed explicit `value="@Model.Password"` and `value="@Model.ConfirmPassword"` attributes so ASP.NET Core `InputTagHelper` suppresses password echo. Verified by passing `RegisterValidationFailure_NeverEchoesSubmittedPasswordsInHtml` (`SecurityAndAuthIntegrationTests.cs:289-309`). |
| **SEC-003** | Medium | **VERIFIED FIXED** | `Program.cs:37-56,121` registers built-in `AddRateLimiter` (`AuthEndpoints`, 10 req/60s per IP, HTTP 429) and `app.UseRateLimiter()`. `AccountController.cs:40,109` applies `[EnableRateLimiting("AuthEndpoints")]` to `POST Login` and `POST Register`. Verified by passing `AuthEndpoints_RateLimiting_Returns429WhenPermitLimitExceeded` (`SecurityAndAuthIntegrationTests.cs:312-338`). |
| **SEC-004** | Medium | **VERIFIED FIXED** | New migration `20261203224523_SyncTaskCodeSequence.cs:13-39` inspects `dbo.Tasks` (`TSK-%`) and `sys.sequences` and advances `dbo.TaskCodeSeq` above the max existing numeric suffix (never rewinding). Verified by passing `SyncTaskCodeSequenceMigration_PopulatedDatabase_AdvancesSequenceAboveExistingCodes` (`ConcurrencyAndDatabaseIntegrationTests.cs:412-455`, `TSK-250` → `TSK-251`). |
| **SEC-005** | Low | **VERIFIED FIXED** | `Program.cs:27-34` configures `AddAntiforgery` with `HttpOnly = true`, `SameSite = SameSiteMode.Strict`, and `SecurePolicy = SameAsRequest` (Dev) / `Always` (non-Dev). |
| **SEC-006** | Low | **VERIFIED FIXED** | `appsettings.json:8` tightened from `"*"` to `"localhost;127.0.0.1"` (override via production env vars on deployment). |
| **SEC-007** | Low | **VERIFIED FIXED** | `ErrorController.cs:44-45` clamps `statusCode` to `400..599` (else `500`); `ErrorController.cs:54-62` wraps `_userService.GetUserByIdAsync` in `try/catch` to prevent secondary crashes on DB outages. Verified by passing `ErrorEndpoint_OutOfRangeStatusCode_ClampedTo500` (`SecurityAndAuthIntegrationTests.cs:341-347`). |
| **SEC-008** | Low | **MITIGATED (v1)** | Automated registration email enumeration is throttled by `SEC-003` (`[EnableRateLimiting("AuthEndpoints")]` on `AccountController.cs:109`). Full email-verification flow remains deferred to v2 per Pilot v1 scope (`FR-AUTH-01`). |
| **SEC-009** | Low | **VERIFIED FIXED** | Stray `ShoolMangementCleanArchitecture` project removed from `TaskManagementSystem.sln`. Solution-wide `dotnet list TaskManagementSystem.sln package --vulnerable --include-transitive` and `dotnet test TaskManagementSystem.sln` now succeed with exit code `0`. |
| **SEC-010** | Info | **VERIFIED FIXED** | `_Layout.cshtml:6-10` now fails closed (`isAdmin = false`, `User`, `Standard User`). Structured `SecurityEvent=...` audit logging added in `AccountController.cs:53,63,70,78,84,157,169` and `AdminUsersController.cs:115,121,140,146` without logging secrets/passwords. |

### Operational Notes for Production Deployment
1. **Reverse Proxy IP Forwarding (`SEC-003`):** When deploying behind Nginx/IIS/cloud load balancer, enable `UseForwardedHeaders` with `KnownProxies`/`KnownNetworks` so `RemoteIpAddress` partitions rate limits by real client IP.
2. **Production `AllowedHosts` (`SEC-006`):** Set `AllowedHosts` via production environment variables to the exact deployed domain(s).
3. **CSP `style-src` (`SEC-001`):** `style-src 'self' 'unsafe-inline'` is currently permitted solely for KPI progress-bar inline width styles while `script-src 'self'` remains strict. Consider moving KPI bar widths to CSS custom properties/classes in v2 to drop `'unsafe-inline'` from `style-src` as well.
