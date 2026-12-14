SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.tblAssessmentExpenses', N'U') IS NULL
    THROW 50110, 'dbo.tblAssessmentExpenses must exist before assessment-specific expense items are installed.', 1;
GO

BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.tblAssessmentExpenses', N'ExpenseItemName') IS NULL
BEGIN
    ALTER TABLE dbo.tblAssessmentExpenses
        ADD ExpenseItemName nvarchar(255) NULL;
END;

IF EXISTS
(
    SELECT 1
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.tblAssessmentExpenses')
      AND name = N'ExpenseItemId'
      AND is_nullable = 0
)
BEGIN
    ALTER TABLE dbo.tblAssessmentExpenses
        ALTER COLUMN ExpenseItemId bigint NULL;
END;

IF OBJECT_ID(N'dbo.tblExpenseItems', N'U') IS NOT NULL
BEGIN
    EXEC sys.sp_executesql N'
        UPDATE assessmentExpense
        SET ExpenseItemName = expenseItem.ExpenseItemName
        FROM dbo.tblAssessmentExpenses assessmentExpense
        INNER JOIN dbo.tblExpenseItems expenseItem
            ON expenseItem.ExpenseItemId = assessmentExpense.ExpenseItemId
        WHERE assessmentExpense.ExpenseItemName IS NULL;';
END;

COMMIT TRANSACTION;
GO
