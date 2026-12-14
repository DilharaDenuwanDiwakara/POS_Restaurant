using System;

namespace PointOfSale.Core.Models.Purchasing
{
    public class SupplierDocument
    {
        public long Id { get; set; }
        public int SupplierId { get; set; }
        public string DocumentName { get; set; }
        /// <summary>The R2 object key (e.g. suppliers/{supplierId}/{guid}_{fileName}).</summary>
        public string DocumentUrl { get; set; }
        public string ObjectKey
        {
            get => DocumentUrl;
            set => DocumentUrl = value;
        }
        public string ContentType { get; set; }
        public long? FileSize { get; set; }
        public string SecureDocumentUrl { get; set; }
        public string LocalFilePath { get; set; }
        public DateTime UploadedDate { get; set; }
        public int UploadedBy { get; set; }
    }
}
