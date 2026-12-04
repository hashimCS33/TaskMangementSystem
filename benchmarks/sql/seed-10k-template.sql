-- Standalone 10,000-Task Benchmark Seed & Verification Script (Isolated Benchmark DB Only)
-- Usage:
--   sqlcmd -I -S "(localdb)\mssqllocaldb" -d TaskManagementSystemFinal10k -i benchmarks\sql\seed-10k-template.sql
SET NOCOUNT ON;

DECLARE @adminId NVARCHAR(450) = (
    SELECT TOP (1) [Id]
    FROM [dbo].[AspNetUsers]
    ORDER BY [Id]
);

IF @adminId IS NULL
BEGIN
    RAISERROR('No seed user found in dbo.AspNetUsers. Start the app once with SeedAdmin configured before running this seed.', 16, 1);
    RETURN;
END;

;WITH N AS (
    SELECT TOP (10000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects a
    CROSS JOIN sys.all_objects b
)
INSERT INTO [dbo].[Tasks] (
    [Code], [Title], [Description], [Category], [Priority], [Status],
    [Deadline], [CreatedByUserId], [AssignedToUserId],
    [CreatedAtUtc], [UpdatedAtUtc], [ConcurrencyStamp]
)
SELECT
    CONCAT('TSK-', 100 + n),
    CONCAT('Scalability Task #', n, ' - Operational Work Item'),
    CONCAT('Benchmark description for 10k dataset item ', n),
    'Scale10k',
    n % 4,
    n % 3,
    DATEADD(DAY, (n % 30) - 10, CAST('2026-12-04' AS DATE)),
    @adminId,
    @adminId,
    DATEADD(SECOND, -n, SYSUTCDATETIME()),
    SYSUTCDATETIME(),
    NEWID()
FROM N;

ALTER SEQUENCE [dbo].[TaskCodeSeq] RESTART WITH 10101;
UPDATE STATISTICS [dbo].[Tasks] WITH FULLSCAN;

-- Pre-test verification assertions
SELECT
    COUNT(*) AS TotalTasks,
    SUM(CASE WHEN [Code] = 'TSK-101' THEN 1 ELSE 0 END) AS HasTsk101
FROM [dbo].[Tasks];
