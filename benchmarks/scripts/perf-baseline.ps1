$ErrorActionPreference = "Stop"

$csharpCode = @"
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

public class ScenarioResult
{
    public string Name { get; set; }
    public int Concurrency { get; set; }
    public int TotalRequests { get; set; }
    public int Errors { get; set; }
    public double ErrorRatePct { get; set; }
    public double DurationSec { get; set; }
    public double ThroughputRps { get; set; }
    public double MinMs { get; set; }
    public double AvgMs { get; set; }
    public double P50Ms { get; set; }
    public double P95Ms { get; set; }
    public double P99Ms { get; set; }
    public double MaxMs { get; set; }
    public long AvgBytes { get; set; }
    public string SampleError { get; set; }
}

public class PerfHarness
{
    private readonly string _baseUrl;

    public PerfHarness(string baseUrl)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        ServicePointManager.DefaultConnectionLimit = 100;
        ServicePointManager.ServerCertificateValidationCallback = (sender, cert, chain, errors) => true;
    }

    public HttpClient CreateClient(CookieContainer cookies, bool allowRedirect = true)
    {
        var handler = new HttpClientHandler
        {
            CookieContainer = cookies,
            UseCookies = true,
            AllowAutoRedirect = allowRedirect,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler);
        client.BaseAddress = new Uri(_baseUrl);
        client.Timeout = TimeSpan.FromSeconds(30);
        return client;
    }

    public CookieContainer Login(string email, string password)
    {
        var cookies = new CookieContainer();
        using (var client = CreateClient(cookies, allowRedirect: false))
        {
            var getResp = client.GetAsync("/Account/Login").GetAwaiter().GetResult();
            var html = getResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!getResp.IsSuccessStatusCode)
                throw new Exception("GET /Account/Login failed: " + (int)getResp.StatusCode);

            var m = Regex.Match(html, @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
            if (!m.Success)
                throw new Exception("Could not find antiforgery token on Login page.");
            var token = m.Groups[1].Value;

            var form = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("__RequestVerificationToken", token),
                new KeyValuePair<string, string>("Email", email),
                new KeyValuePair<string, string>("Password", password),
                new KeyValuePair<string, string>("RememberMe", "false")
            });

            var postResp = client.PostAsync("/Account/Login", form).GetAwaiter().GetResult();
            if (postResp.StatusCode != HttpStatusCode.Found && postResp.StatusCode != HttpStatusCode.Redirect)
                throw new Exception("Login failed for " + email + ": HTTP " + (int)postResp.StatusCode);
        }
        return cookies;
    }

    public string InspectEndpoint(string path, CookieContainer cookies)
    {
        var handler = new HttpClientHandler
        {
            CookieContainer = cookies ?? new CookieContainer(),
            UseCookies = cookies != null,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None
        };
        using (var client = new HttpClient(handler))
        {
            client.BaseAddress = new Uri(_baseUrl);
            var req = new HttpRequestMessage(HttpMethod.Get, path);
            req.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip, deflate, br");
            var resp = client.SendAsync(req).GetAwaiter().GetResult();
            var bytes = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            var enc = resp.Content.Headers.ContentEncoding != null ? string.Join(",", resp.Content.Headers.ContentEncoding) : "";
            var cc = resp.Headers.CacheControl != null ? resp.Headers.CacheControl.ToString() : "";
            var etag = resp.Headers.ETag != null ? resp.Headers.ETag.ToString() : "";
            return string.Format("{0} -> HTTP {1} | WireBytes={2} | Encoding=[{3}] | CacheControl=[{4}] | ETag=[{5}]",
                path, (int)resp.StatusCode, bytes.Length, enc, cc, etag);
        }
    }

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        double idx = (p / 100.0) * (sorted.Count - 1);
        int lo = (int)Math.Floor(idx);
        int hi = (int)Math.Ceiling(idx);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
    }

    public ScenarioResult RunGetScenario(string name, string path, CookieContainer cookies, int concurrency, int iterationsPerVu)
    {
        var latencies = new ConcurrentBag<double>();
        var sizes = new ConcurrentBag<long>();
        int errors = 0;
        string sampleError = null;

        var totalSw = Stopwatch.StartNew();
        var tasks = new List<Task>();

        for (int v = 0; v < concurrency; v++)
        {
            tasks.Add(Task.Run(async () =>
            {
                using (var client = CreateClient(cookies, allowRedirect: false))
                {
                    for (int i = 0; i < iterationsPerVu; i++)
                    {
                        var sw = Stopwatch.StartNew();
                        try
                        {
                            var resp = await client.GetAsync(path);
                            var body = await resp.Content.ReadAsByteArrayAsync();
                            sw.Stop();
                            latencies.Add(sw.Elapsed.TotalMilliseconds);
                            sizes.Add(body.Length);
                            if (resp.StatusCode != HttpStatusCode.OK)
                            {
                                Interlocked.Increment(ref errors);
                                if (sampleError == null) sampleError = "HTTP " + (int)resp.StatusCode;
                            }
                        }
                        catch (Exception ex)
                        {
                            sw.Stop();
                            latencies.Add(sw.Elapsed.TotalMilliseconds);
                            Interlocked.Increment(ref errors);
                            if (sampleError == null) sampleError = ex.GetType().Name + ": " + ex.Message;
                        }
                    }
                }
            }));
        }

        Task.WaitAll(tasks.ToArray());
        totalSw.Stop();

        return BuildResult(name, concurrency, concurrency * iterationsPerVu, errors, totalSw.Elapsed.TotalSeconds, latencies, sizes, sampleError);
    }

    public ScenarioResult RunMixedScenario(string name, CookieContainer adminCookies, CookieContainer userCookies, int concurrency, int iterationsPerVu, Action onMidpointSample)
    {
        var latencies = new ConcurrentBag<double>();
        var sizes = new ConcurrentBag<long>();
        int errors = 0;
        string sampleError = null;
        int completed = 0;
        int totalOps = concurrency * iterationsPerVu;
        int sampled = 0;

        string[] adminPaths = new[]
        {
            "/",
            "/?search=PERF&status=In%20Progress&priority=High",
            "/Tasks/Details/TSK-90001",
            "/Admin/Users"
        };
        string[] userPaths = new[]
        {
            "/",
            "/?search=PERF&status=In%20Progress&priority=High",
            "/Tasks/Details/TSK-90002"
        };

        var totalSw = Stopwatch.StartNew();
        var tasks = new List<Task>();

        for (int v = 0; v < concurrency; v++)
        {
            bool isAdmin = (v % 2 == 0);
            var cookies = isAdmin ? adminCookies : userCookies;
            var paths = isAdmin ? adminPaths : userPaths;
            int vuIndex = v;

            tasks.Add(Task.Run(async () =>
            {
                using (var client = CreateClient(cookies, allowRedirect: false))
                {
                    for (int i = 0; i < iterationsPerVu; i++)
                    {
                        var path = paths[(vuIndex + i) % paths.Length];
                        var sw = Stopwatch.StartNew();
                        try
                        {
                            var resp = await client.GetAsync(path);
                            var body = await resp.Content.ReadAsByteArrayAsync();
                            sw.Stop();
                            latencies.Add(sw.Elapsed.TotalMilliseconds);
                            sizes.Add(body.Length);
                            if (resp.StatusCode != HttpStatusCode.OK)
                            {
                                Interlocked.Increment(ref errors);
                                if (sampleError == null) sampleError = path + " -> HTTP " + (int)resp.StatusCode;
                            }
                        }
                        catch (Exception ex)
                        {
                            sw.Stop();
                            latencies.Add(sw.Elapsed.TotalMilliseconds);
                            Interlocked.Increment(ref errors);
                            if (sampleError == null) sampleError = ex.GetType().Name + ": " + ex.Message;
                        }

                        var done = Interlocked.Increment(ref completed);
                        if (onMidpointSample != null && done >= totalOps / 2 && Interlocked.Exchange(ref sampled, 1) == 0)
                        {
                            try { onMidpointSample(); } catch { }
                        }
                    }
                }
            }));
        }

        Task.WaitAll(tasks.ToArray());
        totalSw.Stop();

        return BuildResult(name, concurrency, totalOps, errors, totalSw.Elapsed.TotalSeconds, latencies, sizes, sampleError);
    }

    public ScenarioResult RunWriteUpdateStatusScenario(string name, CookieContainer adminCookies, int concurrency, int writesPerVu)
    {
        // Pre-fetch valid token + ConcurrencyStamp for distinct tasks TSK-90011..TSK-90060 so writes don't collide
        int totalWrites = concurrency * writesPerVu;
        var prepItems = new List<Tuple<string, string, string>>(); // code, token, stamp

        using (var prepClient = CreateClient(adminCookies, allowRedirect: false))
        {
            for (int idx = 0; idx < totalWrites; idx++)
            {
                string code = "TSK-" + (90011 + idx);
                var html = prepClient.GetStringAsync("/Tasks/Details/" + code).GetAwaiter().GetResult();
                var tm = Regex.Match(html, @"action=""/Tasks/UpdateStatus[^""]*""[^>]*>[\s\S]*?name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
                if (!tm.Success)
                    tm = Regex.Match(html, @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
                var sm = Regex.Match(html, @"name=""concurrencyStamp""[^>]*value=""([^""]+)""");
                if (!tm.Success || !sm.Success)
                    throw new Exception("Failed to parse token/stamp for " + code);
                prepItems.Add(Tuple.Create(code, tm.Groups[1].Value, sm.Groups[1].Value));
            }
        }

        var latencies = new ConcurrentBag<double>();
        var sizes = new ConcurrentBag<long>();
        int errors = 0;
        string sampleError = null;

        var totalSw = Stopwatch.StartNew();
        var tasks = new List<Task>();

        for (int v = 0; v < concurrency; v++)
        {
            int vuIndex = v;
            tasks.Add(Task.Run(async () =>
            {
                using (var client = CreateClient(adminCookies, allowRedirect: false))
                {
                    for (int i = 0; i < writesPerVu; i++)
                    {
                        var item = prepItems[vuIndex * writesPerVu + i];
                        var form = new FormUrlEncodedContent(new[]
                        {
                            new KeyValuePair<string, string>("__RequestVerificationToken", item.Item2),
                            new KeyValuePair<string, string>("id", item.Item1),
                            new KeyValuePair<string, string>("status", "In Progress"),
                            new KeyValuePair<string, string>("concurrencyStamp", item.Item3)
                        });

                        var sw = Stopwatch.StartNew();
                        try
                        {
                            var resp = await client.PostAsync("/Tasks/UpdateStatus", form);
                            var body = await resp.Content.ReadAsByteArrayAsync();
                            sw.Stop();
                            latencies.Add(sw.Elapsed.TotalMilliseconds);
                            sizes.Add(body.Length);
                            if (resp.StatusCode != HttpStatusCode.Found && resp.StatusCode != HttpStatusCode.Redirect)
                            {
                                Interlocked.Increment(ref errors);
                                if (sampleError == null) sampleError = item.Item1 + " -> HTTP " + (int)resp.StatusCode;
                            }
                        }
                        catch (Exception ex)
                        {
                            sw.Stop();
                            latencies.Add(sw.Elapsed.TotalMilliseconds);
                            Interlocked.Increment(ref errors);
                            if (sampleError == null) sampleError = ex.GetType().Name + ": " + ex.Message;
                        }
                    }
                }
            }));
        }

        Task.WaitAll(tasks.ToArray());
        totalSw.Stop();

        return BuildResult(name, concurrency, totalWrites, errors, totalSw.Elapsed.TotalSeconds, latencies, sizes, sampleError);
    }

    private static ScenarioResult BuildResult(string name, int concurrency, int totalRequests, int errors, double durationSec, ConcurrentBag<double> latencies, ConcurrentBag<long> sizes, string sampleError)
    {
        var sorted = latencies.OrderBy(x => x).ToList();
        return new ScenarioResult
        {
            Name = name,
            Concurrency = concurrency,
            TotalRequests = totalRequests,
            Errors = errors,
            ErrorRatePct = totalRequests == 0 ? 0 : Math.Round(errors * 100.0 / totalRequests, 2),
            DurationSec = Math.Round(durationSec, 3),
            ThroughputRps = durationSec > 0 ? Math.Round(totalRequests / durationSec, 2) : 0,
            MinMs = sorted.Count > 0 ? Math.Round(sorted[0], 2) : 0,
            AvgMs = sorted.Count > 0 ? Math.Round(sorted.Average(), 2) : 0,
            P50Ms = Math.Round(Percentile(sorted, 50), 2),
            P95Ms = Math.Round(Percentile(sorted, 95), 2),
            P99Ms = Math.Round(Percentile(sorted, 99), 2),
            MaxMs = sorted.Count > 0 ? Math.Round(sorted[sorted.Count - 1], 2) : 0,
            AvgBytes = sizes.Count > 0 ? (long)sizes.Average() : 0,
            SampleError = sampleError ?? ""
        };
    }
}
"@

Add-Type -TypeDefinition $csharpCode -ReferencedAssemblies "System.Net.Http", "System.Core"

$connStr = "Server=(localdb)\mssqllocaldb;Database=TaskManagementSystemDb;Trusted_Connection=True;TrustServerCertificate=True;"
$conn = New-Object System.Data.SqlClient.SqlConnection($connStr)
$conn.Open()

function Get-WebProcMetrics {
    $p = Get-Process -Name "TaskManagementSystem.Web" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $p) { return $null }
    return [PSCustomObject]@{
        Pid = $p.Id
        WS_MB = [math]::Round($p.WorkingSet64 / 1MB, 2)
        PM_MB = [math]::Round($p.PrivateMemorySize64 / 1MB, 2)
        CPU_s = [math]::Round($p.CPU, 3)
        Threads = $p.Threads.Count
    }
}

try {
    # 1. Resolve Admin & User IDs
    $cmd = $conn.CreateCommand()
    $cmd.CommandText = "SELECT Email, Id FROM dbo.AspNetUsers WHERE Email IN ('admin@taskflow.io','user@taskflow.io');"
    $rdr = $cmd.ExecuteReader()
    $users = @{}
    while ($rdr.Read()) { $users[$rdr["Email"]] = $rdr["Id"] }
    $rdr.Close()
    $adminId = $users["admin@taskflow.io"]
    $userId = $users["user@taskflow.io"]
    Write-Output "AdminId=$adminId | UserId=$userId"

    # 2. Seed 500 PERF_BENCH tasks (TSK-90001..TSK-90500) without touching TaskCodeSeq
    $delPre = $conn.CreateCommand()
    $delPre.CommandText = "DELETE FROM dbo.Tasks WHERE Category = 'PERF_BENCH';"
    $delPre.ExecuteNonQuery() | Out-Null

    $seedSql = @"
SET NOCOUNT ON;
DECLARE @i INT = 1;
DECLARE @now DATETIME2 = SYSUTCDATETIME();
DECLARE @today DATE = CAST(@now AS DATE);
WHILE @i <= 500
BEGIN
    DECLARE @code NVARCHAR(20) = 'TSK-' + CAST(90000 + @i AS NVARCHAR(10));
    DECLARE @priority INT = (@i % 4);
    DECLARE @status INT = (@i % 3);
    DECLARE @creator NVARCHAR(450) = CASE WHEN @i % 2 = 0 THEN @userId ELSE @adminId END;
    DECLARE @assignee NVARCHAR(450) = CASE WHEN @i % 3 = 0 THEN NULL WHEN @i % 2 = 0 THEN @userId ELSE @adminId END;
    DECLARE @deadline DATE = CASE WHEN @i % 5 = 0 THEN NULL WHEN @i % 4 = 0 THEN DATEADD(DAY, -((@i % 15) + 1), @today) ELSE DATEADD(DAY, (@i % 30) + 1, @today) END;
    DECLARE @created DATETIME2 = DATEADD(MINUTE, -(@i * 17), @now);

    INSERT INTO dbo.Tasks (Code, Title, Description, Category, Priority, Status, Deadline, CreatedByUserId, AssignedToUserId, CreatedAtUtc, UpdatedAtUtc, ConcurrencyStamp)
    VALUES (
        @code,
        'PERF Benchmark Task #' + CAST(@i AS NVARCHAR(10)) + CASE WHEN @i % 3 = 1 THEN ' Sprint Ops' ELSE ' Backlog Item' END,
        'Realistic operational benchmark description for Task #' + CAST(@i AS NVARCHAR(10)) + ' verifying search, KPI aggregation, and pagination.',
        'PERF_BENCH',
        @priority,
        @status,
        @deadline,
        @creator,
        @assignee,
        @created,
        @created,
        NEWID()
    );
    SET @i = @i + 1;
END
"@
    $seedCmd = $conn.CreateCommand()
    $seedCmd.CommandText = $seedSql
    $seedCmd.Parameters.AddWithValue("@adminId", $adminId) | Out-Null
    $seedCmd.Parameters.AddWithValue("@userId", $userId) | Out-Null
    $seedCmd.ExecuteNonQuery() | Out-Null

    $cntCmd = $conn.CreateCommand()
    $cntCmd.CommandText = "SELECT COUNT(*) FROM dbo.Tasks;"
    $seededTotal = $cntCmd.ExecuteScalar()
    Write-Output "Seeded total tasks in dbo.Tasks: $seededTotal (500 PERF_BENCH + 3 original)"

    # 3. Authenticate Admin & Standard User (TEST-ONLY SYNTHETIC LOCAL CREDENTIALS — NEVER USE IN PRODUCTION)
    $baseUrl = if ($env:TASKFLOW_BASE_URL) { $env:TASKFLOW_BASE_URL } else { "https://localhost:7290" }
    $adminEmail = if ($env:TASKFLOW_TEST_ADMIN_EMAIL) { $env:TASKFLOW_TEST_ADMIN_EMAIL } else { "admin@taskflow.io" }
    $adminPass = if ($env:TASKFLOW_TEST_ADMIN_PASSWORD) { $env:TASKFLOW_TEST_ADMIN_PASSWORD } else { "AdminPass123!" }
    $userEmail = if ($env:TASKFLOW_TEST_USER_EMAIL) { $env:TASKFLOW_TEST_USER_EMAIL } else { "user@taskflow.io" }
    $userPass = if ($env:TASKFLOW_TEST_USER_PASSWORD) { $env:TASKFLOW_TEST_USER_PASSWORD } else { "UserPass123!" }
    $harness = New-Object PerfHarness($baseUrl)
    $adminCookies = $harness.Login($adminEmail, $adminPass)
    $userCookies = $harness.Login($userEmail, $userPass)
    Write-Output "Authenticated Admin and Standard User sessions successfully."

    # 4. Inspect wire headers / compression
    Write-Output "`n=== HTTP WIRE HEADERS & COMPRESSION ==="
    Write-Output ($harness.InspectEndpoint("/Account/Login", $null))
    Write-Output ($harness.InspectEndpoint("/", $adminCookies))
    Write-Output ($harness.InspectEndpoint("/css/app.css", $null))
    Write-Output ($harness.InspectEndpoint("/js/dashboard.js", $null))

    # 5. Warmup
    $null = $harness.RunGetScenario("Warmup", "/", $adminCookies, 1, 3)
    $null = $harness.RunGetScenario("WarmupUser", "/", $userCookies, 1, 2)
    $null = $harness.RunGetScenario("WarmupDetails", "/Tasks/Details/TSK-90001", $adminCookies, 1, 2)
    $null = $harness.RunGetScenario("WarmupAdmin", "/Admin/Users", $adminCookies, 1, 2)

    $beforeProc = Get-WebProcMetrics
    Write-Output "`n=== PROCESS METRICS (BEFORE LOAD) ==="
    Write-Output ($beforeProc | ConvertTo-Json -Compress)

    # 6. Execute Load Test Scenarios
    $results = @()
    $results += $harness.RunGetScenario("GET / (Dashboard - Admin)", "/", $adminCookies, 10, 10)
    $results += $harness.RunGetScenario("GET / (Dashboard - Admin)", "/", $adminCookies, 25, 10)

    $results += $harness.RunGetScenario("GET / (Dashboard - User)", "/", $userCookies, 10, 10)
    $results += $harness.RunGetScenario("GET / (Dashboard - User)", "/", $userCookies, 25, 10)

    $results += $harness.RunGetScenario("GET / Filtered Search (Admin)", "/?search=PERF&status=In%20Progress&priority=High", $adminCookies, 10, 10)
    $results += $harness.RunGetScenario("GET / Filtered Search (Admin)", "/?search=PERF&status=In%20Progress&priority=High", $adminCookies, 25, 10)

    $results += $harness.RunGetScenario("GET /Tasks/Details/TSK-90001", "/Tasks/Details/TSK-90001", $adminCookies, 10, 10)
    $results += $harness.RunGetScenario("GET /Tasks/Details/TSK-90001", "/Tasks/Details/TSK-90001", $adminCookies, 25, 10)

    $results += $harness.RunGetScenario("GET /Admin/Users", "/Admin/Users", $adminCookies, 10, 10)
    $results += $harness.RunGetScenario("GET /Admin/Users", "/Admin/Users", $adminCookies, 25, 10)

    $script:midProc = $null
    $midAction = [Action]{ $script:midProc = Get-WebProcMetrics }
    $results += $harness.RunMixedScenario("Mixed Read Workload (50% Admin / 50% User)", $adminCookies, $userCookies, 10, 10, $null)
    $results += $harness.RunMixedScenario("Mixed Read Workload (50% Admin / 50% User)", $adminCookies, $userCookies, 25, 10, $midAction)

    $results += $harness.RunWriteUpdateStatusScenario("POST /Tasks/UpdateStatus (Concurrent Writes)", $adminCookies, 10, 5)

    $afterProc = Get-WebProcMetrics

    Write-Output "`n=== LOAD TEST RESULTS ==="
    $results | Format-Table Name, Concurrency, TotalRequests, Errors, ErrorRatePct, ThroughputRps, MinMs, P50Ms, P95Ms, P99Ms, MaxMs, AvgBytes -AutoSize | Out-String | Write-Output
    Write-Output "=== LOAD TEST RESULTS (JSON) ==="
    $results | ConvertTo-Json -Depth 3 | Write-Output

    Write-Output "`n=== PROCESS METRICS (DURING 25-VU & AFTER LOAD) ==="
    Write-Output ("BEFORE: " + ($beforeProc | ConvertTo-Json -Compress))
    if ($null -ne $script:midProc) { Write-Output ("MID_25VU: " + ($script:midProc | ConvertTo-Json -Compress)) }
    Write-Output ("AFTER: " + ($afterProc | ConvertTo-Json -Compress))
    if ($null -ne $beforeProc -and $null -ne $afterProc) {
        Write-Output ("CPU_DELTA_S: " + [math]::Round($afterProc.CPU_s - $beforeProc.CPU_s, 3))
    }

    # 7. SQL Server DMV Top Queries
    Write-Output "`n=== SQL SERVER TOP QUERIES (sys.dm_exec_query_stats) ==="
    $dmvCmd = $conn.CreateCommand()
    $dmvCmd.CommandText = @"
SELECT TOP 15
    qs.execution_count,
    CAST(qs.total_elapsed_time / 1000.0 AS DECIMAL(12,2)) AS total_elapsed_ms,
    CAST((qs.total_elapsed_time / 1000.0) / NULLIF(qs.execution_count, 0) AS DECIMAL(10,3)) AS avg_elapsed_ms,
    CAST(qs.max_elapsed_time / 1000.0 AS DECIMAL(10,3)) AS max_elapsed_ms,
    qs.total_logical_reads / NULLIF(qs.execution_count, 0) AS avg_logical_reads,
    REPLACE(REPLACE(SUBSTRING(st.text, (qs.statement_start_offset/2)+1,
        ((CASE qs.statement_end_offset WHEN -1 THEN DATALENGTH(st.text) ELSE qs.statement_end_offset END - qs.statement_start_offset)/2)+1), CHAR(13), ' '), CHAR(10), ' ') AS query_text
FROM sys.dm_exec_query_stats qs
CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) st
WHERE st.text NOT LIKE '%sys.dm_exec_query_stats%'
  AND (st.text LIKE '%Tasks%' OR st.text LIKE '%AspNetUsers%' OR st.text LIKE '%AspNetUserRoles%' OR st.text LIKE '%AspNetRoles%')
ORDER BY qs.total_elapsed_time DESC;
"@
    $dmvRdr = $dmvCmd.ExecuteReader()
    $qIdx = 1
    while ($dmvRdr.Read()) {
        $qt = ($dmvRdr["query_text"].ToString() -replace '\s+', ' ').Trim()
        if ($qt.Length -gt 220) { $qt = $qt.Substring(0, 220) + "..." }
        Write-Output ("Q{0:D2} | Exec={1} | TotalMs={2} | AvgMs={3} | MaxMs={4} | AvgReads={5} | SQL={6}" -f $qIdx, $dmvRdr["execution_count"], $dmvRdr["total_elapsed_ms"], $dmvRdr["avg_elapsed_ms"], $dmvRdr["max_elapsed_ms"], $dmvRdr["avg_logical_reads"], $qt)
        $qIdx++
    }
    $dmvRdr.Close()
}
finally {
    Write-Output "`n=== CLEANUP ==="
    if ($conn.State -eq 'Open') {
        $cleanup = $conn.CreateCommand()
        $cleanup.CommandText = "DELETE FROM dbo.Tasks WHERE Category = 'PERF_BENCH';"
        $deleted = $cleanup.ExecuteNonQuery()
        $verify = $conn.CreateCommand()
        $verify.CommandText = "SELECT COUNT(*) FROM dbo.Tasks;"
        $remaining = $verify.ExecuteScalar()
        Write-Output "Deleted PERF_BENCH rows: $deleted | Remaining dbo.Tasks count: $remaining"
        $conn.Close()
    }
}
