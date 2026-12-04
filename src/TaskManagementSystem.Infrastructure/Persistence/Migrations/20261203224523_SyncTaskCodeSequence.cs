using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskManagementSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SyncTaskCodeSequence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[TaskCodeSeq]', N'SO') IS NOT NULL
BEGIN
    DECLARE @maxExisting BIGINT = (
        SELECT ISNULL(MAX(TRY_CAST(SUBSTRING([Code], 5, 20) AS BIGINT)), 100)
        FROM [dbo].[Tasks]
        WHERE [Code] LIKE N'TSK-%'
    );

    DECLARE @target BIGINT = CASE WHEN @maxExisting + 1 < 101 THEN 101 ELSE @maxExisting + 1 END;

    DECLARE @nextToIssue BIGINT = (
        SELECT CASE
            WHEN [last_used_value] IS NULL THEN CAST([current_value] AS BIGINT)
            ELSE CAST([current_value] AS BIGINT) + 1
        END
        FROM sys.sequences
        WHERE [name] = N'TaskCodeSeq' AND [schema_id] = SCHEMA_ID(N'dbo')
    );

    IF @nextToIssue IS NULL OR @nextToIssue < @target
    BEGIN
        DECLARE @sql NVARCHAR(200) = N'ALTER SEQUENCE [dbo].[TaskCodeSeq] RESTART WITH ' + CAST(@target AS NVARCHAR(20)) + N';';
        EXEC sp_executesql @sql;
    END
END;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
