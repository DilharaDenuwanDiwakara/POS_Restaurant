using System;

namespace PointOfSale.Core.Models.Sales
{
    public class Guide
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Phone { get; set; }
        public string VehicleNumber { get; set; }
        public string BankDetails { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }

        public string DisplayName => string.IsNullOrWhiteSpace(VehicleNumber)
            ? Name
            : $"{Name} - {VehicleNumber}";
    }
}
