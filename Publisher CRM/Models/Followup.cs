using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Publisher_CRM.Models
{
    [Table("Followups")]
    public class Followup
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [StringLength(100)]
        public string ModuleName { get; set; } = string.Empty;

        public int? LeadId { get; set; }

        public int? SalesCallId { get; set; }

        public int? OrderManageId { get; set; }

        public int? PaymentId { get; set; }

        public DateTime? FollowUpDate { get; set; }

        [StringLength(4000)]
        public string? Remark { get; set; }

        [StringLength(150)]
        public string? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }
}