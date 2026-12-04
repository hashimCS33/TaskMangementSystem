$ErrorActionPreference = 'Stop'
# Repo-relative paths — 100% reproducible from any fresh clone (zero machine-specific paths)
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$sqlServer = if ($env:TASKFLOW_SQL_SERVER) { $env:TASKFLOW_SQL_SERVER } else { '(localdb)\mssqllocaldb' }
$dbName = 'TaskManagementSystemPerfBench'
$connStr = "Server=$sqlServer;Database=$dbName;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
$webProj = Join-Path $repoRoot 'src\TaskManagementSystem.Web'
$infraProj = Join-Path $repoRoot 'src\TaskManagementSystem.Infrastructure'
$tempDir = [System.IO.Path]::GetTempPath()
$outLog = Join-Path $tempDir 'taskflow_bench_out.log'
$errLog = Join-Path $tempDir 'taskflow_bench_err.log'
$port = 5411
$baseUrl = "http://127.0.0.1:$port"

# 0. Drop if leftover & apply real EF Core migrations to isolated benchmark DB
sqlcmd -I -l 30 -S $sqlServer -d master -Q "IF DB_ID('$dbName') IS NOT NULL BEGIN ALTER DATABASE [$dbName] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$dbName]; END" | Out-Null

# TEST-ONLY SYNTHETIC ISOLATED BENCHMARK CREDENTIALS — NEVER USE IN PRODUCTION
$env:ConnectionStrings__DefaultConnection = $connStr
$env:SeedAdmin__FullName = 'Bench Admin'
$env:SeedAdmin__Email = 'benchadmin@taskflow.io'
$env:SeedAdmin__Password = 'BenchAdmin123!'
$env:RateLimiting__AuthPermitLimit = '1000'

dotnet ef database update --project $infraProj --startup-project $webProj --no-build | Out-Null

# Start isolated web instance
$proc = Start-Process -FilePath 'dotnet' `
    -ArgumentList "run --project `"$webProj`" --no-build --urls $baseUrl" `
    -PassThru -NoNewWindow `
    -RedirectStandardOutput $outLog `
    -RedirectStandardError $errLog

try {
    $ready = $false
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 300
        $c = & curl.exe -s -o NUL -w "%{http_code}" "$baseUrl/Account/Login" 2>$null
        if ($c -eq '200') { $ready = $true; break }
    }
    if (-not $ready) { throw "Isolated benchmark server failed to start." }

    # Seed 2,500 tasks into isolated DB + advance TaskCodeSeq above 2600 + UPDATE STATISTICS
    $adminId = (sqlcmd -S '(localdb)\mssqllocaldb' -d $dbName -h -1 -W -Q "SET NOCOUNT ON; SELECT TOP 1 Id FROM AspNetUsers WHERE Email = 'benchadmin@taskflow.io';" | Where-Object { $_.Trim() -ne '' } | Select-Object -First 1).Trim()

    $seedSql = @"
SET NOCOUNT ON;
;WITH N AS (
    SELECT TOP (2500) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects a CROSS JOIN sys.all_objects b
)
INSERT INTO [dbo].[Tasks] ([Code],[Title],[Description],[Category],[Priority],[Status],[Deadline],[CreatedByUserId],[AssignedToUserId],[CreatedAtUtc],[UpdatedAtUtc],[ConcurrencyStamp])
SELECT
    CONCAT('TSK-', 100 + n),
    CONCAT('Scalability Task #', n, ' - Operational Sprint Item'),
    CONCAT('Detailed benchmark description for item ', n),
    'Scale Bench',
    n % 4,
    n % 3,
    DATEADD(DAY, (n % 30) - 10, CAST('2026-12-04' AS DATE)),
    '$adminId',
    '$adminId',
    DATEADD(MINUTE, -n, SYSUTCDATETIME()),
    SYSUTCDATETIME(),
    NEWID()
FROM N;
ALTER SEQUENCE [dbo].[TaskCodeSeq] RESTART WITH 2601;
UPDATE STATISTICS [dbo].[Tasks] WITH FULLSCAN;
SELECT COUNT(*) AS TotalTasks FROM [dbo].[Tasks];
"@
    sqlcmd -S '(localdb)\mssqllocaldb' -d $dbName -Q $seedSql

    Write-Output "`n=== SQL EXECUTION PLAN & STATISTICS IO EVIDENCE (2,500 TASKS) ==="
    $planFile = Join-Path $tempDir 'taskflow_showplan.sql'
    @"
SET SHOWPLAN_TEXT ON;
GO
SELECT [t].[Id],[t].[Code],[t].[Title] FROM [dbo].[Tasks] AS [t] ORDER BY [t].[CreatedAtUtc] DESC, [t].[Id] DESC OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY;
GO
SELECT [t].[Id],[t].[Code],[t].[Title] FROM [dbo].[Tasks] AS [t] WHERE [t].[Status] = 1 AND [t].[Priority] = 2 ORDER BY [t].[CreatedAtUtc] DESC, [t].[Id] DESC OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY;
GO
SET SHOWPLAN_TEXT OFF;
GO
"@ | Set-Content -Path $planFile -Encoding UTF8
    sqlcmd -S '(localdb)\mssqllocaldb' -d $dbName -W -i $planFile
    Remove-Item $planFile -Force -ErrorAction SilentlyContinue

    # Compiled C# 5 load runner for 2,500-task scalability, 20s sustained load, response correctness, and 20-way concurrent writes
    Add-Type -TypeDefinition @"
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

public static class ScaleRunner
{
    public static string Run(string baseUrl)
    {
        var handler = new HttpClientHandler { UseCookies = true, CookieContainer = new CookieContainer(), AllowAutoRedirect = false };
        using (var client = new HttpClient(handler) { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(30) })
        {
            var loginHtml = client.GetStringAsync("/Account/Login").GetAwaiter().GetResult();
            var tok = Regex.Match(loginHtml, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
            var loginResp = client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "__RequestVerificationToken", tok },
                { "Email", "benchadmin@taskflow.io" },
                { "Password", "BenchAdmin123!" }
            })).GetAwaiter().GetResult();
            if (loginResp.StatusCode != HttpStatusCode.Redirect)
                throw new Exception("Login failed: " + loginResp.StatusCode);

            var sb = new StringBuilder();

            sb.AppendLine("=== 2,500-TASK SCALABILITY (25 VU, 250 REQS EACH) ===");
            sb.AppendLine(RunFixed(client, "Dashboard (2,500 tasks)", "/", 25, 250, "2500"));
            sb.AppendLine(RunFixed(client, "Filtered Status+Priority (2,500 tasks)", "/?status=In%20Progress&priority=High", 25, 250, "TSK-"));
            sb.AppendLine(RunFixed(client, "Details TSK-101 (2,500 tasks)", "/Tasks/Details/TSK-101", 25, 250, "TSK-101"));
            sb.AppendLine(RunFixed(client, "Admin Users (2,500 tasks)", "/Admin/Users", 25, 250, "benchadmin@taskflow.io"));

            sb.AppendLine("\n=== SUSTAINED 20-SECOND MIXED LOAD (20 VU) ===");
            var urls = new[] { "/", "/?status=In%20Progress&priority=High", "/Tasks/Details/TSK-101", "/Admin/Users" };
            var lats = new ConcurrentBag<double>();
            int ok = 0, err = 0;
            var sw = Stopwatch.StartNew();
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var workers = Enumerable.Range(0, 20).Select(w => Task.Run(async () =>
            {
                int idx = w;
                while (!cts.IsCancellationRequested)
                {
                    var u = urls[idx++ % urls.Length];
                    var rsw = Stopwatch.StartNew();
                    try
                    {
                        using (var r = await client.GetAsync(u, cts.Token))
                        {
                            var body = await r.Content.ReadAsStringAsync();
                            rsw.Stop();
                            if (r.StatusCode == HttpStatusCode.OK && !body.Contains("Something went wrong"))
                            {
                                lats.Add(rsw.Elapsed.TotalMilliseconds);
                                Interlocked.Increment(ref ok);
                            }
                            else Interlocked.Increment(ref err);
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch { Interlocked.Increment(ref err); }
                }
            })).ToArray();
            Task.WaitAll(workers);
            sw.Stop();
            var arr = lats.OrderBy(x => x).ToArray();
            sb.AppendLine(string.Format("Sustained20s | TotalOk={0} | Errors={1} | Rps={2:F2} | P50={3:F2}ms | P95={4:F2}ms | P99={5:F2}ms | Max={6:F2}ms",
                ok, err, ok / sw.Elapsed.TotalSeconds, Pct(arr, 0.50), Pct(arr, 0.95), Pct(arr, 0.99), arr.Length > 0 ? arr[arr.Length - 1] : 0));

            sb.AppendLine("\n=== CONCURRENT WRITE CONSISTENCY (20 SIMULTANEOUS POST /Tasks/Create) ===");
            var createHtml = client.GetStringAsync("/Tasks/Create").GetAwaiter().GetResult();
            var createTok = Regex.Match(createHtml, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
            int wOk = 0, wErr = 0;
            var wSw = Stopwatch.StartNew();
            var writeTasks = Enumerable.Range(1, 20).Select(i => Task.Run(async () =>
            {
                var resp = await client.PostAsync("/Tasks/Create", new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    { "__RequestVerificationToken", createTok },
                    { "Title", "Concurrent Write Verification " + i },
                    { "Priority", "High" },
                    { "Status", "To Do" }
                }));
                if (resp.StatusCode == HttpStatusCode.Redirect) Interlocked.Increment(ref wOk);
                else Interlocked.Increment(ref wErr);
            })).ToArray();
            Task.WaitAll(writeTasks);
            wSw.Stop();
            sb.AppendLine(string.Format("ConcurrentCreate20 | Succeeded={0} | Failed={1} | DurationMs={2:F1}", wOk, wErr, wSw.Elapsed.TotalMilliseconds));

            return sb.ToString();
        }
    }

    private static string RunFixed(HttpClient client, string name, string url, int vu, int total, string expectedSubstring)
    {
        var lats = new ConcurrentBag<double>();
        int ok = 0, err = 0, issued = 0;
        var sw = Stopwatch.StartNew();
        var tasks = Enumerable.Range(0, vu).Select(_ => Task.Run(async () =>
        {
            while (true)
            {
                if (Interlocked.Increment(ref issued) > total) break;
                var rsw = Stopwatch.StartNew();
                try
                {
                    using (var r = await client.GetAsync(url))
                    {
                        var body = await r.Content.ReadAsStringAsync();
                        rsw.Stop();
                        if (r.StatusCode == HttpStatusCode.OK && body.Contains(expectedSubstring))
                        {
                            lats.Add(rsw.Elapsed.TotalMilliseconds);
                            Interlocked.Increment(ref ok);
                        }
                        else Interlocked.Increment(ref err);
                    }
                }
                catch { Interlocked.Increment(ref err); }
            }
        })).ToArray();
        Task.WaitAll(tasks);
        sw.Stop();
        var arr = lats.OrderBy(x => x).ToArray();
        return string.Format("{0} | Ok={1}/{2} | Err={3} | Rps={4:F2} | P50={5:F2}ms | P95={6:F2}ms | P99={7:F2}ms",
            name, ok, total, err, ok / sw.Elapsed.TotalSeconds, Pct(arr, 0.50), Pct(arr, 0.95), Pct(arr, 0.99));
    }

    private static double Pct(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        var idx = (int)Math.Ceiling(p * sorted.Length) - 1;
        if (idx < 0) idx = 0;
        if (idx >= sorted.Length) idx = sorted.Length - 1;
        return sorted[idx];
    }
}
"@ -ReferencedAssemblies System.Net.Http, System.Core

    $beforeProc = Get-Process -Id $proc.Id
    $beforeCpu = $beforeProc.CPU
    $beforeWs = [Math]::Round($beforeProc.WorkingSet64 / 1MB, 2)

    $output = [ScaleRunner]::Run($baseUrl)
    Write-Output $output

    $afterProc = Get-Process -Id $proc.Id
    $afterCpu = $afterProc.CPU
    $afterWs = [Math]::Round($afterProc.WorkingSet64 / 1MB, 2)
    Write-Output "ISOLATED_PROC_METRICS | WS_MB: $beforeWs -> $afterWs | CPU_Delta_s: $([Math]::Round($afterCpu - $beforeCpu, 3))"

    # Verify exact DB write consistency (2500 + 20 = 2520 rows, 2520 distinct codes)
    sqlcmd -S '(localdb)\mssqllocaldb' -d $dbName -W -Q "SET NOCOUNT ON; SELECT COUNT(*) AS TotalRows, COUNT(DISTINCT Code) AS DistinctCodes FROM [dbo].[Tasks];"
}
finally {
    if ($proc -and -not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
    Remove-Item $outLog, $errLog -Force -ErrorAction SilentlyContinue
    sqlcmd -S '(localdb)\mssqllocaldb' -d master -Q "IF DB_ID('$dbName') IS NOT NULL BEGIN ALTER DATABASE [$dbName] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$dbName]; END" | Out-Null
    Write-Output "CLEANUP: Dropped isolated benchmark database $dbName."
}
