using Microsoft.IdentityModel.Tokens;
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Publisher_CRM.Models
{
    [Table("RaiseIssues")]
    public class RaiseIssue
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        [StringLength(100)]
        public string ModuleName { get; set; } = string.Empty;

        // Nullable foreign keys — only the relevant module ID is populated
        public int? CustomerId { get; set; }

        public string? EnquiryId { get; set; }

        public string? OrderId { get; set; }

        public int? SalesCallId { get; set; }

        public int? PaymentManagementId { get; set; }

        // Issue details & audit fields
        [Required]
        [StringLength(200)]
        public string Subject { get; set; } = string.Empty;

      

        public bool IsRaisedByHo { get; set; } = false;

        [Required]
        public string Description { get; set; } = string.Empty;

        [StringLength(50)]
        public string Status { get; set; } = "Open";

        public string? ResolutionRemark { get; set; }

        public string? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public DateTime? UpdatedAt { get; set; }

        /// <summary>
        /// Automatically sets ModuleName based on which module ID is populated.
        /// Call this before saving to the database.
        /// </summary>
        public void SetModuleName()
        {
            if (CustomerId.HasValue)
                ModuleName = "Customer";
            else if (!string.IsNullOrEmpty(EnquiryId))
                ModuleName = "Enquiry";
            else if (!string.IsNullOrEmpty(OrderId))
                ModuleName = "Order";
            else if (SalesCallId.HasValue)
                ModuleName = "SalesCall";
            else if (PaymentManagementId.HasValue)
                ModuleName = "PaymentManagement";
            else
                ModuleName = "General";
        }
    }
}