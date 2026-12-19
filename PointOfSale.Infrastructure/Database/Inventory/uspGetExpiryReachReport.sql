CREATE OR ALTER PROCEDURE [Inventory].[uspGetExpiryReachReport]
    @BranchId        INT = NULL,
    @LocationId      INT = NULL,      -- NULL or 0 = All Locations
    @AsOfDate        DATE = NULL,
    @AlertPeriodDays INT = 30
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @EffectiveDate DATE = ISNULL(@AsOfDate, CAST(GETDATE() AS DATE));
    DECLARE @DefaultWindow INT = ISNULL(NULLIF(@AlertPeriodDays, 0), 30);

    ;WITH BatchLocationStock AS
    (
        SELECT
            P.[Id] AS ProductId,
            P.[Code],
            P.[Name] AS [Product],
            PB.[Id] AS BatchId,
            PB.[ExpiryDate],
            PB.[CostPrice] AS UnitCost,
            LS.[LocationId],
            L.[Name] AS [Location],
            LS.[AvailableQuantity],
            @DefaultWindow AS AlertPeriodDays
        FROM [Inventory].[LocationStock] LS
        INNER JOIN [Inventory].[ProductBatch] PB
            ON LS.[BatchId] = PB.[Id]
        INNER JOIN [Inventory].[Product] P
            ON LS.[ProductId] = P.[Id]
        INNER JOIN [Inventory].[Location] L
            ON LS.[LocationId] = L.[Id]
        WHERE PB.[ExpiryDate] IS NOT NULL
          AND LS.[AvailableQuantity] > 0
          AND (@BranchId IS NULL OR @BranchId <= 0 OR L.[BranchId] = @BranchId)
          AND (@LocationId IS NULL OR @LocationId <= 0 OR LS.[LocationId] = @LocationId)
    )
    SELECT
        Code,
        Product,
        ExpiryDate,
        SUM(AvailableQuantity) AS CurrentStock,
        MAX(UnitCost) AS UnitCost,
        CASE
            WHEN @LocationId IS NULL OR @LocationId <= 0 THEN 'ALL LOCATIONS'
            ELSE MAX(Location)
        END AS LocationName,
        DATEDIFF(DAY, @EffectiveDate, ExpiryDate) AS DaysRemaining,
        MAX(AlertPeriodDays) AS AlertPeriodDays
    FROM BatchLocationStock
    WHERE DATEDIFF(DAY, @EffectiveDate, ExpiryDate) <= AlertPeriodDays
    GROUP BY
        ProductId,
        Code,
        Product,
        BatchId,
        ExpiryDate
    ORDER BY
        ExpiryDate ASC,
        Product ASC;
END;
GO
