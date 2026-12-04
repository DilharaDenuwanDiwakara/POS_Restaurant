/*
    Safely removes a variant that the user deleted while editing a menu item.

    Transactional history must keep its variant row so historical sales, orders,
    and internal issues remain meaningful. Configuration references are also
    blocked instead of being silently orphaned.
*/
CREATE OR ALTER PROCEDURE [Restaurant].[uspDeleteMenuItemVariant]
    @MenuItemId INT,
    @VariantId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS
    (
        SELECT 1
        FROM [Restaurant].[Variant] WITH (UPDLOCK, HOLDLOCK)
        WHERE [Id] = @VariantId
          AND [MenuItemId] = @MenuItemId
    )
    BEGIN
        THROW 51001, 'The variant does not exist or does not belong to this menu item.', 1;
    END;

    IF EXISTS (SELECT 1 FROM [Sales].[SalesLine] WITH (HOLDLOCK) WHERE [ProductId] = @VariantId)
    BEGIN
        THROW 51002, 'Cannot remove this variant because it has been used in a completed sale. Deactivate the menu item instead.', 1;
    END;

    IF EXISTS (SELECT 1 FROM [Restaurant].[OrderItem] WITH (HOLDLOCK) WHERE [VariantId] = @VariantId)
    BEGIN
        THROW 51003, 'Cannot remove this variant because it has been used in a restaurant order. Deactivate the menu item instead.', 1;
    END;

    IF EXISTS (SELECT 1 FROM [Inventory].[InternalIssueLine] WITH (HOLDLOCK) WHERE [VariantId] = @VariantId)
    BEGIN
        THROW 51004, 'Cannot remove this variant because it has been used in an internal issue. Deactivate the menu item instead.', 1;
    END;

    IF EXISTS (SELECT 1 FROM [Sales].[BankPromoExcludedVariant] WITH (HOLDLOCK) WHERE [VariantId] = @VariantId)
    BEGIN
        THROW 51005, 'Cannot remove this variant because it is referenced by a bank promotion. Remove that promotion reference first.', 1;
    END;

    IF EXISTS (SELECT 1 FROM [Sales].[DiscountExcludedProduct] WITH (HOLDLOCK) WHERE [ProductId] = @VariantId)
    BEGIN
        THROW 51006, 'Cannot remove this variant because it is referenced by a discount. Remove that discount reference first.', 1;
    END;

    IF EXISTS
    (
        SELECT 1
        FROM [Sales].[PromotionRule] WITH (HOLDLOCK)
        WHERE [BuyProductId] = @VariantId
           OR [GetProductId] = @VariantId
    )
    BEGIN
        THROW 51007, 'Cannot remove this variant because it is referenced by a promotion rule. Remove that promotion reference first.', 1;
    END;

    -- Recipes are configuration owned by the variant, so they can be removed
    -- together when there is no transactional or promotional usage.
    DELETE FROM [Inventory].[Recipe]
    WHERE [VariantId] = @VariantId;

    DELETE FROM [Restaurant].[Variant]
    WHERE [Id] = @VariantId
      AND [MenuItemId] = @MenuItemId;

    IF @@ROWCOUNT <> 1
    BEGIN
        THROW 51008, 'The variant changed while the menu item was being updated. Reload the item and try again.', 1;
    END;
END;
GO
