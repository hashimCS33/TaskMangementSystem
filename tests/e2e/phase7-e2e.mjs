import { createRequire } from 'module';
import { execSync } from 'child_process';

// Resolve Playwright cleanly from standard Node module resolution (local node_modules or NODE_PATH).
// From a fresh clone: npm install --no-save playwright && npx playwright install chromium
const require = createRequire(import.meta.url);
let chromium;
try {
    ({ chromium } = require('playwright'));
} catch {
    console.error('Playwright not found. From a fresh clone, run: npm install --no-save playwright && npx playwright install chromium (or set NODE_PATH to an existing Playwright node_modules directory).');
    process.exit(1);
}

// TEST-ONLY SYNTHETIC LOCAL CREDENTIALS — NEVER USE IN PRODUCTION (override via environment variables)
const BASE_URL = process.env.TASKFLOW_BASE_URL || 'https://localhost:7290';
const SQL_SERVER = process.env.TASKFLOW_SQL_SERVER || '(localdb)\\mssqllocaldb';
const DB_NAME = process.env.TASKFLOW_DB_NAME || 'TaskManagementSystemDb';
const TEST_ADMIN_EMAIL = process.env.TASKFLOW_TEST_ADMIN_EMAIL || 'admin@taskflow.io';
const TEST_ADMIN_PASS = process.env.TASKFLOW_TEST_ADMIN_PASSWORD || 'AdminPass123!';
const TEST_USER_EMAIL = process.env.TASKFLOW_TEST_USER_EMAIL || 'user@taskflow.io';
const TEST_EMAIL = `e2e-${Date.now()}@taskflow.io`;
const TEST_PASS = 'E2ePass123!'; // TEST-ONLY ephemeral synthetic password
const results = [];
const pageErrors = [];
const cspErrors = [];

function sqlScalar(query) {
    const out = execSync(
        `sqlcmd -I -l 30 -S "${SQL_SERVER}" -d "${DB_NAME}" -h -1 -W -Q "SET NOCOUNT ON; ${query.replace(/"/g, '\\"')}"`,
        { encoding: 'utf8' }
    );
    return out.split(/\r?\n/).map(l => l.trim()).filter(Boolean)[0] ?? '';
}

function record(name, passed, detail = '') {
    results.push({ name, passed, detail });
    console.log(`[${passed ? 'PASS' : 'FAIL'}] ${name}${detail ? ' — ' + detail : ''}`);
    if (!passed) throw new Error(`E2E FAILED: ${name} — ${detail}`);
}

const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1280, height: 800 } });
const page = await context.newPage();

page.on('pageerror', err => pageErrors.push(err.message));
page.on('console', msg => {
    if (msg.type() === 'error' && msg.text().toLowerCase().includes('content security policy')) {
        cspErrors.push(msg.text());
    }
});

let createdAdminTaskCode = null;
let createdUserTaskCode = null;

try {
    // 1. Unauthenticated redirect
    await page.goto(BASE_URL + '/');
    record('01. Unauthenticated redirect to Login', page.url().includes('/Account/Login'), page.url());

    // 2. Login Show/Hide password & invalid credentials alert
    await page.fill('#Email', TEST_ADMIN_EMAIL);
    await page.fill('#login-password', 'WrongPass999!');
    await page.click('[data-toggle-password="login-password"]');
    const shownType = await page.getAttribute('#login-password', 'type');
    await page.click('[data-toggle-password="login-password"]');
    const hiddenType = await page.getAttribute('#login-password', 'type');
    await page.click('button[type="submit"]');
    await page.waitForSelector('[role="alert"]');
    const alertText = await page.textContent('[role="alert"]');
    record('02. Login toggle & invalid credentials alert',
        shownType === 'text' && hiddenType === 'password' && alertText.includes('Invalid email or password'),
        `toggle=${shownType}/${hiddenType}`);

    // 3. Register page: mismatch check (no password echo) + live rules + valid registration
    await page.goto(BASE_URL + '/Account/Register');
    await page.fill('#FullName', 'E2E Test User');
    await page.fill('#Email', TEST_EMAIL);
    await page.fill('#reg-password', TEST_PASS);
    await page.fill('#ConfirmPassword', 'MismatchPass999!');
    const ruleText = await page.textContent('#reg-pwd-rules');
    await page.click('button[type="submit"]');
    await page.waitForSelector('[role="alert"]');
    const regFailHtml = await page.content();
    const pwdNotEchoed = !regFailHtml.includes(TEST_PASS) && !regFailHtml.includes('MismatchPass999!');
    record('03a. Register validation & no password echo (SEC-002)', pwdNotEchoed && ruleText.includes('✓'), 'passwords absent from HTML');

    await page.fill('#reg-password', TEST_PASS);
    await page.fill('#ConfirmPassword', TEST_PASS);
    await page.click('button[type="submit"]');
    await page.waitForURL(url => url.pathname === '/');
    const userScope = await page.textContent('main');
    const dbUserActive = sqlScalar(`SELECT IsActive FROM AspNetUsers WHERE Email='${TEST_EMAIL}'`);
    record('03b. Register new Standard User & DB persistence', userScope.includes('Scope: My Tasks') && dbUserActive === '1', `email=${TEST_EMAIL}`);

    // 4. Standard User Create Task (validation + valid create + DB check)
    await page.click('header a:has-text("New Task")');
    await page.waitForURL(url => url.pathname === '/Tasks/Create');
    await page.click('main button[type="submit"]');
    await page.waitForSelector('[role="alert"]');
    await page.fill('#Title', 'E2E User Workflow Task');
    await page.fill('#Description', 'Created by Playwright E2E');
    await page.selectOption('#Priority', 'High');
    await page.selectOption('#Status', 'To Do');
    await page.click('main button[type="submit"]');
    await page.waitForURL(url => url.pathname === '/');
    createdUserTaskCode = await page.locator('tr[data-task-code]').first().getAttribute('data-task-code');
    const dbCreatedTitle = sqlScalar(`SELECT Title FROM Tasks WHERE Code='${createdUserTaskCode}'`);
    record('04. Standard User Create Task & DB verification', dbCreatedTitle === 'E2E User Workflow Task', `code=${createdUserTaskCode}`);

    // 5. View Details & Quick Status Update + DB check
    await page.locator(`tr[data-task-code="${createdUserTaskCode}"] a:has-text("View")`).click();
    await page.waitForURL(url => url.pathname.includes(`/Tasks/Details/${createdUserTaskCode}`));
    await page.locator('form button:has-text("In Progress")').click();
    await page.waitForSelector('[role="status"]');
    const dbStatus1 = sqlScalar(`SELECT Status FROM Tasks WHERE Code='${createdUserTaskCode}'`);
    record('05. Details Quick Status Update (In Progress) & DB check', dbStatus1 === '1', `Status=${dbStatus1}`);

    // 6. Edit Task + DB check
    await page.click('a:has-text("Edit Task")');
    await page.waitForURL(url => url.pathname.includes(`/Tasks/Edit/${createdUserTaskCode}`));
    await page.fill('#Title', 'E2E User Task Edited');
    await page.selectOption('#Priority', 'Critical');
    await page.selectOption('#Status', 'Done');
    await page.click('button:has-text("Save Changes")');
    await page.waitForURL(url => url.pathname.includes(`/Tasks/Details/${createdUserTaskCode}`));
    const dbEdited = sqlScalar(`SELECT CONCAT(Title, '|', Priority, '|', Status) FROM Tasks WHERE Code='${createdUserTaskCode}'`);
    record('06. Edit Task (Title, Critical, Done) & DB check', dbEdited === 'E2E User Task Edited|3|2', dbEdited);

    // 7. Search, Filter & Reset on Dashboard
    await page.goto(BASE_URL + '/');
    await page.fill('#search-tasks', 'E2E User Task Edited');
    await page.selectOption('#filter-status', 'Done');
    await page.waitForLoadState('networkidle');
    const filteredCount = await page.locator(`tr[data-task-code="${createdUserTaskCode}"]`).count();
    await page.click('#reset-filters-btn');
    await page.waitForLoadState('networkidle');
    record('07. Dashboard Search, Filter & Reset', filteredCount === 1 && !page.url().includes('status=Done'), `matched=${filteredCount}`);

    // 8. Delete Task via Native <dialog> (Cancel then Confirm) + DB check
    await page.locator(`tr[data-task-code="${createdUserTaskCode}"] button[data-delete-id="${createdUserTaskCode}"]`).click();
    await page.waitForSelector('#delete-dialog[open]');
    await page.click('#cancel-delete-btn');
    const stillOpen = await page.locator('#delete-dialog[open]').count();
    await page.locator(`tr[data-task-code="${createdUserTaskCode}"] button[data-delete-id="${createdUserTaskCode}"]`).click();
    await page.waitForSelector('#delete-dialog[open]');
    await page.click('#confirm-delete-btn');
    await page.waitForURL(url => url.pathname === '/');
    const dbAfterDelete = sqlScalar(`SELECT COUNT(*) FROM Tasks WHERE Code='${createdUserTaskCode}'`);
    record('08. Delete Task via Native Dialog & DB removal', stillOpen === 0 && dbAfterDelete === '0', `remaining=${dbAfterDelete}`);
    createdUserTaskCode = null;

    // 9. Standard User RBAC Denial on /Admin/Users
    const adminResp = await page.goto(BASE_URL + '/Admin/Users');
    const deniedHeading = await page.textContent('main');
    const hasAdminNav = await page.locator('aside a:has-text("User Management")').count();
    record('09. Standard User denied /Admin/Users (403)', adminResp.status() === 403 && deniedHeading.includes('403 — Access Denied') && hasAdminNav === 0, `status=${adminResp.status()}`);

    // 10. Sign Out (POST form)
    await page.click('aside button:has-text("Sign Out")');
    await page.waitForURL(url => url.pathname === '/Account/Login');
    await page.goto(BASE_URL + '/');
    record('10. Sign Out invalidates session', page.url().includes('/Account/Login'), page.url());

    // 11. Admin Login & Full Workspace Scope
    await page.fill('#Email', TEST_ADMIN_EMAIL);
    await page.fill('#login-password', TEST_ADMIN_PASS);
    await page.click('button[type="submit"]');
    await page.waitForURL(url => url.pathname === '/');
    const adminScope = await page.textContent('main');
    const hasAssigneeFilter = await page.locator('#filter-assignee').count();
    record('11. Admin Login & All-Workspace Scope', adminScope.includes('Scope: All Workspace Tasks') && hasAssigneeFilter === 1, 'Assignee filter visible');

    // 12. Admin Create Task assigned to Standard User & Quick Reassign + DB check
    const userId = sqlScalar(`SELECT Id FROM AspNetUsers WHERE Email='${TEST_USER_EMAIL}'`);
    const adminId = sqlScalar(`SELECT Id FROM AspNetUsers WHERE Email='${TEST_ADMIN_EMAIL}'`);
    await page.click('header a:has-text("New Task")');
    await page.waitForURL(url => url.pathname === '/Tasks/Create');
    await page.fill('#Title', 'E2E Admin Reassign Task');
    await page.selectOption('#Priority', 'Medium');
    await page.selectOption('#Status', 'To Do');
    await page.selectOption('#AssigneeId', userId);
    await page.click('main button[type="submit"]');
    await page.waitForURL(url => url.pathname === '/');
    createdAdminTaskCode = await page.locator('tr[data-task-code]').first().getAttribute('data-task-code');
    await page.locator(`tr[data-task-code="${createdAdminTaskCode}"] a:has-text("View")`).click();
    await page.waitForURL(url => url.pathname.includes(`/Tasks/Details/${createdAdminTaskCode}`));
    await page.selectOption('#quick-reassign', adminId);
    await page.click('button:has-text("Update Assignee")');
    await page.waitForSelector('[role="status"]');
    const dbReassigned = sqlScalar(`SELECT AssignedToUserId FROM Tasks WHERE Code='${createdAdminTaskCode}'`);
    // Clean up admin task via Details Delete button
    await page.click(`button[data-delete-id="${createdAdminTaskCode}"]`);
    await page.waitForSelector('#delete-dialog[open]');
    await page.click('#confirm-delete-btn');
    await page.waitForURL(url => url.pathname === '/');
    record('12. Admin Create + Quick Reassign + Delete & DB check', dbReassigned === adminId, `code=${createdAdminTaskCode}`);
    createdAdminTaskCode = null;

    // 13. Admin User Management: Search, Promote, Demote, Deactivate, Reactivate, Last-Active-Admin Safeguard
    await page.click('aside a:has-text("User Management")');
    await page.waitForURL(url => url.pathname === '/Admin/Users');
    const e2eUserId = sqlScalar(`SELECT Id FROM AspNetUsers WHERE Email='${TEST_EMAIL}'`);

    // Promote E2E user to Admin
    await page.selectOption(`#d-role-${e2eUserId}`, 'Admin');
    await page.waitForSelector('[role="status"]');
    const roleAdmin = sqlScalar(`SELECT r.Name FROM AspNetUserRoles ur JOIN AspNetRoles r ON ur.RoleId=r.Id WHERE ur.UserId='${e2eUserId}'`);

    // Demote back to User
    await page.selectOption(`#d-role-${e2eUserId}`, 'User');
    await page.waitForSelector('[role="status"]');
    const roleUser = sqlScalar(`SELECT r.Name FROM AspNetUserRoles ur JOIN AspNetRoles r ON ur.RoleId=r.Id WHERE ur.UserId='${e2eUserId}'`);

    // Deactivate & Reactivate E2E user
    await page.locator(`tr:has-text("${TEST_EMAIL}") button:has-text("Deactivate")`).click();
    await page.waitForSelector('[role="status"]');
    const deactivated = sqlScalar(`SELECT IsActive FROM AspNetUsers WHERE Id='${e2eUserId}'`);
    await page.locator(`tr:has-text("${TEST_EMAIL}") button:has-text("Reactivate")`).click();
    await page.waitForSelector('[role="status"]');
    const reactivated = sqlScalar(`SELECT IsActive FROM AspNetUsers WHERE Id='${e2eUserId}'`);

    // Last-Active-Admin Safeguard on admin@taskflow.io
    await page.locator(`tr:has-text("admin@taskflow.io") button:has-text("Protected (Last Admin)")`).click();
    await page.waitForSelector('[role="alert"]');
    const safeguardText = await page.textContent('[role="alert"]');
    record('13. Admin User Management (Role, Status & Last-Admin Safeguard)',
        roleAdmin === 'Admin' && roleUser === 'User' && deactivated === '0' && reactivated === '1' && safeguardText.includes('last active Admin'),
        `roles=${roleAdmin}->${roleUser}, active=${deactivated}->${reactivated}`);

    // 14. Mobile Drawer (375x812) + Zero Page/CSP Errors
    await page.setViewportSize({ width: 375, height: 812 });
    await page.goto(BASE_URL + '/');
    await page.click('#open-drawer-btn');
    const drawerOpen = await page.locator('#app-sidebar.is-open').count();
    await page.keyboard.press('Escape');
    const drawerClosed = await page.locator('#app-sidebar.is-open').count();
    record('14. Mobile Drawer (375px) & Zero Console/CSP Errors',
        drawerOpen === 1 && drawerClosed === 0 && pageErrors.length === 0 && cspErrors.length === 0,
        `pageErrors=${pageErrors.length}, cspErrors=${cspErrors.length}`);

    console.log(`\nE2E_SUMMARY: ${results.filter(r => r.passed).length}/${results.length} PASSED`);
} finally {
    await browser.close();
    // Cleanup temporary E2E user and any leftover tasks
    try {
        if (createdUserTaskCode) sqlScalar(`DELETE FROM Tasks WHERE Code='${createdUserTaskCode}'`);
        if (createdAdminTaskCode) sqlScalar(`DELETE FROM Tasks WHERE Code='${createdAdminTaskCode}'`);
        sqlScalar(`DELETE FROM Tasks WHERE CreatedByUserId IN (SELECT Id FROM AspNetUsers WHERE Email='${TEST_EMAIL}') OR AssignedToUserId IN (SELECT Id FROM AspNetUsers WHERE Email='${TEST_EMAIL}')`);
        sqlScalar(`DELETE FROM AspNetUsers WHERE Email='${TEST_EMAIL}'`);
        console.log('CLEANUP: Removed temporary E2E test user and tasks.');
    } catch (e) {
        console.error('CLEANUP_ERROR:', e.message);
    }
}
