/*
    Adds Weight and PackSize to the product create/update contract and to every
    product query mapped by ProductRepository.MapProduct.

    Existing table contract:
      Inventory.Product.Weight   decimal(18,3) NOT NULL
      Inventory.Product.PackSize nvarchar(50)  NULL
*/

CREATE OR ALTER PROCEDURE [Inventory].[uspInsertProduct]
    @CategoryId INT,
    @ItemTypeId INT,
    @Barcode NVARCHAR(50) = NULL,
    @ProductName NVARCHAR(100),
    @UnitMeasureId INT,
    @ReorderPoint DECIMAL(18,3),
    @MaxStockQuantity DECIMAL(18,3),
    @AdditionalStockQuantity DECIMAL(18,3),
    @WastagePercentage DECIMAL(5,2),
    @Weight DECIMAL(18,3),
    @PackSize NVARCHAR(50) = NULL,
    @IsPurchasable BIT,
    @TrackExpiry BIT,
    @IsTaxApplicable BIT,
    @IsActive BIT = 1,
    @CreatedBy INT,
    @ProductId INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;

    BEGIN TRY
        BEGIN TRANSACTION;

        IF EXISTS (SELECT 1 FROM [Inventory].[Product] WHERE [Name] = @ProductName)
        BEGIN
            RAISERROR('Cannot insert duplicate data. Product name already exists.', 16, 1);
        END;

        IF @Weight < 0
            THROW 51021, 'Weight cannot be negative.', 1;

        DECLARE @ProductCode NVARCHAR(25);
        DECLARE @NextProductCode INT = NEXT VALUE FOR [Inventory].[Seq_ProductCode];
        SET @ProductCode = RIGHT('0000' + CAST(@NextProductCode AS NVARCHAR(5)), 5);

        INSERT INTO [Inventory].[Product]
        (
            [CategoryId], [ItemTypeId], [IsPurchasable], [Code], [Barcode],
            [Name], [UnitMeasureId], [ReorderPoint], [MaxStockQuantity],
            [AdditionalStockQuantity], [WastagePercentage], [Weight], [PackSize],
            [TrackExpiry], [IsTaxApplicable], [IsActive], [CreatedBy]
        )
        VALUES
        (
            @CategoryId, @ItemTypeId, @IsPurchasable, @ProductCode, @Barcode,
            @ProductName, @UnitMeasureId, @ReorderPoint, @MaxStockQuantity,
            @AdditionalStockQuantity, @WastagePercentage, @Weight,
            NULLIF(LTRIM(RTRIM(@PackSize)), ''), @TrackExpiry,
            @IsTaxApplicable, @IsActive, @CreatedBy
        );

        SET @ProductId = CONVERT(INT, SCOPE_IDENTITY());
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;

        DECLARE @ErrorNumber INT = ERROR_NUMBER();
        DECLARE @ErrorProcedure NVARCHAR(128) = ERROR_PROCEDURE();
        DECLARE @ErrorLine INT = ERROR_LINE();
        DECLARE @ErrorMessage NVARCHAR(MAX) = ERROR_MESSAGE();
        EXEC [Logging].[uspLogError]
            @ErrorNumber, @ErrorProcedure, @ErrorLine, @ErrorMessage;
        THROW;
    END CATCH;
END;
GO

CREATE OR ALTER PROCEDURE [Inventory].[uspUpdateProduct]
    @ProductId INT,
    @CategoryId INT,
    @ItemTypeId INT,
    @Barcode NVARCHAR(50) = NULL,
    @ProductName NVARCHAR(100),
    @UnitMeasureId INT,
    @ReorderPoint DECIMAL(18,3),
    @MaxStockQuantity DECIMAL(18,3),
    @AdditionalStockQuantity DECIMAL(18,3),
    @WastagePercentage DECIMAL(5,2),
    @Weight DECIMAL(18,3),
    @PackSize NVARCHAR(50) = NULL,
    @IsPurchasable BIT,
    @IsActive BIT,
    @TrackExpiry BIT,
    @IsTaxApplicable BIT,
    @UpdatedBy INT
AS
BEGIN
    SET NOCOUNT ON;

    BEGIN TRY
        IF EXISTS
        (
            SELECT 1
            FROM [Inventory].[Product]
            WHERE [Name] = @ProductName
              AND [Id] <> @ProductId
        )
        BEGIN
            RAISERROR('Cannot update data. Another product with this name already exists.', 16, 1);
        END;

        IF @Weight < 0
            THROW 51021, 'Weight cannot be negative.', 1;

        UPDATE [Inventory].[Product]
        SET [CategoryId] = @CategoryId,
            [ItemTypeId] = @ItemTypeId,
            [IsPurchasable] = @IsPurchasable,
            [Barcode] = @Barcode,
            [Name] = @ProductName,
            [UnitMeasureId] = @UnitMeasureId,
            [ReorderPoint] = @ReorderPoint,
            [MaxStockQuantity] = @MaxStockQuantity,
            [AdditionalStockQuantity] = @AdditionalStockQuantity,
            [WastagePercentage] = @WastagePercentage,
            [Weight] = @Weight,
            [PackSize] = NULLIF(LTRIM(RTRIM(@PackSize)), ''),
            [IsActive] = @IsActive,
            [TrackExpiry] = @TrackExpiry,
            [IsTaxApplicable] = @IsTaxApplicable,
            [UpdatedBy] = @UpdatedBy,
            [UpdatedDate] = GETDATE()
        WHERE [Id] = @ProductId;

        IF @@ROWCOUNT <> 1
            THROW 51020, 'The product no longer exists. Refresh the product list and try again.', 1;
    END TRY
    BEGIN CATCH
        DECLARE @ErrorNumber INT = ERROR_NUMBER();
        DECLARE @ErrorProcedure NVARCHAR(128) = ERROR_PROCEDURE();
        DECLARE @ErrorLine INT = ERROR_LINE();
        DECLARE @ErrorMessage NVARCHAR(MAX) = ERROR_MESSAGE();
        EXEC [Logging].[uspLogError]
            @ErrorNumber, @ErrorProcedure, @ErrorLine, @ErrorMessage;
        THROW;
    END CATCH;
END;
GO

CREATE OR ALTER PROCEDURE [Inventory].[uspGetAllProducts]
    @IncludeInactive BIT = 0
AS
BEGIN
    SET NOCOUNT ON;

    SELECT p.[Id], p.[Code], p.[Barcode], p.[Name],
           p.[ItemTypeId], it.[TypeName] AS [ItemTypeName], p.[IsPurchasable],
           p.[UnitMeasureId], um.[Name] AS [UnitMeasureName], um.[Code] AS [UnitMeasureCode],
           p.[CategoryId], c.[Name] AS [CategoryName], p.[StandardCost],
           p.[ReorderPoint], p.[MaxStockQuantity], p.[AdditionalStockQuantity],
           p.[WastagePercentage], p.[Weight], p.[PackSize], p.[TrackExpiry],
           p.[IsTaxApplicable], p.[IsActive],
           ISNULL(stock.[AvailableQuantity], 0) AS [AvailableQuantity]
    FROM [Inventory].[Product] p
    INNER JOIN [Inventory].[UnitMeasure] um ON um.[Id] = p.[UnitMeasureId]
    LEFT JOIN [Inventory].[Category] c ON c.[Id] = p.[CategoryId]
    LEFT JOIN [Inventory].[ItemType] it ON it.[Id] = p.[ItemTypeId]
    OUTER APPLY
    (
        SELECT SUM(st.[Quantity]) AS [AvailableQuantity]
        FROM [Inventory].[StockTransaction] st
        WHERE st.[ProductId] = p.[Id]
    ) stock
    WHERE @IncludeInactive = 1 OR p.[IsActive] = 1
    ORDER BY p.[Name];
END;
GO

CREATE OR ALTER PROCEDURE [Inventory].[uspSearchProduct]
    @SearchTerm NVARCHAR(100) = NULL
AS
BEGIN
    SET NOCOUNT ON;

    SELECT p.[Id], p.[Code], p.[Barcode], p.[Name],
           p.[ItemTypeId], it.[TypeName] AS [ItemTypeName], p.[IsPurchasable],
           p.[UnitMeasureId], um.[Name] AS [UnitMeasureName], um.[Code] AS [UnitMeasureCode],
           p.[CategoryId], c.[Name] AS [CategoryName], p.[StandardCost],
           p.[ReorderPoint], p.[MaxStockQuantity], p.[AdditionalStockQuantity],
           p.[WastagePercentage], p.[Weight], p.[PackSize], p.[TrackExpiry],
           p.[IsTaxApplicable], p.[IsActive],
           ISNULL(stock.[AvailableQuantity], 0) AS [AvailableQuantity]
    FROM [Inventory].[Product] p
    INNER JOIN [Inventory].[UnitMeasure] um ON um.[Id] = p.[UnitMeasureId]
    LEFT JOIN [Inventory].[Category] c ON c.[Id] = p.[CategoryId]
    LEFT JOIN [Inventory].[ItemType] it ON it.[Id] = p.[ItemTypeId]
    OUTER APPLY
    (
        SELECT SUM(st.[Quantity]) AS [AvailableQuantity]
        FROM [Inventory].[StockTransaction] st
        WHERE st.[ProductId] = p.[Id]
    ) stock
    WHERE @SearchTerm IS NULL
       OR @SearchTerm = ''
       OR p.[Barcode] = @SearchTerm
       OR p.[Code] = @SearchTerm
       OR p.[Name] LIKE '%' + @SearchTerm + '%'
    ORDER BY p.[Name];
END;
GO

CREATE OR ALTER PROCEDURE [Inventory].[uspGetProductsByBranch]
    @BranchId INT
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @HasCategoryMappings BIT = CASE WHEN EXISTS
    (
        SELECT 1 FROM [Inventory].[BranchCategoryMapping] WHERE [BranchId] = @BranchId
    ) THEN 1 ELSE 0 END;

    ;WITH BranchMappings AS
    (
        SELECT DISTINCT [CategoryId]
        FROM [Inventory].[BranchCategoryMapping]
        WHERE [BranchId] = @BranchId
    ),
    ProductStock AS
    (
        SELECT [ProductId], SUM(ISNULL([AvailableQuantity], 0)) AS [AvailableQuantity]
        FROM [Inventory].[LocationStock]
        GROUP BY [ProductId]
    )
    SELECT p.[Id], p.[Code], p.[Barcode], p.[Name], p.[UnitMeasureId],
           um.[Name] AS [UnitMeasureName], um.[Code] AS [UnitMeasureCode],
           p.[ItemTypeId], it.[TypeName] AS [ItemTypeName], c.[Name] AS [CategoryName],
           ISNULL(p.[StandardCost], 0) AS [StandardCost],
           ISNULL(ps.[AvailableQuantity], 0) AS [AvailableQuantity],
           ISNULL(p.[ReorderPoint], 0) AS [ReorderPoint],
           ISNULL(p.[MaxStockQuantity], 0) AS [MaxStockQuantity],
           ISNULL(p.[AdditionalStockQuantity], 0) AS [AdditionalStockQuantity],
           ISNULL(p.[WastagePercentage], 0) AS [WastagePercentage],
           ISNULL(p.[Weight], 0) AS [Weight], p.[PackSize], p.[CategoryId],
           p.[IsPurchasable], p.[IsActive], p.[TrackExpiry], p.[IsTaxApplicable]
    FROM [Inventory].[Product] p
    INNER JOIN [Inventory].[Category] c ON c.[Id] = p.[CategoryId]
    INNER JOIN [Inventory].[UnitMeasure] um ON um.[Id] = p.[UnitMeasureId]
    LEFT JOIN [Inventory].[ItemType] it ON it.[Id] = p.[ItemTypeId]
    LEFT JOIN ProductStock ps ON ps.[ProductId] = p.[Id]
    LEFT JOIN BranchMappings bcm ON bcm.[CategoryId] = p.[CategoryId]
    WHERE p.[IsActive] = 1
      AND (@HasCategoryMappings = 0 OR bcm.[CategoryId] IS NOT NULL)
    ORDER BY p.[Name], p.[Code];
END;
GO

CREATE OR ALTER PROCEDURE [Inventory].[uspSearchProductWithFilter]
    @LocationId INT,
    @SearchTerm NVARCHAR(100) = NULL,
    @CategoryId INT = NULL,
    @ItemTypeId INT = NULL
AS
BEGIN
    SET NOCOUNT ON;

    ;WITH CategoryHierarchy AS
    (
        SELECT [Id] FROM [Inventory].[Category] WHERE [Id] = @CategoryId
        UNION ALL
        SELECT c.[Id]
        FROM [Inventory].[Category] c
        INNER JOIN CategoryHierarchy parent ON c.[ParentCategoryId] = parent.[Id]
    )
    SELECT p.[Id], p.[Code], p.[Barcode], p.[Name],
           p.[ItemTypeId], it.[TypeName] AS [ItemTypeName], p.[IsPurchasable],
           p.[UnitMeasureId], um.[Name] AS [UnitMeasureName], um.[Code] AS [UnitMeasureCode],
           p.[CategoryId], c.[Name] AS [CategoryName], p.[StandardCost],
           p.[ReorderPoint], p.[MaxStockQuantity], p.[AdditionalStockQuantity],
           p.[WastagePercentage], p.[Weight], p.[PackSize], p.[TrackExpiry],
           p.[IsTaxApplicable], p.[IsActive],
           ISNULL(stock.[AvailableQuantity], 0) AS [AvailableQuantity]
    FROM [Inventory].[Product] p
    LEFT JOIN [Inventory].[Category] c ON c.[Id] = p.[CategoryId]
    INNER JOIN [Inventory].[UnitMeasure] um ON um.[Id] = p.[UnitMeasureId]
    LEFT JOIN [Inventory].[ItemType] it ON it.[Id] = p.[ItemTypeId]
    OUTER APPLY
    (
        SELECT SUM(ls.[AvailableQuantity]) AS [AvailableQuantity]
        FROM [Inventory].[LocationStock] ls
        WHERE ls.[ProductId] = p.[Id]
          AND ls.[LocationId] = @LocationId
    ) stock
    WHERE (@CategoryId IS NULL OR p.[CategoryId] IN (SELECT [Id] FROM CategoryHierarchy))
      AND (@ItemTypeId IS NULL OR p.[ItemTypeId] = @ItemTypeId)
      AND
      (
          @SearchTerm IS NULL OR @SearchTerm = ''
          OR p.[Name] LIKE '%' + @SearchTerm + '%'
          OR p.[Code] LIKE '%' + @SearchTerm + '%'
          OR p.[Barcode] LIKE '%' + @SearchTerm + '%'
      )
    ORDER BY p.[Name]
    OPTION (RECOMPILE);
END;
GO
