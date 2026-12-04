# Scope Boundaries — Task Management System (Final Phase 1)

> **Status**: Finalized for **Gate 1** Approval  
> **Project**: Task Management System (Pilot v1)  
> **Project Directory**: `C:\Users\hashiem\Desktop\TaskManagementSystem`  
> **Approved Stack**: ASP.NET Core MVC (.NET 10), ASP.NET Core Identity, EF Core, SQL Server, Clean Architecture + Vertical Slice Architecture + CQRS

---

## 1. In-Scope (Pilot v1)

1. **Authentication & Account Management**
   - Self-registration (email + password) via ASP.NET Core Identity, automatically assigning the `User` role and signing the user in immediately (no email confirmation for local pilot).
   - Login and logout with secure cookie-based authentication.
   - Deactivated users blocked from logging in or maintaining active sessions.
2. **Role-Based Access Control (RBAC) & Admin User Management**
   - Strictly two roles: `Admin` and `User`.
   - Seeded initial `Admin` account on startup.
   - `User` can view and manage (edit/delete) only tasks they created (`CreatedByUserId`) or tasks assigned to them (`AssignedToUserId`).
   - `Admin` can view and manage all tasks and assign tasks to any active user.
   - Dedicated **Admin User Management** page: list users, change roles (`Admin` ↔ `User`), and deactivate/reactivate accounts.
   - Security guards: prevent privilege escalation (only `Admin` can change roles; server-side validation) and protect the **last active `Admin`** from demotion or deactivation.
3. **Task Management (CRUD)**
   - Create, view, edit, and delete tasks.
   - Fields: Title (required, max 200 chars), Description (optional, max 2000 chars), Priority (`Low`, `Medium`, `High`, `Critical`), Status (`To Do`, `In Progress`, `Done`), Deadline (optional; **past deadlines rejected on creation**), CreatedBy, AssignedTo (optional), CreatedAt/UpdatedAt timestamps.
   - Visual indicator for overdue tasks (Deadline in the past and Status != `Done`).
4. **Modern, Responsive Dashboard (English Only / LTR)**
   - Summary KPI cards (Total Tasks, To Do, In Progress, Done, Overdue).
   - Task table with search (by Title/Description) and filters (Status, Priority, and Assignee for Admin).
   - Responsive layout supporting desktop, tablet, and mobile viewports.
5. **Architecture & Engineering Standards**
   - Clean Architecture + Vertical Slice Architecture + CQRS (3-file slice: Command/Query, Handler, Validator).
   - EF Core with SQL Server and code-first migrations.

---

## 2. Out-of-Scope (Excluded from Pilot v1)

1. **Kanban Board** (explicitly excluded for v1 — KPI cards + task table only).
2. **Multi-language / Arabic RTL UI** (English LTR only for v1).
3. **Email Confirmation / Password Reset Emails / Notifications** (email/SMS/push).
4. **Real-Time Updates** (SignalR).
5. **Collaboration Extras** (comments, attachments, @mentions).
6. **External Auth / 2FA** (OAuth/SSO) and **Multi-Tenancy**.
7. **Public REST/GraphQL APIs** for third-party/mobile clients.
