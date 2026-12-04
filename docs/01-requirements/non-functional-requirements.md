# Non-Functional Requirements — Task Management System (Final Phase 1)

> **Status**: Finalized for **Gate 1** Approval  
> **Project**: Task Management System (Pilot v1)

---

| ID | Category | Requirement | Metric | Target | Priority |
|---|---|---|---|---|---|
| **NFR-PERF-01** | Performance | Dashboard and task list pages shall load rapidly under normal single-server load. | Server response time (P95) for MVC page renders | <= 300 ms (local/staging) | Must-Have |
| **NFR-PERF-02** | Performance | Database queries for task lists and dashboard KPIs shall avoid N+1 queries and use server-side filtering/pagination. | Queries per dashboard request | <= 3 EF Core queries; `AsNoTracking()` for reads | Must-Have |
| **NFR-SEC-01** | Security | Passwords shall be hashed using ASP.NET Core Identity's default hasher; never stored in plaintext. | Password storage audit | 100% hashed via `UserManager<T>` | Must-Have |
| **NFR-SEC-02** | Security | All state-changing POST/PUT/DELETE MVC actions shall enforce anti-forgery tokens (CSRF protection). | `[ValidateAntiForgeryToken]` coverage | 100% of mutating forms/endpoints | Must-Have |
| **NFR-SEC-03** | Security | Authorization, task ownership, role-change guards, and last-active-admin protection shall be enforced server-side. | Authorization & privilege escalation tests | 0 unauthorized actions or escalations | Must-Have |
| **NFR-SEC-04** | Security | Application shall enforce HTTPS redirection, HSTS (in production), and HttpOnly/Secure/SameSite cookies. | Security header & cookie audit | 100% compliant | Must-Have |
| **NFR-AVAIL-01** | Availability | Application shall handle unhandled exceptions gracefully with a custom error page (no stack traces exposed in Production). | Error handling in Production | 0 raw exception pages exposed | Must-Have |
| **NFR-SCAL-01** | Scalability | Task list queries shall support pagination so performance remains stable as task volume grows. | Page size & query time at 10,000 tasks | <= 25 items/page; query <= 100 ms | Should-Have |
| **NFR-ACC-01** | Accessibility | English (LTR) UI shall meet WCAG 2.1 Level AA basics: semantic HTML, keyboard navigation, form labels, and >= 4.5:1 text contrast. | Accessibility audit | 0 critical WCAG A/AA violations | Must-Have |
| **NFR-USAB-01** | Usability | Layout shall be modern, professional, and responsive across mobile (375px), tablet (768px), and desktop (1280px+) viewports. | Visual & viewport check | 0 horizontal scrollbars; readable controls | Must-Have |
| **NFR-MAINT-01** | Maintainability | Every feature shall follow Clean Architecture + Vertical Slice + CQRS (Command/Query, Handler, Validator). | Architecture conformance audit | 100% of features follow 3-file slice pattern | Must-Have |
