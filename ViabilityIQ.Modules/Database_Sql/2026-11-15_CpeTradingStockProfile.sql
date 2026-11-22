SET XACT_ABORT ON;
GO

IF OBJECT_ID('dbo.tblAssessmentStock', 'U') IS NULL
    THROW 50082, 'dbo.tblAssessmentStock does not exist.', 1;
GO

IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_1') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_1 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_2') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_2 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_3') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_3 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_4') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_4 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_5') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_5 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_6') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_6 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_7') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_7 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_8') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_8 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_9') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_9 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_10') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_10 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_11') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_11 decimal(19, 4) NULL;
IF COL_LENGTH('dbo.tblAssessmentStock', 'ClosingStock_Month_12') IS NULL
    ALTER TABLE dbo.tblAssessmentStock ADD ClosingStock_Month_12 decimal(19, 4) NULL;
GO
