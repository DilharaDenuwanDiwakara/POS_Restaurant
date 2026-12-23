using System;

namespace PointOfSale.Core.Models.Sales
{
    public class GuideCommission
    {
        public long Id { get; set; }
        public long SalesId { get; set; }
        public int? GuideId { get; set; }
        public string GuideReferenceNote { get; set; }
        public int BranchId { get; set; }
        public decimal CommissionPercent { get; set; }
        public decimal CommissionAmount { get; set; }
        public decimal SettledAmount { get; set; }
        public string Status { get; set; }
        public int CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
