import { execSync } from 'child_process';
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';

// Targeted B2 Concurrency-Conflict + Typed SQL UNIQUEIDENTIFIER Verification against live HTTPS server
// Repo-relative paths — 100% reproducible from any fresh clone
const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.resolve(__dirname, '..', '..');
process.env.NODE_TLS_REJECT_UNAUTHORIZED = '0';

// TEST-ONLY SYNTHETIC LOCAL CREDENTIALS — NEVER USE IN PRODUCTION (override via env vars)
const BASE_URL = process.env.TASKFLOW_BASE_URL || 'https://localhost:7290';
const SQL_SERVER = process.env.TASKFLOW_SQL_SERVER || '(localdb)\\mssqllocaldb';
const DB_NAME = process.env.TASKFLOW_DB_NAME || 'TaskManagementSystemDb';
const TEST_ADMIN_EMAIL = process.env.TASKFLOW_TEST_ADMIN_EMAIL || 'admin@taskflow.io';
const TEST_ADMIN_PASS = process.env.TASKFLOW_TEST_ADMIN_PASSWORD || 'AdminPass123!';
const OUT_FILE = path.join(REPO_ROOT, 'benchmarks', 'results', 'phase7-b2-sql-verify.txt');

function sqlScalar(query) {
    const out = execSync(
        `sqlcmd -I -l 30 -S "${SQL_SERVER}" -d "${DB_NAME}" -h -1 -W -Q "SET NOCOUNT ON; ${query.replace(/"/g, '\\"')}"`,
        { encoding: 'utf8' }
    );
    return out.split(/\r?\n/).map(l => l.trim()).filter(Boolean)[0] ?? '';
}

function pct(sorted, p) {
    const idx = Math.max(0, Math.min(sorted.length - 1, Math.ceil(p * sorted.length) - 1));
    return sorted[idx];
}

const lines = [];
const log = m => { console.log(m); lines.push(m); };

// 1. Login as Admin
const getLogin = await fetch(`${BASE_URL}/Account/Login`, { redirect: 'manual' });
const loginHtml = await getLogin.text();
const loginTok = loginHtml.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
const antiCookie = getLogin.headers.getSetCookie().map(c => c.split(';')[0]).join('; ');
const postLogin = await fetch(`${BASE_URL}/Account/Login`, {
    method: 'POST',
    redirect: 'manual',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'Cookie': antiCookie },
    body: new URLSearchParams({ __RequestVerificationToken: loginTok, Email: TEST_ADMIN_EMAIL, Password: TEST_ADMIN_PASS })
});
if (postLogin.status !== 302) throw new Error(`Admin login failed: ${postLogin.status}`);
const authCookie = [...getLogin.headers.getSetCookie(), ...postLogin.headers.getSetCookie()].map(c => c.split(';')[0]).join('; ');

// 2. Create a dedicated temporary task so no existing dev data is altered
const getCreate = await fetch(`${BASE_URL}/Tasks/Create`, { headers: { Cookie: authCookie } });
const createHtml = await getCreate.text();
const createTok = createHtml.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
const postCreate = await fetch(`${BASE_URL}/Tasks/Create`, {
    method: 'POST',
    redirect: 'manual',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'Cookie': authCookie },
    body: new URLSearchParams({ __RequestVerificationToken: createTok, Title: 'B2 Typed GUID Conflict Target', Priority: 'High', Status: 'To Do' })
});
if (postCreate.status !== 302) throw new Error(`Task create failed: ${postCreate.status}`);

const targetCode = sqlScalar(`SELECT TOP 1 Code FROM [dbo].[Tasks] WHERE Title = 'B2 Typed GUID Conflict Target' ORDER BY Id DESC`);
let cleaned = false;

try {
    // Capture BEFORE state directly from SQL Server + HTML hidden input
    const beforeSql = sqlScalar(`SELECT CONCAT(Status, '|', CONVERT(NVARCHAR(36), ConcurrencyStamp), '|', CONVERT(NVARCHAR(33), UpdatedAtUtc, 126)) FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);
    const [beforeStatus, beforeStampSql, beforeUpdated] = beforeSql.split('|');

    const detResp = await fetch(`${BASE_URL}/Tasks/Details/${targetCode}`, { headers: { Cookie: authCookie } });
    const detHtml = await detResp.text();
    const csrfToken = detHtml.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const htmlStamp = detHtml.match(/name="concurrencyStamp"[^>]*value="([^"]+)"/)[1];

    // Verify typed UNIQUEIDENTIFIER equality between HTML form stamp and SQL Server before test
    const preMatch = sqlScalar(`SELECT CASE WHEN ConcurrencyStamp = CAST('${htmlStamp}' AS UNIQUEIDENTIFIER) THEN 1 ELSE 0 END FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);
    log(`B2_BEFORE_SQL | Code=${targetCode} | Status=${beforeStatus} | SqlStamp=${beforeStampSql} | HtmlStamp=${htmlStamp} | TypedGuidMatchesPreTest=${preMatch === '1'} | UpdatedAtUtc=${beforeUpdated}`);

    // 3. Fire 200 concurrent stale-stamp POST /Tasks/UpdateStatus requests (10 VU) attempting to change Status To Do (0) -> Done (2)
    const staleStamp = '11111111-1111-1111-1111-111111111111';
    const lats = [];
    const statusCounts = {};
    let succeeded = 0, conflicts = 0, errors = 0, issued = 0;
    const tStart = performance.now();

    await Promise.all(Array.from({ length: 10 }, async () => {
        while (true) {
            if (++issued > 200) break;
            const t0 = performance.now();
            const r = await fetch(`${BASE_URL}/Tasks/UpdateStatus/${targetCode}`, {
                method: 'POST',
                redirect: 'manual',
                headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'Cookie': authCookie },
                body: new URLSearchParams({ __RequestVerificationToken: csrfToken, status: 'Done', concurrencyStamp: staleStamp })
            });
            await r.text();
            const ms = performance.now() - t0;
            const k = `HTTP_${r.status}`;
            statusCounts[k] = (statusCounts[k] || 0) + 1;
            const loc = r.headers.get('location') || '';
            if (r.status === 302 && loc.includes('conflict=true')) { conflicts++; lats.push(ms); }
            else if (r.status === 302 && loc.includes('updated=status')) { succeeded++; lats.push(ms); }
            else { errors++; }
        }
    }));

    const elapsedSec = (performance.now() - tStart) / 1000;
    lats.sort((a, b) => a - b);

    // 4. Verify AFTER state directly in SQL Server using typed UNIQUEIDENTIFIER equality!
    const afterSql = sqlScalar(`SELECT CONCAT(Status, '|', CONVERT(NVARCHAR(36), ConcurrencyStamp), '|', CONVERT(NVARCHAR(33), UpdatedAtUtc, 126)) FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);
    const [afterStatus, afterStampSql, afterUpdated] = afterSql.split('|');

    const sqlTypedCheck = sqlScalar(`SELECT CASE WHEN ConcurrencyStamp = CAST('${htmlStamp}' AS UNIQUEIDENTIFIER) AND Status = ${beforeStatus} AND UpdatedAtUtc = CAST('${beforeUpdated}' AS DATETIME2) THEN 1 ELSE 0 END FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);

    log(`B2_RUN_RESULT | VU=10 | Reqs=200 | Succeeded=${succeeded} | Conflicts=${conflicts} | Errors=${errors} | Status=[${Object.entries(statusCounts).map(([k, v]) => `${k}=${v}`).join(', ')}] | Rps=${(conflicts / elapsedSec).toFixed(2)} | P50=${pct(lats, 0.50).toFixed(2)}ms | P95=${pct(lats, 0.95).toFixed(2)}ms | P99=${pct(lats, 0.99).toFixed(2)}ms | Max=${lats[lats.length - 1].toFixed(2)}ms`);
    log(`B2_AFTER_SQL  | Code=${targetCode} | Status=${afterStatus} | SqlStamp=${afterStampSql} | UpdatedAtUtc=${afterUpdated}`);
    log(`B2_SQL_TYPED_EQUALITY_VERIFIED | TypedGuidEqual=${sqlTypedCheck === '1'} | StatusUnchanged=${afterStatus === beforeStatus} | UpdatedAtUnchanged=${afterUpdated === beforeUpdated}`);

    if (sqlTypedCheck !== '1' || conflicts !== 200 || succeeded !== 0 || errors !== 0) {
        throw new Error('B2 typed SQL verification failed!');
    }
} finally {
    sqlScalar(`DELETE FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);
    cleaned = true;
    log(`CLEANUP | Deleted temporary target task ${targetCode} (cleaned=${cleaned})`);
    fs.writeFileSync(OUT_FILE, lines.join('\n'), 'utf8');
}
