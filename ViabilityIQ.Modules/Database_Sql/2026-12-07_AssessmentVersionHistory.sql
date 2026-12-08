SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.tblAssessments', N'U') IS NULL
    THROW 50100, 'dbo.tblAssessments must exist before assessment version history is installed.', 1;
GO

IF COL_LENGTH(N'dbo.tblAssessments', N'CompletedProjectionSnapshotJson') IS NULL
BEGIN
    ALTER TABLE dbo.tblAssessments
        ADD CompletedProjectionSnapshotJson nvarchar(max) NULL;
END;
GO

BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.tblAssessmentVersions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.tblAssessmentVersions
    (
        AssessmentVersionId       bigint IDENTITY(1,1) NOT NULL,
        TenantId                  bigint NOT NULL,
        AssessmentId              bigint NOT NULL,
        VersionNumber             int NOT NULL,
        VersionName               nvarchar(120) NOT NULL,
        ChangeSummary             nvarchar(1000) NULL,
        CaptureType               nvarchar(20) NOT NULL,
        SnapshotSchemaVersion     int NOT NULL,
        InputSnapshotJson         nvarchar(max) NOT NULL,
        ProjectionSnapshotJson    nvarchar(max) NOT NULL,
        CreatedDate               datetime2(7) NOT NULL,
        CreatedBy                 bigint NOT NULL,
        CONSTRAINT PK_tblAssessmentVersions
            PRIMARY KEY CLUSTERED (AssessmentVersionId),
        CONSTRAINT UQ_tblAssessmentVersions_Assessment_Version
            UNIQUE (AssessmentId, VersionNumber),
        CONSTRAINT CK_tblAssessmentVersions_VersionNumber
            CHECK (VersionNumber > 0),
        CONSTRAINT CK_tblAssessmentVersions_CaptureType
            CHECK (CaptureType IN (N'Checkpoint', N'Completion')),
        CONSTRAINT CK_tblAssessmentVersions_InputSnapshotJson
            CHECK (ISJSON(InputSnapshotJson) = 1),
        CONSTRAINT CK_tblAssessmentVersions_ProjectionSnapshotJson
            CHECK (ISJSON(ProjectionSnapshotJson) = 1)
    );
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.tblAssessmentVersions')
      AND name = N'IX_tblAssessmentVersions_Tenant_Assessment_Version'
)
BEGIN
    CREATE INDEX IX_tblAssessmentVersions_Tenant_Assessment_Version
        ON dbo.tblAssessmentVersions (TenantId, AssessmentId, VersionNumber DESC)
        INCLUDE (VersionName, CaptureType, CreatedDate, CreatedBy);
END;

COMMIT TRANSACTION;
GO
