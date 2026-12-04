# Handoff: Phase 5 (Security Audit) → Phase 6 (Performance Optimization)

- **Date:** 2026-12-04
- **Source Team:** Security Team (`security-lead`)
- **Target Team:** Performance Team (`performance-lead`)
- **Approved Gate:** Gate 5 — Approved by Owner for Pilot v1 on `2026-12-04`.

## Security Controls That MUST Be Preserved in Phase 6
- All `SEC-001`–`SEC-010` controls: Kestrel `AddServerHeader = false`, HTTP security headers & strict `script-src 'self'` CSP, no plaintext password echo, built-in IP rate limiting (`AuthEndpoints`), monotonic `dbo.TaskCodeSeq` (`SyncTaskCodeSequence`), `Secure` Antiforgery cookie, restricted `AllowedHosts`, resilient `ErrorController`, fail-closed `_Layout.cshtml`, structured `SecurityEvent` logging.
- Immediate account deactivation & role-change enforcement (`OnValidatePrincipal` in `DependencyInjection.cs`) — any caching proposal MUST NOT delay deactivation/role-change enforcement beyond acceptable security guarantees or weaken `SecurityStamp` invalidation.
- Resource-level authorization (`FR-RBAC-02`/`03`), optimistic concurrency (`Guid ConcurrencyStamp`), transactional Last-Active-Admin guard (`sp_getapplock` + `Serializable`), and `DeleteBehavior.Restrict`.
- Residual v1 risk & production requirements recorded in `docs/status/approval-ledger.md` (`SEC-008` v2 email verification, `UseForwardedHeaders`, production `AllowedHosts`, v2 `style-src` tightening).

## Inputs Provided
- Application source: `C:\Users\hashiem\Desktop\TaskManagementSystem\src\`
- Test suites: `C:\Users\hashiem\Desktop\TaskManagementSystem\tests\` (`36/36` passing)
- Security report: `docs/06-security/security-audit-report.md`
- Live local server: `https://localhost:7290` (`admin@taskflow.io` / `AdminPass123!`, `user@taskflow.io` / `UserPass123!`)

## Constraints (Baseline Phase — Read-Only)
- **Do NOT modify application source code** or install any unapproved NuGet/npm dependencies during baseline measurement.
- **Single agent (`performance-lead`)** under Rule 12.
- Clean up any temporary benchmark rows/files after load testing.

## Definition of Done
- Formal baseline report written to `docs/07-performance/performance-baseline-report.md` with:
  - Real concurrent authenticated load test results: p50, p95, p99 latency, throughput (req/s), error rates, CPU & RAM of `TaskManagementSystem.Web`, and SQL Server/EF Core DB performance.
  - Review of EF Core queries, indexes, pagination, and concurrency.
  - Clear distinction between application bottlenecks vs. LocalDB/hardware limitations.
  - Prioritized, evidence-backed optimization recommendations that preserve all security controls.
- Stop and await Owner approval before any code optimization, Gate 6 approval, or Phase 7.
