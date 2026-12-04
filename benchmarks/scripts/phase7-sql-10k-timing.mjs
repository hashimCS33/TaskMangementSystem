import { execSync } from 'child_process';
import fs from 'fs';
import os from 'os';
import path from 'path';
import { fileURLToPath } from 'url';

// Pure SQL Server Query Execution Time Benchmark vs. NFR-SCAL-01 (100 ms target at 10,000 tasks)
// Measured directly inside SQL Server (separate from HTTP/Kestrel/Razor latency).
// Repo-relative paths — 100% reproducible from any fresh clone (zero machine-specific paths).
const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.resolve(__dirname, '..', '..');
const SQL_SERVER = process.env.TASKFLOW_SQL_SERVER || '(localdb)\\mssqllocaldb';
const DB_NAME = 'TaskManagementSystemSqlTiming10k';
const CONN_STR = `Server=${SQL_SERVER};Database=${DB_NAME};Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True`;
const WEB_DIR = path.join(REPO_ROOT, 'src', 'TaskManagementSystem.Web');
const INFRA_PROJ = path.join(REPO_ROOT, 'src', 'TaskManagementSystem.Infrastructure');
const SEED_TEMPLATE = path.join(REPO_ROOT, 'benchmarks', 'sql', 'seed-10k-template.sql');
const OUT_FILE = path.join(REPO_ROOT, 'benchmarks', 'results', 'phase7-sql-10k-timing.txt');
const TEMP_SQL = path.join(os.tmpdir(), `taskflow-sql-timing-${Date.now()}.sql`);

function sqlRun(db, query) {
    return execSync(`sqlcmd -I -l 30 -S "${SQL_SERVER}" -d "${db}" -h -1 -W -Q "SET NOCOUNT ON; ${query.replace(/"/g, '\\"')}"`, { encoding: 'utf8' });
}

function sqlRunFile(db, sqlText) {
    fs.writeFileSync(TEMP_SQL, sqlText, 'utf8');
    return execSync(`sqlcmd -I -l 30 -S "${SQL_SERVER}" -d "${db}" -W -i "${TEMP_SQL}" 2>&1`, { encoding: 'utf8' });
}

function pct(sorted, p) {
    if (!sorted.length) return 0;
    const idx = Math.max(0, Math.min(sorted.length - 1, Math.ceil(p * sorted.length) - 1));
    return sorted[idx];
}

const lines = [];
const log = m => { console.log(m); lines.push(m); };

try {
    // 1. Create clean isolated 10,000-task database with all 4 EF Core migrations
    sqlRun('master', `IF DB_ID('${DB_NAME}') IS NOT NULL BEGIN ALTER DATABASE [${DB_NAME}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [${DB_NAME}]; END`);
    const env = { ...process.env, ConnectionStrings__DefaultConnection: CONN_STR };
    execSync(`dotnet ef database update --project "${INFRA_PROJ}" --startup-project "${WEB_DIR}" --no-build`, { env, stdio: 'pipe' });

    // Insert synthetic test user so seed-10k-template.sql can seed 10,000 tasks
    sqlRun(DB_NAME, `INSERT INTO [dbo].[AspNetUsers] ([Id],[FullName],[IsActive],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnabled],[AccessFailedCount]) VALUES ('sql-bench-admin','SQL Bench Admin',1,'sqlbench@taskflow.io','SQLBENCH@TASKFLOW.IO','sqlbench@taskflow.io','SQLBENCH@TASKFLOW.IO',1,0,0,1,0);`);
    const seedOut = execSync(`sqlcmd -I -l 30 -S "${SQL_SERVER}" -d "${DB_NAME}" -W -i "${SEED_TEMPLATE}"`, { encoding: 'utf8' });
    const countCheck = sqlRun(DB_NAME, `SELECT COUNT(*) FROM [dbo].[Tasks]`).trim();
    const tsk101Check = sqlRun(DB_NAME, `SELECT COUNT(*) FROM [dbo].[Tasks] WHERE [Code] = N'TSK-101'`).trim();
    if (countCheck !== '10000' || tsk101Check !== '1') {
        throw new Error(`Seed verification failed: count=${countCheck}, TSK-101=${tsk101Check}\n${seedOut}`);
    }

    log(`SQL_TIMING_PREFLIGHT | DB=${DB_NAME} | DB_Tasks=${countCheck} | TSK-101=${tsk101Check} | Target=NFR-SCAL-01 (<= 100 ms pure SQL)`);
    log('Iterations: 1 warmup + 10 measured warm executions per query (SQL-side DATEDIFF_BIG microsecond timing + STATISTICS IO logical reads).\n');

    const queries = [
        {
            name: 'Q1_Dashboard_TotalCount',
            sql: `SELECT COUNT(*) FROM [dbo].[Tasks];`
        },
        {
            name: 'Q2_Dashboard_Default_Page1',
            sql: `SELECT [t].[Id],[t].[AssignedToUserId],[t].[Category],[t].[Code],[t].[ConcurrencyStamp],[t].[CreatedAtUtc],[t].[CreatedByUserId],[t].[Deadline],[t].[Description],[t].[Priority],[t].[Status],[t].[Title],[t].[UpdatedAtUtc] FROM [dbo].[Tasks] AS [t] ORDER BY [t].[CreatedAtUtc] DESC, [t].[Id] DESC OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY;`
        },
        {
            name: 'Q3_Dashboard_Filtered_Status_Priority_Page1',
            sql: `SELECT [t].[Id],[t].[AssignedToUserId],[t].[Category],[t].[Code],[t].[ConcurrencyStamp],[t].[CreatedAtUtc],[t].[CreatedByUserId],[t].[Deadline],[t].[Description],[t].[Priority],[t].[Status],[t].[Title],[t].[UpdatedAtUtc] FROM [dbo].[Tasks] AS [t] WHERE [t].[Status] = 1 AND [t].[Priority] = 2 ORDER BY [t].[CreatedAtUtc] DESC, [t].[Id] DESC OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY;`
        },
        {
            name: 'Q4_Dashboard_SqlGrouped_KPI',
            sql: `SELECT [t].[Status], CASE WHEN [t].[Status] <> 2 AND [t].[Deadline] IS NOT NULL AND [t].[Deadline] < CAST('2026-12-04' AS DATE) THEN 1 ELSE 0 END AS IsOverdue, CASE WHEN [t].[Status] = 1 THEN [t].[AssignedToUserId] ELSE NULL END AS InProgressAssignee, COUNT(*) AS Cnt FROM [dbo].[Tasks] AS [t] GROUP BY [t].[Status], CASE WHEN [t].[Status] <> 2 AND [t].[Deadline] IS NOT NULL AND [t].[Deadline] < CAST('2026-12-04' AS DATE) THEN 1 ELSE 0 END, CASE WHEN [t].[Status] = 1 THEN [t].[AssignedToUserId] ELSE NULL END;`
        },
        {
            name: 'Q5_Task_Details_ByCode',
            sql: `SELECT TOP(1) [t].[Id],[t].[AssignedToUserId],[t].[Category],[t].[Code],[t].[ConcurrencyStamp],[t].[CreatedAtUtc],[t].[CreatedByUserId],[t].[Deadline],[t].[Description],[t].[Priority],[t].[Status],[t].[Title],[t].[UpdatedAtUtc] FROM [dbo].[Tasks] AS [t] WHERE [t].[Code] = N'TSK-101';`
        },
        {
            name: 'Q6a_FreeText_LIKE_Search_Count',
            sql: `SELECT COUNT(*) FROM [dbo].[Tasks] AS [t] WHERE [t].[Title] LIKE N'%Scalability Task #999%' OR [t].[Code] LIKE N'%Scalability Task #999%' OR ([t].[Description] IS NOT NULL AND [t].[Description] LIKE N'%Scalability Task #999%');`
        },
        {
            name: 'Q6b_FreeText_LIKE_Search_Page1',
            sql: `SELECT [t].[Id],[t].[AssignedToUserId],[t].[Category],[t].[Code],[t].[ConcurrencyStamp],[t].[CreatedAtUtc],[t].[CreatedByUserId],[t].[Deadline],[t].[Description],[t].[Priority],[t].[Status],[t].[Title],[t].[UpdatedAtUtc] FROM [dbo].[Tasks] AS [t] WHERE [t].[Title] LIKE N'%Scalability Task #999%' OR [t].[Code] LIKE N'%Scalability Task #999%' OR ([t].[Description] IS NOT NULL AND [t].[Description] LIKE N'%Scalability Task #999%') ORDER BY [t].[CreatedAtUtc] DESC, [t].[Id] DESC OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY;`
        }
    ];

    for (const q of queries) {
        // Warmup once
        sqlRunFile(DB_NAME, `SET NOCOUNT ON;\n${q.sql}\n`);

        const elapsedMs = [];
        const cpuMs = [];
        let logicalReads = 0;

        for (let i = 0; i < 10; i++) {
            const batch = `
SET NOCOUNT ON;
SET STATISTICS TIME ON;
SET STATISTICS IO ON;
DECLARE @t0 DATETIME2(7) = SYSUTCDATETIME();
${q.sql}
DECLARE @us BIGINT = DATEDIFF_BIG(MICROSECOND, @t0, SYSUTCDATETIME());
SET STATISTICS TIME OFF;
SET STATISTICS IO OFF;
PRINT CONCAT('SQL_ELAPSED_MS=', CAST(@us / 1000.0 AS DECIMAL(12,3)));
`;
            const out = sqlRunFile(DB_NAME, batch);
            const mElapsed = out.match(/SQL_ELAPSED_MS=([\d.]+)/);
            if (mElapsed) elapsedMs.push(parseFloat(mElapsed[1]));
            const mCpu = [...out.matchAll(/CPU time = (\d+) ms,\s+elapsed time = (\d+) ms/g)];
            if (mCpu.length > 0) {
                const maxCpu = Math.max(...mCpu.map(m => parseInt(m[1], 10)));
                cpuMs.push(maxCpu);
            }
            const mReads = out.match(/Table 'Tasks'\. Scan count \d+, logical reads (\d+)/);
            if (mReads) logicalReads = parseInt(mReads[1], 10);
        }

        elapsedMs.sort((a, b) => a - b);
        const avg = elapsedMs.reduce((a, b) => a + b, 0) / elapsedMs.length;
        const p50 = pct(elapsedMs, 0.50);
        const p95 = pct(elapsedMs, 0.95);
        const max = elapsedMs[elapsedMs.length - 1];
        const avgCpu = cpuMs.length ? (cpuMs.reduce((a, b) => a + b, 0) / cpuMs.length) : 0;
        const verdict = p95 <= 100 ? 'PASS (<= 100 ms)' : 'EXCEEDS 100 ms';

        log(`${q.name} | Avg=${avg.toFixed(3)}ms | P50=${p50.toFixed(3)}ms | P95=${p95.toFixed(3)}ms | Max=${max.toFixed(3)}ms | AvgSqlCpu=${avgCpu.toFixed(1)}ms | LogicalReads=${logicalReads} | NFR-SCAL-01=${verdict}`);
    }

    fs.writeFileSync(OUT_FILE, lines.join('\n'), 'utf8');
} finally {
    try { fs.unlinkSync(TEMP_SQL); } catch {}
    sqlRun('master', `IF DB_ID('${DB_NAME}') IS NOT NULL BEGIN ALTER DATABASE [${DB_NAME}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [${DB_NAME}]; END`);
    log(`\nCLEANUP | Dropped isolated database ${DB_NAME}.`);
    fs.writeFileSync(OUT_FILE, lines.join('\n'), 'utf8');
}
