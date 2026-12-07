SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.tblAssessments', N'U') IS NULL
    THROW 50082, 'dbo.tblAssessments does not exist.', 1;
GO

IF COL_LENGTH(N'dbo.tblAssessments', N'CompletedProjectionSnapshotJson') IS NULL
    ALTER TABLE dbo.tblAssessments
        ADD CompletedProjectionSnapshotJson nvarchar(max) NULL;
GO

IF NOT EXISTS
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
    THROW 50083, 'CompletedProjectionSnapshotJson exists but is not nvarchar(max).', 1;
GO
