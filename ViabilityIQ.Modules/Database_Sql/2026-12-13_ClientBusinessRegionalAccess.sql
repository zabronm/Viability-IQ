SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    IF COL_LENGTH('dbo.tblClient', 'CreatedBranchId') IS NULL
        ALTER TABLE dbo.tblClient ADD CreatedBranchId bigint NULL;

    IF COL_LENGTH('dbo.tblBusiness', 'CreatedBranchId') IS NULL
        ALTER TABLE dbo.tblBusiness ADD CreatedBranchId bigint NULL;

    -- Defer compilation until after the conditional column additions above.
    EXEC sys.sp_executesql N'
        UPDATE client
        SET CreatedBranchId = membership.DefaultBranchId
        FROM dbo.tblClient client
        CROSS APPLY
        (
            SELECT TOP (1) member.DefaultBranchId
            FROM dbo.tblTenantMembership member
            INNER JOIN dbo.tblBranch branch
                ON branch.BranchId = member.DefaultBranchId
               AND branch.TenantId = member.TenantId
               AND branch.Active = 1
            WHERE member.TenantId = client.TenantId
              AND member.UserId = client.CreatedBy
              AND member.Active = 1
              AND member.MembershipStatus = ''Active''
              AND member.DefaultBranchId IS NOT NULL
            ORDER BY member.TenantMembershipId
        ) membership
        WHERE client.CreatedBranchId IS NULL
          AND client.TenantId IS NOT NULL;';

    EXEC sys.sp_executesql N'
        UPDATE business
        SET CreatedBranchId = membership.DefaultBranchId
        FROM dbo.tblBusiness business
        CROSS APPLY
        (
            SELECT TOP (1) member.DefaultBranchId
            FROM dbo.tblTenantMembership member
            INNER JOIN dbo.tblBranch branch
                ON branch.BranchId = member.DefaultBranchId
               AND branch.TenantId = member.TenantId
               AND branch.Active = 1
            WHERE member.TenantId = business.TenantId
              AND member.UserId = business.CreatedBy
              AND member.Active = 1
              AND member.MembershipStatus = ''Active''
              AND member.DefaultBranchId IS NOT NULL
            ORDER BY member.TenantMembershipId
        ) membership
        WHERE business.CreatedBranchId IS NULL
          AND business.TenantId IS NOT NULL;';

    IF NOT EXISTS
    (
        SELECT 1
        FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.tblClient')
          AND name = 'IX_tblClient_Tenant_CreatedBranch'
    )
    BEGIN
        EXEC sys.sp_executesql N'
            CREATE INDEX IX_tblClient_Tenant_CreatedBranch
                ON dbo.tblClient (TenantId, CreatedBranchId)
                INCLUDE (CreatedBy, ClientId);';
    END;

    IF NOT EXISTS
    (
        SELECT 1
        FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.tblBusiness')
          AND name = 'IX_tblBusiness_Tenant_CreatedBranch'
    )
    BEGIN
        EXEC sys.sp_executesql N'
            CREATE INDEX IX_tblBusiness_Tenant_CreatedBranch
                ON dbo.tblBusiness (TenantId, CreatedBranchId)
                INCLUDE (CreatedBy, BusinessId);';
    END;

    UPDATE roleRecord
    SET RoleName = 'Regional Manager',
        Description = 'Views client and business records across sites in the assigned region and manages regional assessments.',
        IsProtected = 1,
        Active = 1
    FROM dbo.tblTenantRole roleRecord
    WHERE roleRecord.RoleCode = 'REGIONAL_MANAGER';

    INSERT INTO dbo.tblTenantRole
        (TenantId, RoleCode, RoleName, Description, IsProtected, Active, CreatedDate)
    SELECT
        tenant.TenantId,
        'REGIONAL_MANAGER',
        'Regional Manager',
        'Views client and business records across sites in the assigned region and manages regional assessments.',
        1,
        1,
        SYSUTCDATETIME()
    FROM dbo.tblTenant tenant
    WHERE NOT EXISTS
    (
        SELECT 1
        FROM dbo.tblTenantRole roleRecord
        WHERE roleRecord.TenantId = tenant.TenantId
          AND roleRecord.RoleCode = 'REGIONAL_MANAGER'
    );

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
        ROLLBACK TRANSACTION;

    THROW;
END CATCH;
