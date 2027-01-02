namespace PointOfSale.Core.Models.Security
{
    /// <summary>Permission keys of the report screens, as stored in [Auth].[Permission].</summary>
    public static class ReportPermissions
    {
        public const string NavInventory = "NAV_REPORT_INVENTORY";
        public const string NavSales = "NAV_REPORT_SALES";
        public const string NavRestaurant = "NAV_REPORT_RESTAURANT";

        public const string InventoryView = "REPORT_INVENTORY_VIEW";
        public const string SalesView = "REPORT_SALES_VIEW";
        public const string RestaurantView = "REPORT_RESTAURANT_VIEW";

        public const string InventoryCurrentStock = "REPORT_INVENTORY_CURRENT_STOCK";
        public const string InventoryReorderLevel = "REPORT_INVENTORY_REORDER_LEVEL";
        public const string InventoryExpiry = "REPORT_INVENTORY_EXPIRY";
        public const string InventoryStockLedger = "REPORT_INVENTORY_STOCK_LEDGER";

        public const string SalesSummary = "REPORT_SALES_SUMMARY";
        public const string SalesDetail = "REPORT_SALES_DETAIL";
        public const string SalesPaymentMode = "REPORT_SALES_PAYMENT_MODE";
        public const string SalesReturnDetail = "REPORT_SALES_RETURN_DETAIL";
    }
}
