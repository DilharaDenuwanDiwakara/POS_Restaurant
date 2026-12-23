SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH(N'Restaurant.Variant', N'IsDiscountExcluded') IS NULL
BEGIN
    ALTER TABLE [Restaurant].[Variant]
        ADD [IsDiscountExcluded] BIT NOT NULL
            CONSTRAINT [DF_Restaurant_Variant_IsDiscountExcluded] DEFAULT (0) WITH VALUES;
END;

-- Dynamic SQL lets the newly-added column be bound after ALTER TABLE in this same batch.
EXEC(N'
UPDATE v
SET v.IsDiscountExcluded = 1
FROM [Restaurant].[Variant] v
WHERE ISNULL(v.IsDiscountExcluded, 0) = 0
  AND
  (
      EXISTS (SELECT 1 FROM [Sales].[DiscountExcludedProduct] dep WHERE dep.ProductId = v.Id)
      OR EXISTS (SELECT 1 FROM [Sales].[BankPromoExcludedVariant] bpev WHERE bpev.VariantId = v.Id)
  );');

COMMIT TRANSACTION;

-- Compatibility bridge for older code paths that still write the legacy mapping tables.
-- Current calculation and read paths use Restaurant.Variant.IsDiscountExcluded.
EXEC(N'
CREATE OR ALTER TRIGGER [Sales].[trgDiscountExcludedProduct_SyncVariantFlag]
ON [Sales].[DiscountExcludedProduct]
AFTER INSERT, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    ;WITH Changed AS
    (
        SELECT ProductId AS VariantId FROM inserted
        UNION
        SELECT ProductId FROM deleted
    )
    UPDATE v
    SET IsDiscountExcluded = CASE WHEN
        EXISTS (SELECT 1 FROM [Sales].[DiscountExcludedProduct] d WHERE d.ProductId=v.Id)
        OR EXISTS (SELECT 1 FROM [Sales].[BankPromoExcludedVariant] b WHERE b.VariantId=v.Id)
        THEN 1 ELSE 0 END
    FROM [Restaurant].[Variant] v
    INNER JOIN Changed c ON c.VariantId=v.Id;
END;');

EXEC(N'
CREATE OR ALTER TRIGGER [Sales].[trgBankPromoExcludedVariant_SyncVariantFlag]
ON [Sales].[BankPromoExcludedVariant]
AFTER INSERT, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    ;WITH Changed AS
    (
        SELECT VariantId FROM inserted
        UNION
        SELECT VariantId FROM deleted
    )
    UPDATE v
    SET IsDiscountExcluded = CASE WHEN
        EXISTS (SELECT 1 FROM [Sales].[DiscountExcludedProduct] d WHERE d.ProductId=v.Id)
        OR EXISTS (SELECT 1 FROM [Sales].[BankPromoExcludedVariant] b WHERE b.VariantId=v.Id)
        THEN 1 ELSE 0 END
    FROM [Restaurant].[Variant] v
    INNER JOIN Changed c ON c.VariantId=v.Id;
END;');

