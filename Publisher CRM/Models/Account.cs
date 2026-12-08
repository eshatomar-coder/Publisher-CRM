using CsvHelper.Configuration.Attributes;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace Publisher_CRM.Models
{
    public class Account
    {
        [Key]
        [Ignore]
        public int AccountId { get; set; }
        public string? RecordId { get; set; }

        // ==========================================
        // POSTCODE MAPPING LOGIC
        // ==========================================
        [Ignore]
        public int? PostCodeId { get; set; }

        [ForeignKey("PostCodeId")]
        [Ignore]
        public virtual Postcode? PostCode { get; set; }

        [NotMapped]
        [Name("Postcode.id", "Postcodeid", "Postcode Id")]
        public string? CsvPostcodeId { get; set; }

        public virtual ICollection<Contact> Contacts { get; set; } = new List<Contact>();


        // ==========================================
        // Core Account Details
        // ==========================================
        [Name("AccountOwner", "Account Owner")]
        public string? AccountOwner { get; set; }

        [Required]
        public string AccountName { get; set; }

        public string? ContactName { get; set; } // NEW
        public string? Phone { get; set; }
        public string? CompanyName { get; set; }
        public string? Mobile { get; set; }
        public string? Email { get; set; }

        public string? CustomerProfileActivity { get; set; }

        // Address Details
        public string? Address { get; set; }
        public string? Address2 { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }

        [Name("Postcode", "Post Code", "Zip", "Zip Code", "ZipCode")]
        public string? Postcode { get; set; }
        public string? Country { get; set; }

        // Custom CRM Data
        public string? Status { get; set; } // NEW: Potential, Active, In-Active, Dormant, New, Closed
        public string? AccountStatus { get; set; } // NEW: Hold, Pending, Approved
        public string? Source { get; set; } // NEW

        [Column(TypeName = "decimal(18,2)")]
        public decimal? TwelveMonthBusiness { get; set; } // NEW

        public string? CustomerRelationship { get; set; }
        public string? Description { get; set; }
        public bool? NoOutputAccount { get; set; }

        // Add these inside Publisher_CRM.Models.Account class:

        // File Attachment Fields
        public string? AttachmentFileName { get; set; }
        public string? AttachmentFilePath { get; set; }

        // New ERP/Business Fields
        public string? Structure { get; set; }
        public string? CurrencyCode { get; set; }

        // INTERACTION COUNTS
        public int? SalesCallCount { get; set; }
        public int? RemarkCount { get; set; }
        public int? IssueCount { get; set; }
        public int? EnquiryCount { get; set; }
        public int? OrderCount { get; set; }

        // BUSINESS CENTRAL FINANCIAL / DUE & LOCATION FIELDS
        public bool? Due { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? Not_Due_Amount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? Past_Due_Amount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? Critical_Due_Amount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? Credit_Limit_LCY { get; set; }

        public string? Payment_Terms_Code { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? Balance_LCY { get; set; }

        public string? Area { get; set; }

        public string? Location_Code { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? Due_Amount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? Overdue_Amount { get; set; }

        // PROFILE SECTION
        public string? Website { get; set; }
        public int? NoBranchesOutlets { get; set; }
        public string? PanNo { get; set; }
        public string? CompanyRegNoCIN { get; set; }
        public string? GSTRegistrationNo { get; set; }
        public string? YearlyBusinessExpected { get; set; }
        public int? YearsInOperation { get; set; }
        public string? StateCode { get; set; }
        public string? FrequencyOfOrder { get; set; }
        public decimal? InitialOrderValue { get; set; }
        public string? PaymentTerm { get; set; }
        public decimal? Balance { get; set; }
        public string? DivisionCode { get; set; }

        public string? CustomerChannel { get; set; }
        public string? CustomerActivity { get; set; }
        public string? CustomerGeography { get; set; }
        public string? CustomerProductProfile { get; set; }
        public string? CustomerZone { get; set; }

        // INTERNAL INFORMATION SECTION
        public string? ERPCustomerCode { get; set; }
        public string? Location { get; set; }
        public string? ERPStatus { get; set; }
        public string? SalespersonCode { get; set; }

        [Display(Name = "BC Account No")]
        public string? BCAccountNo { get; set; }

    }
}
