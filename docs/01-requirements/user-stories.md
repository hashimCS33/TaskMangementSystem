# User Stories & Acceptance Criteria — Task Management System (Final Phase 1)

> **Status**: Finalized for **Gate 1** Approval  
> **Format**: Gherkin (`Feature` / `Scenario` / `Given` / `When` / `Then`)

---

## US-01: User Self-Registration

```gherkin
Feature: User Self-Registration
  As a new user
  I want to register an account with my email and password
  So that I can immediately access the Task Management System

  Scenario: Successful registration with automatic User role
    Given I am an unauthenticated visitor on the Register page
    When I enter a valid unique email and a compliant password and submit
    Then my account is created with the "User" role
    And I am signed in immediately and redirected to the Dashboard (no email confirmation required)

  Scenario: Registration fails with duplicate email
    Given an account with email "nadia@example.com" already exists
    When I submit the registration form with "nadia@example.com"
    Then registration fails with a validation message indicating the email is already in use
```

---

## US-02: User Login, Deactivation Check & Logout

```gherkin
Feature: User Authentication
  As a registered user
  I want to log in and log out securely
  So that my tasks remain protected

  Scenario: Successful login for active user
    Given I am an active registered user on the Login page
    When I submit valid credentials
    Then I am authenticated and redirected to the Dashboard

  Scenario: Blocked login for deactivated user
    Given my account has been deactivated by an Admin
    When I submit valid credentials on the Login page
    Then login fails with a clear account-deactivated message
    And no session cookie is issued

  Scenario: Logout
    Given I am logged in
    When I click Logout
    Then my session cookie is cleared and I am redirected to the Login page
```

---

## US-03: Role-Based Access Control (Admin vs User)

```gherkin
Feature: Role-Based Access Control
  As a System Administrator
  I want strict separation between Admin and User permissions
  So that regular users only access their own or assigned tasks and cannot access Admin controls

  Scenario: Regular user blocked from Admin area
    Given I am logged in with the "User" role
    When I navigate to the Admin User Management route
    Then the system denies access with an Access Denied (403) response

  Scenario: Regular user sees only owned or assigned tasks
    Given I am logged in as "User" A
    And Task #1 is created by A, Task #2 is assigned to A, and Task #3 belongs solely to User B
    When I open the Dashboard
    Then I see Task #1 and Task #2
    And I do not see Task #3

  Scenario: Admin accesses all tasks
    Given I am logged in with the "Admin" role
    When I open the Dashboard
    Then I can view and manage tasks across all users
```

---

## US-04: Create Task (With Optional Deadline & Past-Date Rejection)

```gherkin
Feature: Create Task
  As an authenticated user
  I want to create a task with a title, optional description, priority, status, and optional deadline
  So that I can track my work

  Scenario: Successfully create a task without a deadline
    Given I am logged in
    When I submit the Create Task form with Title "Review Sprint Docs", Priority "Medium", Status "To Do", and no Deadline
    Then the task is saved to the database
    And I see the new task listed on the Dashboard

  Scenario: Reject past deadline on task creation
    Given I am on the Create Task form
    When I submit the form with a Deadline in the past
    Then the task is not saved
    And a validation error states that the deadline cannot be in the past

  Scenario: Admin assigns a task to a specific user
    Given I am logged in as an "Admin"
    When I create a task and select an active user as Assignee
    Then the task is saved and visible on that user's Dashboard
```

---

## US-05: View and Update Task

```gherkin
Feature: View and Update Task
  As an authorized user
  I want to edit a task's details, priority, status, and deadline
  So that my task list reflects current progress

  Scenario: Update status of an owned or assigned task
    Given I am logged in as a "User" and Task #10 is assigned to me
    When I edit Task #10 and change its status to "Done" and save
    Then the updated status "Done" is persisted and reflected in the Dashboard KPIs

  Scenario: Prevent editing another user's unassigned task
    Given I am logged in as a "User" who neither created nor is assigned to Task #42
    When I attempt to view or edit Task #42
    Then the system denies the request with Access Denied (403)
```

---

## US-06: Delete Task

```gherkin
Feature: Delete Task
  As an authorized user
  I want to delete a task after confirmation
  So that obsolete tasks are removed safely

  Scenario: Delete an authorized task after confirmation
    Given I own Task #15 titled "Obsolete Draft"
    When I initiate Delete and confirm the deletion
    Then the task is removed from the system and no longer appears on the Dashboard
```

---

## US-07: Responsive Dashboard, KPI Cards, Search & Filters

```gherkin
Feature: Modern Responsive Dashboard
  As a user
  I want an English (LTR), responsive dashboard with KPI cards, a task table, search, and filters
  So that I can track and prioritize tasks on any device

  Scenario: Dashboard displays KPI cards and task table
    Given I have tasks in "To Do", "In Progress", and "Done"
    When I view the Dashboard
    Then I see KPI cards for Total, To Do, In Progress, Done, and Overdue
    And I see a task table (no Kanban board) with quick actions

  Scenario: Search and filter tasks
    Given I have multiple tasks
    When I enter a search keyword and filter by Priority "Critical" and Status "In Progress"
    Then only matching tasks are displayed in the task table

  Scenario: Overdue task highlight
    Given a task has Status "To Do" and its Deadline has now passed
    When I view the Dashboard
    Then the task row displays an "Overdue" indicator
```

---

## US-08: Admin User Management (Roles, Deactivation & Safeguards)

```gherkin
Feature: Admin User Management
  As an Admin
  I want to manage user roles and account active status safely
  So that access control remains secure and the system never loses all Admins

  Scenario: Admin promotes a User to Admin
    Given I am logged in as an "Admin" on the User Management page
    When I change user "nadia@example.com" role from "User" to "Admin"
    Then the user's role is updated in ASP.NET Core Identity

  Scenario: Admin deactivates a regular user account
    Given I am logged in as an "Admin"
    When I deactivate user "nadia@example.com"
    Then the account is marked inactive and the user can no longer log in

  Scenario: Protect the last active Admin from demotion or deactivation
    Given there is only one active "Admin" account in the system
    When that Admin attempts to demote themselves to "User" or deactivate their own account
    Then the system rejects the action with a clear error message
    And the account remains an active "Admin"

  Scenario: Prevent privilege escalation by regular User
    Given I am logged in with the "User" role
    When I send a direct POST request to the role-change or deactivation endpoint
    Then the system rejects the request with HTTP 403 Forbidden
```
