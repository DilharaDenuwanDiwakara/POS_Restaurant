using System.Collections.Generic;

namespace PointOfSale.UI.ViewModels.Inventory
{
    /// <summary>The only list of stock adjustment reasons, and the format saved in the Reason column.</summary>
    public static class StockAdjustmentReasons
    {
        public const string Other = "Other";
        public const int MaxLength = 200;
        private const string Separator = " - ";

        public static IReadOnlyList<string> All { get; } = new[]
        {
            "Count Variance",
            "Opening Balance Correction",
            "Damage",
            "Expiry",
            "Data Entry Error",
            Other
        };

        public static int MaxRemarkLength(string reason) =>
            MaxLength - (reason?.Length ?? 0) - Separator.Length;

        public static string Combine(string reason, string remark) =>
            string.IsNullOrWhiteSpace(remark) ? reason : reason + Separator + remark.Trim();
    }
}
