SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @CategoryTable sysname =
        CASE
            WHEN OBJECT_ID(N'dbo.tblAssetCategory', N'U') IS NOT NULL THEN N'tblAssetCategory'
            WHEN OBJECT_ID(N'dbo.tblAssetCategories', N'U') IS NOT NULL THEN N'tblAssetCategories'
            WHEN OBJECT_ID(N'dbo.AssetCategory', N'U') IS NOT NULL THEN N'AssetCategory'
        END;
    DECLARE @AssetTable sysname =
        CASE
            WHEN OBJECT_ID(N'dbo.tblAssessmentAssets', N'U') IS NOT NULL THEN N'tblAssessmentAssets'
            WHEN OBJECT_ID(N'dbo.AssessmentAsset', N'U') IS NOT NULL THEN N'AssessmentAsset'
        END;
    DECLARE @TypeTable sysname =
        CASE
            WHEN OBJECT_ID(N'dbo.tblAssetType', N'U') IS NOT NULL THEN N'tblAssetType'
            WHEN OBJECT_ID(N'dbo.tblAssetTypes', N'U') IS NOT NULL THEN N'tblAssetTypes'
            WHEN OBJECT_ID(N'dbo.AssetType', N'U') IS NOT NULL THEN N'AssetType'
            WHEN OBJECT_ID(N'dbo.AssetTypes', N'U') IS NOT NULL THEN N'AssetTypes'
        END;

    IF @CategoryTable IS NULL
        THROW 51000, 'Asset category table was not found; no changes were applied.', 1;

    DECLARE @sql nvarchar(max);
    DECLARE @CategoryObjectName nvarchar(260) = N'dbo.' + @CategoryTable;
    DECLARE @CategoryQuoted nvarchar(260) = N'[dbo].' + QUOTENAME(@CategoryTable);

    SET @sql = N'
        IF COL_LENGTH(N''' + @CategoryObjectName + N''', N''DefaultDepreciationRate'') IS NULL
            ALTER TABLE ' + @CategoryQuoted + N'
                ADD [DefaultDepreciationRate] DECIMAL(5,2) NOT NULL
                    CONSTRAINT ' + QUOTENAME(N'DF_' + @CategoryTable + N'_DefaultDepreciationRate') + N' DEFAULT (0);
        IF COL_LENGTH(N''' + @CategoryObjectName + N''', N''DefaultUsefulLifeYears'') IS NULL
            ALTER TABLE ' + @CategoryQuoted + N' ADD [DefaultUsefulLifeYears] INT NULL;
        IF COL_LENGTH(N''' + @CategoryObjectName + N''', N''IsDepreciable'') IS NULL
            ALTER TABLE ' + @CategoryQuoted + N'
                ADD [IsDepreciable] BIT NOT NULL
                    CONSTRAINT ' + QUOTENAME(N'DF_' + @CategoryTable + N'_IsDepreciable') + N' DEFAULT (1);';
    EXEC sys.sp_executesql @sql;

    IF @AssetTable IS NOT NULL
       AND COL_LENGTH(N'dbo.' + @AssetTable, N'AssetTypeId') IS NOT NULL
       AND COL_LENGTH(N'dbo.' + @AssetTable, N'AssetCategoryId') IS NULL
    BEGIN
        SET @sql = N'ALTER TABLE [dbo].' + QUOTENAME(@AssetTable) + N' ADD [AssetCategoryId] BIGINT NULL;';
        EXEC sys.sp_executesql @sql;
    END;

    IF @AssetTable IS NOT NULL
       AND @TypeTable IS NOT NULL
       AND COL_LENGTH(N'dbo.' + @AssetTable, N'AssetTypeId') IS NOT NULL
       AND COL_LENGTH(N'dbo.' + @AssetTable, N'AssetCategoryId') IS NOT NULL
       AND COL_LENGTH(N'dbo.' + @TypeTable, N'AssetCategoryId') IS NOT NULL
    BEGIN
        SET @sql = N'
            UPDATE asset
            SET [AssetCategoryId] = assetType.[AssetCategoryId]
            FROM [dbo].' + QUOTENAME(@AssetTable) + N' asset
            INNER JOIN [dbo].' + QUOTENAME(@TypeTable) + N' assetType
                ON assetType.[AssetTypeId] = asset.[AssetTypeId]
            WHERE asset.[AssetCategoryId] IS NULL;';
        EXEC sys.sp_executesql @sql;

        IF COL_LENGTH(N'dbo.' + @TypeTable, N'DefaultDepreciationRate') IS NOT NULL
           AND COL_LENGTH(N'dbo.' + @TypeTable, N'DefaultUsefulLifeYears') IS NOT NULL
           AND COL_LENGTH(N'dbo.' + @TypeTable, N'IsDepreciable') IS NOT NULL
        BEGIN
            SET @sql = N'
                ;WITH CategoryDefaults AS
                (
                    SELECT
                        [AssetCategoryId],
                        CONVERT(DECIMAL(5,2), AVG(CONVERT(DECIMAL(10,4), ISNULL([DefaultDepreciationRate], 0)))) AS [DefaultDepreciationRate],
                        CONVERT(INT, ROUND(AVG(CONVERT(DECIMAL(10,2), [DefaultUsefulLifeYears])), 0)) AS [DefaultUsefulLifeYears],
                        CONVERT(BIT, CASE
                            WHEN SUM(CASE WHEN [IsDepreciable] = 1 THEN 1 ELSE 0 END) * 2 >= COUNT(*) THEN 1
                            ELSE 0
                        END) AS [IsDepreciable]
                    FROM [dbo].' + QUOTENAME(@TypeTable) + N'
                    WHERE [Active] = 1
                    GROUP BY [AssetCategoryId]
                )
                UPDATE category
                SET category.[DefaultDepreciationRate] = defaults.[DefaultDepreciationRate],
                    category.[DefaultUsefulLifeYears] = defaults.[DefaultUsefulLifeYears],
                    category.[IsDepreciable] = defaults.[IsDepreciable]
                FROM ' + @CategoryQuoted + N' category
                INNER JOIN CategoryDefaults defaults
                    ON defaults.[AssetCategoryId] = category.[AssetCategoryId];';
            EXEC sys.sp_executesql @sql;
        END;
    END;

    IF @AssetTable IS NOT NULL
       AND COL_LENGTH(N'dbo.' + @AssetTable, N'AssetTypeId') IS NOT NULL
       AND COL_LENGTH(N'dbo.' + @AssetTable, N'AssetCategoryId') IS NOT NULL
    BEGIN
        DECLARE @UnmappedAssetCount bigint;
        SET @sql = N'
            SELECT @Count = COUNT_BIG(1)
            FROM [dbo].' + QUOTENAME(@AssetTable) + N'
            WHERE [AssetTypeId] IS NOT NULL
              AND [AssetCategoryId] IS NULL;';
        EXEC sys.sp_executesql
            @sql,
            N'@Count bigint OUTPUT',
            @Count = @UnmappedAssetCount OUTPUT;

        IF @UnmappedAssetCount > 0
            THROW 51002, 'Some existing assets have an AssetTypeId that could not be mapped to an asset category.', 1;
    END;

    IF @AssetTable IS NOT NULL
       AND @TypeTable IS NULL
       AND COL_LENGTH(N'dbo.' + @AssetTable, N'AssetTypeId') IS NOT NULL
    BEGIN
        DECLARE @OrphanedAssetCount bigint;
        SET @sql = N'
            SELECT @Count = COUNT_BIG(1)
            FROM [dbo].' + QUOTENAME(@AssetTable) + N'
            WHERE [AssetTypeId] IS NOT NULL;';
        EXEC sys.sp_executesql
            @sql,
            N'@Count bigint OUTPUT',
            @Count = @OrphanedAssetCount OUTPUT;

        IF @OrphanedAssetCount > 0
            THROW 51003, 'Asset type records are missing; resolve existing AssetTypeId values before running this migration.', 1;
    END;

    IF @TypeTable IS NOT NULL
    BEGIN
        DECLARE @TypeObjectId int = OBJECT_ID(N'dbo.' + @TypeTable, N'U');

        IF EXISTS
        (
            SELECT 1
            FROM sys.sql_expression_dependencies dependency
            INNER JOIN sys.objects referencingObject
                ON referencingObject.object_id = dependency.referencing_id
            WHERE dependency.referenced_id = @TypeObjectId
              AND referencingObject.type = N'V'
        )
            THROW 51001, 'Update the asset views to remove Asset Types before running this migration.', 1;

        DECLARE @ConstraintSchema sysname;
        DECLARE @ConstraintTable sysname;
        DECLARE @ConstraintName sysname;
        DECLARE constraint_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT
                SCHEMA_NAME(parentTable.[schema_id]),
                parentTable.[name],
                foreignKey.[name]
            FROM sys.foreign_keys foreignKey
            INNER JOIN sys.tables parentTable
                ON parentTable.object_id = foreignKey.parent_object_id
            WHERE foreignKey.referenced_object_id = @TypeObjectId
               OR
               (
                   @AssetTable IS NOT NULL
                   AND foreignKey.parent_object_id = OBJECT_ID(N'dbo.' + @AssetTable, N'U')
                   AND EXISTS
                   (
                       SELECT 1
                       FROM sys.foreign_key_columns foreignKeyColumn
                       INNER JOIN sys.columns parentColumn
                           ON parentColumn.object_id = foreignKeyColumn.parent_object_id
                          AND parentColumn.column_id = foreignKeyColumn.parent_column_id
                       WHERE foreignKeyColumn.constraint_object_id = foreignKey.object_id
                         AND parentColumn.[name] = N'AssetTypeId'
                   )
               );

        OPEN constraint_cursor;
        FETCH NEXT FROM constraint_cursor
            INTO @ConstraintSchema, @ConstraintTable, @ConstraintName;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @sql = N'ALTER TABLE ' + QUOTENAME(@ConstraintSchema) + N'.' + QUOTENAME(@ConstraintTable)
                + N' DROP CONSTRAINT ' + QUOTENAME(@ConstraintName) + N';';
            EXEC sys.sp_executesql @sql;
            FETCH NEXT FROM constraint_cursor
                INTO @ConstraintSchema, @ConstraintTable, @ConstraintName;
        END;
        CLOSE constraint_cursor;
        DEALLOCATE constraint_cursor;
    END;

    IF @AssetTable IS NOT NULL
       AND COL_LENGTH(N'dbo.' + @AssetTable, N'AssetTypeId') IS NOT NULL
    BEGIN
        DECLARE @IndexName sysname;
        DECLARE index_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT DISTINCT indexObject.[name]
            FROM sys.indexes indexObject
            INNER JOIN sys.index_columns indexColumn
                ON indexColumn.object_id = indexObject.object_id
               AND indexColumn.index_id = indexObject.index_id
            INNER JOIN sys.columns assetColumn
                ON assetColumn.object_id = indexColumn.object_id
               AND assetColumn.column_id = indexColumn.column_id
            WHERE indexObject.object_id = OBJECT_ID(N'dbo.' + @AssetTable, N'U')
              AND indexObject.[name] IS NOT NULL
              AND indexObject.is_primary_key = 0
              AND assetColumn.[name] = N'AssetTypeId';

        OPEN index_cursor;
        FETCH NEXT FROM index_cursor INTO @IndexName;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @sql = N'DROP INDEX ' + QUOTENAME(@IndexName)
                + N' ON [dbo].' + QUOTENAME(@AssetTable) + N';';
            EXEC sys.sp_executesql @sql;
            FETCH NEXT FROM index_cursor INTO @IndexName;
        END;
        CLOSE index_cursor;
        DEALLOCATE index_cursor;

        SET @sql = N'ALTER TABLE [dbo].' + QUOTENAME(@AssetTable) + N' DROP COLUMN [AssetTypeId];';
        EXEC sys.sp_executesql @sql;
    END;

    IF @TypeTable IS NOT NULL
    BEGIN
        SET @sql = N'DROP TABLE [dbo].' + QUOTENAME(@TypeTable) + N';';
        EXEC sys.sp_executesql @sql;
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
