using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Publisher_CRM.Models
{
    public class LeadViewModel
    {
        [Key]
        public string RecordId { get; set; } = Guid.NewGuid().ToString();

        [Display(Name = "Enquiry ID")]
        public string? EnquiryId { get; set; }

        [Display(Name = "Sales Call ID")]
        public int? SalesCallId { get; set; }

        public string? PreviousStage { get; set; }

        [Required(ErrorMessage = "Customer is mandatory for an Enquiry.")]
        [Display(Name = "Customer Name")]
        public string? AccountNameId { get; set; }

        [Display(Name = "Contact Name")]
        public string? ContactNameId { get; set; }

        [Display(Name = "Enquiry Type")]
        public string? EnquiryType { get; set; }

        // Keep nullable & optional at DB level (no [Required])
        public string? Remarks { get; set; }

        [NotMapped]
        public string? InitialRemark { get; set; }

        [Display(Name = "Enquiry Date")]
        [DataType(DataType.Date)]
        public DateTime? EnquiryDate { get; set; } = DateTime.Today;

        [Display(Name = "Deadline")]
        [DataType(DataType.Date)]
        public DateTime? Deadline { get; set; }

        [Display(Name = "Source")]
        public string? Source { get; set; } // "Event" or "Sales Call"

        [Display(Name = "Event")]
        public string? EventName { get; set; }

        [Display(Name = "Followup Date")]
        [DataType(DataType.Date)]
        public DateTime? FollowupDate { get; set; }

        [Display(Name = "Last Sales Call Date")]
        [DataType(DataType.Date)]
        public DateTime? LastSalesCallDate { get; set; }

        [Display(Name = "Last Call Remark")]
        public string? LastCallRemark { get; set; }

        [Display(Name = "Call Type")]
        public string? CallType { get; set; }

        public string? Nature { get; set; }

        [Display(Name = "Status")]
        public string? Stage { get; set; } = "Open";

        [Display(Name = "Enquiry Value")]
        [Column(TypeName = "decimal(18,2)")]
        public decimal? EnquiryValue { get; set; }

        public string? Currency { get; set; } = "INR";

        [Display(Name = "Commercial Terms")]
        public string? CommercialTerms { get; set; }

        // --- Title Management JSON (Stores Excel / Online Picker Data) ---
        [NotMapped]
        public string? EnquiryTitlesJson { get; set; }

        // --- System & Audit Info ---
        public string? LeadOwnerId { get; set; }
        public DateTime? CreatedTime { get; set; } = DateTime.Now;
        public DateTime? ModifiedTime { get; set; } = DateTime.Now;

        // --- Navigation to Order/Enquiry Items ---
        public virtual ICollection<SalesCallEnquiryItem>? EnquiryItems { get; set; }

        // --- View-Only Helpers & Dropdown Lists (Not mapped to DB) ---
        [NotMapped] public string? SalesPersonName { get; set; }
        [NotMapped] public IEnumerable<SelectListItem>? AccountsList { get; set; }
        [NotMapped] public IEnumerable<SelectListItem>? ContactsList { get; set; }
        [NotMapped] public IEnumerable<SelectListItem>? EnquiryTypesList { get; set; }
        [NotMapped] public IEnumerable<SelectListItem>? NaturesList { get; set; }
        [NotMapped] public IEnumerable<SelectListItem>? StatusList { get; set; }
        [NotMapped] public IEnumerable<SelectListItem>? CurrencyList { get; set; }
        [NotMapped] public IEnumerable<SelectListItem>? EventsList { get; set; }
    }

    // DTO to deserialize Excel Upload & Online Picker JSON
    public class EnquiryTitleItem
    {
        public int? SeriesId { get; set; }
        public string? SeriesName { get; set; }
        public string? BrandName { get; set; }
        public string Isbn { get; set; }
        public string? TitleName { get; set; }
        public string? CoverImageUrl { get; set; }
        public int Qty { get; set; } = 1;
        public decimal CustomPrice { get; set; }
        public string? CustomRemark { get; set; }
    }
}