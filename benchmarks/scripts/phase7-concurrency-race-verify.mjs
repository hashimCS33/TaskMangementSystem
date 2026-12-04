import { execSync } from 'child_process';
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';

// Real 2-Way Same-Initially-Valid-Stamp Concurrency Race + Direct SQL Server Verification
// Repo-relative paths — 100% reproducible from any fresh clone (zero machine-specific paths)
const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.resolve(__dirname, '..', '..');
process.env.NODE_TLS_REJECT_UNAUTHORIZED = '0';

// TEST-ONLY SYNTHETIC LOCAL CREDENTIALS — NEVER USE IN PRODUCTION (override via env vars)
const BASE_URL = process.env.TASKFLOW_BASE_URL || 'https://localhost:7290';
const SQL_SERVER = process.env.TASKFLOW_SQL_SERVER || '(localdb)\\mssqllocaldb';
const DB_NAME = process.env.TASKFLOW_DB_NAME || 'TaskManagementSystemDb';
const TEST_ADMIN_EMAIL = process.env.TASKFLOW_TEST_ADMIN_EMAIL || 'admin@taskflow.io';
const TEST_ADMIN_PASS = process.env.TASKFLOW_TEST_ADMIN_PASSWORD || 'AdminPass123!';
const OUT_FILE = path.join(REPO_ROOT, 'benchmarks', 'results', 'phase7-concurrency-race-verify.txt');

function sqlScalar(query) {
    const out = execSync(
        `sqlcmd -I -l 30 -S "${SQL_SERVER}" -d "${DB_NAME}" -h -1 -W -Q "SET NOCOUNT ON; ${query.replace(/"/g, '\\"')}"`,
        { encoding: 'utf8' }
    );
    return out.split(/\r?\n/).map(l => l.trim()).filter(Boolean)[0] ?? '';
}

async function loginSession() {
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
    if (postLogin.status !== 302) throw new Error(`Admin login failed: HTTP ${postLogin.status}`);
    return [...getLogin.headers.getSetCookie(), ...postLogin.headers.getSetCookie()].map(c => c.split(';')[0]).join('; ');
}

const lines = [];
const log = m => { console.log(m); lines.push(m); };

// Two independent authenticated sessions
const cookieA = await loginSession();
const cookieB = await loginSession();

// Create a temporary task (Status = To Do / 0)
const getCreate = await fetch(`${BASE_URL}/Tasks/Create`, { headers: { Cookie: cookieA } });
const createHtml = await getCreate.text();
const createTok = createHtml.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
const postCreate = await fetch(`${BASE_URL}/Tasks/Create`, {
    method: 'POST',
    redirect: 'manual',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'Cookie': cookieA },
    body: new URLSearchParams({ __RequestVerificationToken: createTok, Title: 'Same-Stamp 2-Way Race Target', Priority: 'High', Status: 'To Do' })
});
if (postCreate.status !== 302) throw new Error(`Task create failed: HTTP ${postCreate.status}`);

const targetCode = sqlScalar(`SELECT TOP 1 Code FROM [dbo].[Tasks] WHERE Title = 'Same-Stamp 2-Way Race Target' ORDER BY Id DESC`);

try {
    // Capture BEFORE SQL state + both sessions fetch the EXACT SAME initially valid ConcurrencyStamp
    const beforeSql = sqlScalar(`SELECT CONCAT(Status, '|', CONVERT(NVARCHAR(36), ConcurrencyStamp), '|', CONVERT(NVARCHAR(33), UpdatedAtUtc, 126)) FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);
    const [beforeStatus, beforeStampSql, beforeUpdated] = beforeSql.split('|');

    const detA = await (await fetch(`${BASE_URL}/Tasks/Details/${targetCode}`, { headers: { Cookie: cookieA } })).text();
    const detB = await (await fetch(`${BASE_URL}/Tasks/Details/${targetCode}`, { headers: { Cookie: cookieB } })).text();
    const csrfA = detA.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const csrfB = detB.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const stampA = detA.match(/name="concurrencyStamp"[^>]*value="([^"]+)"/)[1];
    const stampB = detB.match(/name="concurrencyStamp"[^>]*value="([^"]+)"/)[1];

    const preMatch = sqlScalar(`SELECT CASE WHEN ConcurrencyStamp = CAST('${stampA}' AS UNIQUEIDENTIFIER) AND ConcurrencyStamp = CAST('${stampB}' AS UNIQUEIDENTIFIER) THEN 1 ELSE 0 END FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);
    log(`RACE_BEFORE_SQL | Code=${targetCode} | Status=${beforeStatus} | SqlStamp=${beforeStampSql} | SessionAStamp=${stampA} | SessionBStamp=${stampB} | BothMatchSqlTypedGuid=${preMatch === '1'} | UpdatedAtUtc=${beforeUpdated}`);

    // Fire 2 simultaneous POST /Tasks/UpdateStatus requests with the SAME initially valid stamp
    // Req A -> In Progress (Status=1), Req B -> Done (Status=2)
    const [respA, respB] = await Promise.all([
        fetch(`${BASE_URL}/Tasks/UpdateStatus/${targetCode}`, {
            method: 'POST',
            redirect: 'manual',
            headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'Cookie': cookieA },
            body: new URLSearchParams({ __RequestVerificationToken: csrfA, status: 'In Progress', concurrencyStamp: stampA })
        }),
        fetch(`${BASE_URL}/Tasks/UpdateStatus/${targetCode}`, {
            method: 'POST',
            redirect: 'manual',
            headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'Cookie': cookieB },
            body: new URLSearchParams({ __RequestVerificationToken: csrfB, status: 'Done', concurrencyStamp: stampB })
        })
    ]);

    const locA = respA.headers.get('location') || '';
    const locB = respB.headers.get('location') || '';
    const aWon = respA.status === 302 && locA.includes('updated=status');
    const bWon = respB.status === 302 && locB.includes('updated=status');
    const aConflict = respA.status === 302 && locA.includes('conflict=true');
    const bConflict = respB.status === 302 && locB.includes('conflict=true');
    const succeeded = (aWon ? 1 : 0) + (bWon ? 1 : 0);
    const conflicts = (aConflict ? 1 : 0) + (bConflict ? 1 : 0);
    const errors = 2 - succeeded - conflicts;
    const expectedWinnerStatus = aWon ? '1' : '2';

    log(`RACE_RESULT | ReqA=[HTTP_${respA.status} ${locA}] | ReqB=[HTTP_${respB.status} ${locB}] | Succeeded=${succeeded} | Conflicts=${conflicts} | Errors=${errors}`);

    // Direct SQL Server verification using typed UNIQUEIDENTIFIER inequality + winner Status check
    const afterSql = sqlScalar(`SELECT CONCAT(Status, '|', CONVERT(NVARCHAR(36), ConcurrencyStamp), '|', CONVERT(NVARCHAR(33), UpdatedAtUtc, 126)) FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);
    const [afterStatus, afterStampSql, afterUpdated] = afterSql.split('|');

    const sqlVerified = sqlScalar(`SELECT CASE WHEN ConcurrencyStamp <> CAST('${stampA}' AS UNIQUEIDENTIFIER) AND Status = ${expectedWinnerStatus} AND UpdatedAtUtc >= CAST('${beforeUpdated}' AS DATETIME2) THEN 1 ELSE 0 END FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);
    log(`RACE_AFTER_SQL  | Code=${targetCode} | Status=${afterStatus} (expected=${expectedWinnerStatus}) | SqlStamp=${afterStampSql} | UpdatedAtUtc=${afterUpdated}`);
    log(`RACE_SQL_VERIFIED | ExactlyOneWriteAndOneConflict=${succeeded === 1 && conflicts === 1 && errors === 0} | SqlTypedStampRegeneratedAndWinnerMatched=${sqlVerified === '1'}`);

    if (succeeded !== 1 || conflicts !== 1 || errors !== 0 || sqlVerified !== '1') {
        throw new Error('2-way same-stamp concurrency race verification failed!');
    }
} finally {
    sqlScalar(`DELETE FROM [dbo].[Tasks] WHERE Code = '${targetCode}'`);
    log(`CLEANUP | Deleted temporary race target task ${targetCode}`);
    fs.writeFileSync(OUT_FILE, lines.join('\n'), 'utf8');
}
