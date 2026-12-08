using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Publisher_CRM.Models
{
    public class SalesCallEnquiryItem
    {
        [Key]
        public int Id { get; set; }

        // Made nullable so items can belong to an Enquiry even without a Sales Call
        [ForeignKey("Salescall")]
        public int? SalesCallId { get; set; }
        public virtual Salescall? Salescall { get; set; }

        // Links this item to LeadViewModel.RecordId (Enquiry)
        [ForeignKey("Lead")]
        public string? EnquiryRecordId { get; set; }
        [JsonIgnore]
        public virtual LeadViewModel? Lead { get; set; }

        public int? SeriesId { get; set; }
        public string? BrandName { get; set; }
        public string? SeriesName { get; set; }
        public string? Title { get; set; }
        public string? Isbn { get; set; }
        public string? Category { get; set; }

        public int Quantity { get; set; } = 1;

        [Column(TypeName = "decimal(18,2)")]
        public decimal TargetPrice { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal OfferedPrice { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal UnitCost { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal CustomPrice { get; set; }

        public string? CoverImageUrl { get; set; }
        public string? Specification { get; set; }
        public string? InternalRemark { get; set; }
        public string? ExternalRemark { get; set; }
        public string? CustomRemark { get; set; }

        [ForeignKey("Order")]
        public string? OrderRecordId { get; set; }
        [JsonIgnore]
        public virtual OrderManagementViewModel? Order { get; set; }

        public string? BcSoNo { get; set; }
        public int? BcLineNo { get; set; }

        public DateTime CreatedTime { get; set; } = DateTime.Now;
    }
}