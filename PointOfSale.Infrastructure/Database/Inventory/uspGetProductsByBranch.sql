CREATE OR ALTER PROCEDURE [Inventory].[uspGetProductsByBranch]
    @BranchId INT
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @HasCategoryMappings BIT =
        CASE WHEN EXISTS
        (
            SELECT 1
            FROM [Inventory].[BranchCategoryMapping]
            WHERE [BranchId] = @BranchId
        ) THEN 1 ELSE 0 END;

    ;WITH BranchMappings AS
    (
        SELECT DISTINCT [CategoryId]
        FROM [Inventory].[BranchCategoryMapping]
        WHERE [BranchId] = @BranchId
    ),
    ProductStock AS
    (
        SELECT
            [ProductId],
            SUM(ISNULL([AvailableQuantity], 0)) AS [AvailableQuantity]
        FROM [Inventory].[LocationStock]
        GROUP BY [ProductId]
    )
    SELECT
        p.[Id],
        p.[Code],
        p.[Barcode],
        p.[Name],
        p.[UnitMeasureId],
        um.[Name] AS [UnitMeasureName],
        um.[Code] AS [UnitMeasureCode],
        p.[ItemTypeId],
        it.[TypeName] AS [ItemTypeName],
        c.[Name] AS [CategoryName],
        ISNULL(p.[StandardCost], 0) AS [StandardCost],
        ISNULL(ps.[AvailableQuantity], 0) AS [AvailableQuantity],
        ISNULL(p.[ReorderPoint], 0) AS [ReorderPoint],
        ISNULL(p.[MaxStockQuantity], 0) AS [MaxStockQuantity],
        ISNULL(p.[AdditionalStockQuantity], 0) AS [AdditionalStockQuantity],
        ISNULL(p.[WastagePercentage], 0) AS [WastagePercentage],
        ISNULL(p.[Weight], 0) AS [Weight],
        p.[PackSize],
        p.[CategoryId],
        p.[IsPurchasable],
        p.[IsActive],
        p.[TrackExpiry],
        p.[IsTaxApplicable]
    FROM [Inventory].[Product] p
    INNER JOIN [Inventory].[Category] c
        ON c.[Id] = p.[CategoryId]
    INNER JOIN [Inventory].[UnitMeasure] um
        ON um.[Id] = p.[UnitMeasureId]
    LEFT JOIN [Inventory].[ItemType] it
        ON it.[Id] = p.[ItemTypeId]
    LEFT JOIN ProductStock ps
        ON ps.[ProductId] = p.[Id]
    LEFT JOIN BranchMappings bcm
        ON bcm.[CategoryId] = p.[CategoryId]
    WHERE p.[IsActive] = 1
      AND
      (
          @HasCategoryMappings = 0
          OR bcm.[CategoryId] IS NOT NULL
      )
    ORDER BY p.[Name], p.[Code];
END;
GO
