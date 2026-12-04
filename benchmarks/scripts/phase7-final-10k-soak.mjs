import { spawn, execSync } from 'child_process';
import fs from 'fs';
import os from 'os';
import path from 'path';
import { fileURLToPath } from 'url';

// Repo-relative paths — 100% reproducible from any fresh clone (zero machine-specific paths)
const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.resolve(__dirname, '..', '..');
const SQL_SERVER = process.env.TASKFLOW_SQL_SERVER || '(localdb)\\mssqllocaldb';
const DB_NAME = 'TaskManagementSystemFinal10k';
const CONN_STR = `Server=${SQL_SERVER};Database=${DB_NAME};Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True`;
const WEB_DIR = path.join(REPO_ROOT, 'src', 'TaskManagementSystem.Web');
const WEB_EXE = path.join(WEB_DIR, 'bin', 'Debug', 'net10.0', process.platform === 'win32' ? 'TaskManagementSystem.Web.exe' : 'TaskManagementSystem.Web');
const INFRA_PROJ = path.join(REPO_ROOT, 'src', 'TaskManagementSystem.Infrastructure');
const SEED_SQL_FILE = path.join(os.tmpdir(), `taskflow-seed-10k-${Date.now()}.sql`);
const RESULT_FILE = path.join(REPO_ROOT, 'benchmarks', 'results', 'final-10k-soak-results.txt');
const BASE_URL = process.env.TASKFLOW_SOAK_URL || 'http://127.0.0.1:5414';
const SOAK_SECONDS = Number(process.env.TASKFLOW_SOAK_SECONDS || 900); // Full 15 minutes
const SOAK_VUS = Number(process.env.TASKFLOW_SOAK_VUS || 12);

// TEST-ONLY SYNTHETIC ISOLATED BENCHMARK CREDENTIALS — NEVER USE IN PRODUCTION
const BENCH_ADMIN_EMAIL = 'finaladmin@taskflow.io';
const BENCH_ADMIN_PASS = 'FinalAdmin123!';

function sqlFile(db, sqlText) {
    fs.writeFileSync(SEED_SQL_FILE, sqlText, 'utf8');
    return execSync(`sqlcmd -I -l 30 -S "${SQL_SERVER}" -d "${db}" -h -1 -W -i "${SEED_SQL_FILE}"`, { encoding: 'utf8' });
}

function sqlScalar(db, query) {
    const out = execSync(`sqlcmd -I -l 30 -S "${SQL_SERVER}" -d "${db}" -h -1 -W -Q "SET NOCOUNT ON; ${query.replace(/"/g, '\\"')}"`, { encoding: 'utf8' });
    return out.split(/\r?\n/).map(l => l.trim()).filter(Boolean)[0] ?? '';
}

function getProcStats(pid) {
    try {
        const out = execSync(`powershell -NoProfile -Command "$p = Get-Process -Id ${pid}; Write-Output ('{0}|{1}|{2}|{3}' -f [Math]::Round($p.WorkingSet64/1MB,2), [Math]::Round($p.PrivateMemorySize64/1MB,2), [Math]::Round($p.CPU,3), $p.Threads.Count)"`, { encoding: 'utf8' }).trim();
        const [ws, pm, cpu, threads] = out.split('|').map(Number);
        return { ws, pm, cpu, threads };
    } catch {
        return { ws: 0, pm: 0, cpu: 0, threads: 0 };
    }
}

function pct(sorted, p) {
    if (!sorted.length) return 0;
    const idx = Math.max(0, Math.min(sorted.length - 1, Math.ceil(p * sorted.length) - 1));
    return sorted[idx];
}

function formatStatusMap(map) {
    return Object.entries(map).sort((a, b) => a[0].localeCompare(b[0])).map(([k, v]) => `${k}=${v}`).join(', ');
}

const logLines = [];
function log(msg) {
    console.log(msg);
    logLines.push(msg);
}

// 1. Create clean isolated DB + apply all 4 EF Core migrations
sqlScalar('master', `IF DB_ID('${DB_NAME}') IS NOT NULL BEGIN ALTER DATABASE [${DB_NAME}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [${DB_NAME}]; END`);
const env = {
    ...process.env,
    ASPNETCORE_ENVIRONMENT: 'Development',
    ASPNETCORE_URLS: BASE_URL,
    ConnectionStrings__DefaultConnection: CONN_STR,
    SeedAdmin__FullName: 'Final QA Admin',
    SeedAdmin__Email: 'finaladmin@taskflow.io',
    SeedAdmin__Password: 'FinalAdmin123!',
    RateLimiting__AuthPermitLimit: '1000'
};
execSync(`dotnet ef database update --project "${INFRA_PROJ}" --startup-project "${WEB_DIR}" --no-build`, { env, stdio: 'pipe' });

const server = spawn(WEB_EXE, [], { cwd: WEB_DIR, env, stdio: ['ignore', 'ignore', 'ignore'] });
const targetPid = server.pid;

try {
    // Wait for server ready
    let ready = false;
    for (let i = 0; i < 40; i++) {
        await new Promise(r => setTimeout(r, 250));
        try {
            const r = await fetch(`${BASE_URL}/Account/Login`);
            if (r.status === 200) { ready = true; break; }
        } catch {}
    }
    if (!ready) throw new Error('Isolated server failed to start');

    // 2. Seed 10,000 tasks via -i SQL file (immune to cmd.exe newline truncation!)
    const adminId = sqlScalar(DB_NAME, `SELECT TOP 1 Id FROM AspNetUsers WHERE Email = 'finaladmin@taskflow.io'`);
    if (!adminId) throw new Error('Seeded Admin user not found!');

    sqlFile(DB_NAME, `
SET NOCOUNT ON;
;WITH N AS (
    SELECT TOP (10000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects a CROSS JOIN sys.all_objects b
)
INSERT INTO [dbo].[Tasks] ([Code],[Title],[Description],[Category],[Priority],[Status],[Deadline],[CreatedByUserId],[AssignedToUserId],[CreatedAtUtc],[UpdatedAtUtc],[ConcurrencyStamp])
SELECT
    CONCAT('TSK-', 100 + n),
    CONCAT('Scalability Task #', n, ' - Operational Work Item'),
    CONCAT('Benchmark description for 10k dataset item ', n),
    'Scale10k',
    n % 4,
    n % 3,
    DATEADD(DAY, (n % 30) - 10, CAST('2026-12-04' AS DATE)),
    '${adminId}',
    '${adminId}',
    DATEADD(SECOND, -n, SYSUTCDATETIME()),
    SYSUTCDATETIME(),
    NEWID()
FROM N;
ALTER SEQUENCE [dbo].[TaskCodeSeq] RESTART WITH 10101;
UPDATE STATISTICS [dbo].[Tasks] WITH FULLSCAN;
`);

    // 3. PRE-TEST VERIFICATION (DB + HTTP) — fail fast if any record or route is invalid
    const seededCount = sqlScalar(DB_NAME, `SELECT COUNT(*) FROM [dbo].[Tasks]`);
    const tsk101Exists = sqlScalar(DB_NAME, `SELECT COUNT(*) FROM [dbo].[Tasks] WHERE Code = 'TSK-101'`);
    if (seededCount !== '10000' || tsk101Exists !== '1') {
        throw new Error(`PRE-TEST DB VERIFICATION FAILED: count=${seededCount}, TSK-101=${tsk101Exists}`);
    }

    const getLogin = await fetch(`${BASE_URL}/Account/Login`, { redirect: 'manual' });
    const loginHtml = await getLogin.text();
    const loginTok = loginHtml.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const antiCookie = getLogin.headers.getSetCookie().map(c => c.split(';')[0]).join('; ');
    const postLogin = await fetch(`${BASE_URL}/Account/Login`, {
        method: 'POST',
        redirect: 'manual',
        headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'Cookie': antiCookie },
        body: new URLSearchParams({ __RequestVerificationToken: loginTok, Email: 'finaladmin@taskflow.io', Password: 'FinalAdmin123!' })
    });
    if (postLogin.status !== 302) throw new Error(`Login failed: HTTP ${postLogin.status}`);
    const authCookie = [...getLogin.headers.getSetCookie(), ...postLogin.headers.getSetCookie()]
        .map(c => c.split(';')[0]).join('; ');

    // Preflight all 4 routes
    for (const check of [
        { url: '/', expect: '10000' },
        { url: '/?status=In%20Progress&priority=High', expect: 'TSK-' },
        { url: '/Tasks/Details/TSK-101', expect: 'TSK-101' },
        { url: '/Admin/Users', expect: 'finaladmin@taskflow.io' }
    ]) {
        const r = await fetch(`${BASE_URL}${check.url}`, { headers: { Cookie: authCookie }, redirect: 'manual' });
        const b = await r.text();
        if (r.status !== 200 || !b.includes(check.expect)) {
            throw new Error(`PREFLIGHT FAILED for ${check.url}: HTTP ${r.status}`);
        }
    }
    log(`PREFLIGHT_VERIFIED | DB_Tasks=${seededCount} | TSK-101=${tsk101Exists} | All 4 routes returned HTTP 200 with expected content | PID=${targetPid}`);

    // Helper for fixed-count scenarios
    async function runFixedGet(name, url, vu, total, expectedSub) {
        const lats = [];
        const statusCounts = {};
        let ok = 0, err = 0, issued = 0;
        const tStart = performance.now();
        await Promise.all(Array.from({ length: vu }, async () => {
            while (true) {
                const n = ++issued;
                if (n > total) break;
                const t0 = performance.now();
                try {
                    const r = await fetch(`${BASE_URL}${url}`, { headers: { Cookie: authCookie }, redirect: 'manual' });
                    const body = await r.text();
                    const ms = performance.now() - t0;
                    const key = `HTTP_${r.status}`;
                    statusCounts[key] = (statusCounts[key] || 0) + 1;
                    if (r.status === 200 && body.includes(expectedSub)) {
                        ok++; lats.push(ms);
                    } else { err++; }
                } catch {
                    statusCounts['NET_ERR'] = (statusCounts['NET_ERR'] || 0) + 1;
                    err++;
                }
            }
        }));
        const elapsedSec = (performance.now() - tStart) / 1000;
        lats.sort((a, b) => a - b);
        log(`${name} | VU=${vu} | Ok=${ok}/${total} | Err=${err} | Status=[${formatStatusMap(statusCounts)}] | Rps=${(ok / elapsedSec).toFixed(2)} | P50=${pct(lats, 0.50).toFixed(2)}ms | P95=${pct(lats, 0.95).toFixed(2)}ms | P99=${pct(lats, 0.99).toFixed(2)}ms | Max=${(lats[lats.length - 1] || 0).toFixed(2)}ms`);
    }

    // === SUITE A: 10,000-TASK SCALABILITY (NFR-SCAL-01) ===
    log('\n=== SUITE A: 10,000-TASK SCALABILITY (NFR-SCAL-01, 25 VU, 250 REQS EACH) ===');
    await runFixedGet('10k_Dashboard_Admin', '/', 25, 250, '10000');
    await runFixedGet('10k_Filtered_Status_Priority', '/?status=In%20Progress&priority=High', 25, 250, 'TSK-');
    await runFixedGet('10k_FreeText_Search', '/?search=Scalability%20Task%20%23999', 25, 250, 'TSK-');
    await runFixedGet('10k_Details_TSK101', '/Tasks/Details/TSK-101', 25, 250, 'TSK-101');
    await runFixedGet('10k_Admin_Users', '/Admin/Users', 25, 250, 'finaladmin@taskflow.io');

    // === SUITE B: UpdateStatus SPLIT BENCHMARKS (SUCCESSFUL WRITES vs. CONCURRENCY CONFLICTS) ===
    log('\n=== SUITE B: POST /Tasks/UpdateStatus SPLIT BENCHMARKS (10 VU, 200 REQS EACH) ===');
    const detPage = await fetch(`${BASE_URL}/Tasks/Details/TSK-101`, { headers: { Cookie: authCookie } });
    const detHtml = await detPage.text();
    const csrfToken = detHtml.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const validStamp101 = detHtml.match(/name="concurrencyStamp"[^>]*value="([^"]+)"/)[1];

    // Fetch 200 distinct tasks + their real ConcurrencyStamps for B1 (Successful Writes)
    const rowsRaw = sqlFile(DB_NAME, `SET NOCOUNT ON; SELECT TOP (200) CONCAT(Code, '|', CONVERT(NVARCHAR(36), ConcurrencyStamp)) FROM [dbo].[Tasks] WHERE Code LIKE 'TSK-2%' OR Code LIKE 'TSK-3%' ORDER BY Id;`);
    const writeTargets = rowsRaw.split(/\r?\n/).map(l => l.trim()).filter(l => l.includes('|')).map(l => {
        const [code, stamp] = l.split('|');
        return { code, stamp };
    });
    if (writeTargets.length < 200) throw new Error(`Expected 200 write targets, got ${writeTargets.length}`);

    // B1: 200 Concurrent SUCCESSFUL Writes (distinct tasks, valid stamps)
    {
        const lats = [];
        const statusCounts = {};
        let succeeded = 0, conflicts = 0, errors = 0, cursor = 0;
        const tStart = performance.now();
        await Promise.all(Array.from({ length: 10 }, async () => {
            while (true) {
                const idx = cursor++;
                if (idx >= writeTargets.length) break;
                const target = writeTargets[idx];
                const t0 = performance.now();
                try {
                    const r = await fetch(`${BASE_URL}/Tasks/UpdateStatus/${target.code}`, {
                        method: 'POST',
                        redirect: 'manual',
                        headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'Cookie': authCookie },
                        body: new URLSearchParams({ __RequestVerificationToken: csrfToken, status: 'Done', concurrencyStamp: target.stamp })
                    });
                    await r.text();
                    const ms = performance.now() - t0;
                    const key = `HTTP_${r.status}`;
                    statusCounts[key] = (statusCounts[key] || 0) + 1;
                    const loc = r.headers.get('location') || '';
                    if (r.status === 302 && loc.includes('updated=status')) { succeeded++; lats.push(ms); }
                    else if (r.status === 302 && loc.includes('conflict=true')) { conflicts++; lats.push(ms); }
                    else { errors++; }
                } catch {
                    statusCounts['NET_ERR'] = (statusCounts['NET_ERR'] || 0) + 1;
                    errors++;
                }
            }
        }));
        const elapsedSec = (performance.now() - tStart) / 1000;
        lats.sort((a, b) => a - b);
        const verifiedDone = sqlScalar(DB_NAME, `SELECT COUNT(*) FROM [dbo].[Tasks] WHERE Code IN (${writeTargets.map(t => `'${t.code}'`).join(',')}) AND Status = 2`);
        log(`B1_UpdateStatus_SuccessfulWrites | VU=10 | Reqs=200 | Succeeded=${succeeded} | Conflicts=${conflicts} | Errors=${errors} | DB_Verified_Done=${verifiedDone}/200 | Status=[${formatStatusMap(statusCounts)}] | Rps=${(succeeded / elapsedSec).toFixed(2)} | P50=${pct(lats, 0.50).toFixed(2)}ms | P95=${pct(lats, 0.95).toFixed(2)}ms | P99=${pct(lats, 0.99).toFixed(2)}ms | Max=${(lats[lats.length - 1] || 0).toFixed(2)}ms`);
    }

    // B2: 200 Concurrent CONCURRENCY CONFLICTS (same task TSK-101 with stale stamp)
    {
        const staleStamp = '11111111-1111-1111-1111-111111111111';
        const lats = [];
        const statusCounts = {};
        let succeeded = 0, conflicts = 0, errors = 0, issued = 0;
        const tStart = performance.now();
        await Promise.all(Array.from({ length: 10 }, async () => {
            while (true) {
                const n = ++issued;
                if (n > 200) break;
                const t0 = performance.now();
                try {
                    const r = await fetch(`${BASE_URL}/Tasks/UpdateStatus/TSK-101`, {
                        method: 'POST',
                        redirect: 'manual',
                        headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'Cookie': authCookie },
                        body: new URLSearchParams({ __RequestVerificationToken: csrfToken, status: 'Done', concurrencyStamp: staleStamp })
                    });
                    await r.text();
                    const ms = performance.now() - t0;
                    const key = `HTTP_${r.status}`;
                    statusCounts[key] = (statusCounts[key] || 0) + 1;
                    const loc = r.headers.get('location') || '';
                    if (r.status === 302 && loc.includes('conflict=true')) { conflicts++; lats.push(ms); }
                    else if (r.status === 302 && loc.includes('updated=status')) { succeeded++; lats.push(ms); }
                    else { errors++; }
                } catch {
                    statusCounts['NET_ERR'] = (statusCounts['NET_ERR'] || 0) + 1;
                    errors++;
                }
            }
        }));
        const elapsedSec = (performance.now() - tStart) / 1000;
        lats.sort((a, b) => a - b);
        const sqlGuidMatch = sqlScalar(DB_NAME, `SELECT CASE WHEN ConcurrencyStamp = CAST('${validStamp101}' AS UNIQUEIDENTIFIER) AND Status = 1 THEN 1 ELSE 0 END FROM [dbo].[Tasks] WHERE Code='TSK-101'`);
        const stampAndStatusUnchanged = sqlGuidMatch === '1';
        log(`B2_UpdateStatus_ConcurrencyConflicts | VU=10 | Reqs=200 | Succeeded=${succeeded} | Conflicts=${conflicts} | Errors=${errors} | SqlTypedGuidAndStatusUnchanged=${stampAndStatusUnchanged} | Status=[${formatStatusMap(statusCounts)}] | Rps=${(conflicts / elapsedSec).toFixed(2)} | P50=${pct(lats, 0.50).toFixed(2)}ms | P95=${pct(lats, 0.95).toFixed(2)}ms | P99=${pct(lats, 0.99).toFixed(2)}ms | Max=${(lats[lats.length - 1] || 0).toFixed(2)}ms`);
    }

    // === SUITE C: FULL 15-MINUTE (900s) SUSTAINED LOAD TEST ON POPULATED 10,000-TASK DB ===
    log(`\n=== SUITE C: SUSTAINED 15-MINUTE (900s) LOAD TEST (10,000 TASKS, ${SOAK_VUS} VUs, VALID ROUTES) ===`);
    const soakUrls = ['/', '/?status=In%20Progress&priority=High', '/Tasks/Details/TSK-101', '/Admin/Users'];
    const startStats = getProcStats(targetPid);
    let prevCpu = startStats.cpu;
    log(`SOAK_START | PID=${targetPid} | DB_Tasks=10000 | VUs=${SOAK_VUS} | Duration=${SOAK_SECONDS}s | WS_MB=${startStats.ws} | PM_MB=${startStats.pm} | CPU_s=${startStats.cpu}`);

    let totalOk = 0, totalErr = 0, winOk = 0, winErr = 0;
    const totalStatusCounts = {};
    const allLats = [];
    let winLats = [];
    const endTime = Date.now() + SOAK_SECONDS * 1000;

    const soakWorkers = Array.from({ length: SOAK_VUS }, (_, w) => (async () => {
        let idx = w;
        while (Date.now() < endTime) {
            const u = soakUrls[idx++ % soakUrls.length];
            const t0 = performance.now();
            try {
                const ctrl = new AbortController();
                const timer = setTimeout(() => ctrl.abort(), 15000);
                const r = await fetch(`${BASE_URL}${u}`, { headers: { Cookie: authCookie }, redirect: 'manual', signal: ctrl.signal });
                const body = await r.text();
                clearTimeout(timer);
                const ms = performance.now() - t0;
                const key = `HTTP_${r.status}`;
                totalStatusCounts[key] = (totalStatusCounts[key] || 0) + 1;
                if (r.status === 200 && !body.includes('Something went wrong')) {
                    totalOk++; winOk++;
                    allLats.push(ms);
                    winLats.push(ms);
                } else {
                    totalErr++; winErr++;
                }
            } catch {
                totalStatusCounts['NET_ERR'] = (totalStatusCounts['NET_ERR'] || 0) + 1;
                totalErr++; winErr++;
            }
            if (Date.now() < endTime) await new Promise(r => setTimeout(r, 40));
        }
    })());

    for (let m = 1; m <= 15; m++) {
        const sleepMs = Math.max(0, Math.min(60000, endTime - Date.now()));
        if (sleepMs > 0) await new Promise(r => setTimeout(r, sleepMs));
        const snap = winLats.slice().sort((a, b) => a - b);
        winLats = [];
        const okM = winOk; winOk = 0;
        const errM = winErr; winErr = 0;
        const st = getProcStats(targetPid);
        const dCpu = +(st.cpu - prevCpu).toFixed(2);
        prevCpu = st.cpu;
        log(`MIN_${String(m).padStart(2, '0')} | Ok=${okM} | Err=${errM} | Rps=${(okM / 60).toFixed(1)} | P50=${pct(snap, 0.50).toFixed(1)}ms | P95=${pct(snap, 0.95).toFixed(1)}ms | P99=${pct(snap, 0.99).toFixed(1)}ms | WS_MB=${st.ws} | PM_MB=${st.pm} | CPU_Delta=${dCpu}s | Threads=${st.threads}`);
    }

    await Promise.all(soakWorkers);
    const endStats = getProcStats(targetPid);
    allLats.sort((a, b) => a - b);
    const errPct = (totalOk + totalErr) === 0 ? 0 : (100 * totalErr / (totalOk + totalErr));
    log(`SOAK_FINAL | Elapsed=${SOAK_SECONDS}s | TotalOk=${totalOk} | TotalErr=${totalErr} (${errPct.toFixed(4)}%) | Status=[${formatStatusMap(totalStatusCounts)}] | AvgRps=${(totalOk / SOAK_SECONDS).toFixed(2)} | P50=${pct(allLats, 0.50).toFixed(2)}ms | P95=${pct(allLats, 0.95).toFixed(2)}ms | P99=${pct(allLats, 0.99).toFixed(2)}ms | Max=${(allLats[allLats.length - 1] || 0).toFixed(2)}ms | WS_MB=${startStats.ws}->${endStats.ws} | PM_MB=${startStats.pm}->${endStats.pm} | TotalCpuDelta=${(endStats.cpu - startStats.cpu).toFixed(2)}s`);

    fs.writeFileSync(RESULT_FILE, logLines.join('\n'), 'utf8');
} finally {
    try { server.kill('SIGKILL'); } catch {}
    await new Promise(r => setTimeout(r, 1000));
    try { fs.unlinkSync(SEED_SQL_FILE); } catch {}
    sqlScalar('master', `IF DB_ID('${DB_NAME}') IS NOT NULL BEGIN ALTER DATABASE [${DB_NAME}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [${DB_NAME}]; END`);
    log(`CLEANUP: Dropped ${DB_NAME}.`);
    fs.writeFileSync(RESULT_FILE, logLines.join('\n'), 'utf8');
}
