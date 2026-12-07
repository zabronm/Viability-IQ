using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ViabilityIQ.Infrastructure.Data;

namespace ViabilityIQ.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261201060000_CompletedAssessmentProjectionSnapshot")]
public sealed class CompletedAssessmentProjectionSnapshot : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF OBJECT_ID(N'dbo.tblAssessments', N'U') IS NULL
    THROW 50082, 'dbo.tblAssessments does not exist.', 1;

IF COL_LENGTH(N'dbo.tblAssessments', N'CompletedProjectionSnapshotJson') IS NULL
BEGIN
    ALTER TABLE dbo.tblAssessments
        ADD CompletedProjectionSnapshotJson nvarchar(max) NULL;
END
ELSE IF NOT EXISTS
(
    SELECT 1
    FROM sys.columns AS c
    JOIN sys.types AS t
        ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N'dbo.tblAssessments', N'U')
      AND c.name = N'CompletedProjectionSnapshotJson'
      AND t.name = N'nvarchar'
      AND c.max_length = -1
)
BEGIN
    THROW 50083, 'CompletedProjectionSnapshotJson exists but is not nvarchar(max).', 1;
END");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
IF COL_LENGTH(N'dbo.tblAssessments', N'CompletedProjectionSnapshotJson') IS NOT NULL
    ALTER TABLE dbo.tblAssessments
        DROP COLUMN CompletedProjectionSnapshotJson;");
    }
}
