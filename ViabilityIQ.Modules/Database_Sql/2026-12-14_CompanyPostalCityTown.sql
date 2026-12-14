SET XACT_ABORT ON;

IF OBJECT_ID('dbo.tblCompany', 'U') IS NULL
    THROW 50022, 'dbo.tblCompany does not exist.', 1;

IF COL_LENGTH('dbo.tblCompany', 'Postal_CityTown') IS NULL
    ALTER TABLE dbo.tblCompany ADD Postal_CityTown nvarchar(200) NULL;
