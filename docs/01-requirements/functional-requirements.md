# Functional Requirements — Task Management System (Final Phase 1)

> **Status**: Finalized for **Gate 1** Approval  
> **Traceability**: Each FR maps to User Stories in `user-stories.md`.

---

## 1. Authentication & Identity (`FR-AUTH`)

| ID | Requirement | Priority | Traceability |
|---|---|---|---|
| **FR-AUTH-01** | The system shall allow a guest user to self-register with a unique email and a compliant password, automatically assigning the `User` role and signing them in immediately without email confirmation. | Must-Have | US-01 |
| **FR-AUTH-02** | The system shall allow an active registered user to log in using email and password, establishing an authenticated session cookie. | Must-Have | US-02 |
| **FR-AUTH-03** | The system shall block deactivated user accounts from logging in and invalidate/reject sessions for deactivated users. | Must-Have | US-02, US-08 |
| **FR-AUTH-04** | The system shall allow an authenticated user to log out and redirect unauthenticated users accessing protected routes to the login page. | Must-Have | US-02 |

---

## 2. Role-Based Access Control & Admin User Management (`FR-RBAC`)

| ID | Requirement | Priority | Traceability |
|---|---|---|---|
| **FR-RBAC-01** | The system shall support strictly two roles: `Admin` and `User`, enforced server-side via ASP.NET Core Identity and authorization policies. | Must-Have | US-01, US-03 |
| **FR-RBAC-02** | A `User` shall only be permitted to view, edit, and delete tasks where they are the creator or the assigned user. | Must-Have | US-03, US-05, US-06 |
| **FR-RBAC-03** | An `Admin` shall be permitted to view, edit, delete, and assign all tasks across all users. | Must-Have | US-03, US-04, US-05 |
| **FR-RBAC-04** | The system shall provide an Admin-only User Management page to list users, update a user's role (`Admin` or `User`), and deactivate/reactivate user accounts. | Must-Have | US-08 |
| **FR-RBAC-05** | The system shall prevent privilege escalation (only `Admin` can modify roles; registration/profile inputs cannot set roles) and shall prevent demoting or deactivating the **last active `Admin`** account. | Must-Have | US-08 |
| **FR-RBAC-06** | Unauthorized access attempts shall return HTTP 403 / Access Denied without exposing protected data. | Must-Have | US-03 |

---

## 3. Task Management (`FR-TASK`)

| ID | Requirement | Priority | Traceability |
|---|---|---|---|
| **FR-TASK-01** | Authenticated users shall be able to create a task with: Title (required, max 200 chars), Description (optional, max 2000 chars), Priority (`Low`, `Medium`, `High`, `Critical`), Status (`To Do`, `In Progress`, `Done`; default `To Do`), and Deadline (optional). | Must-Have | US-04 |
| **FR-TASK-02** | When a Deadline is provided during task creation, the system shall reject past deadlines with a clear validation error. | Must-Have | US-04 |
| **FR-TASK-03** | An `Admin` shall be able to assign or reassign a task to any active user; a `User` creates tasks for themselves. | Must-Have | US-04, US-05 |
| **FR-TASK-04** | Authorized users shall be able to view task details, edit task fields, and delete a task after a confirmation step. | Must-Have | US-05, US-06 |
| **FR-TASK-05** | The system shall visually highlight tasks whose Deadline is in the past and whose Status is not `Done` as **Overdue**. | Must-Have | US-07 |

---

## 4. Modern Responsive Dashboard (`FR-DASH`)

| ID | Requirement | Priority | Traceability |
|---|---|---|---|
| **FR-DASH-01** | Upon login, the user shall land on an English (LTR) dashboard displaying KPI cards: Total Tasks, To Do, In Progress, Done, and Overdue counts (scoped to user visibility). | Must-Have | US-07 |
| **FR-DASH-02** | The dashboard shall display a task table showing Title, Priority badge, Status badge, Assignee (where applicable), Deadline, and quick actions (View/Edit/Delete). | Must-Have | US-07 |
| **FR-DASH-03** | Users shall be able to search tasks by Title/Description and filter by Status and Priority (and Assignee for Admin). | Must-Have | US-07 |
| **FR-DASH-04** | The dashboard and all pages shall be modern, professional, and responsive across desktop (>=1280px), tablet (768px), and mobile (375px) viewports without horizontal overflow. | Must-Have | US-07 |
