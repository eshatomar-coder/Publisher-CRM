using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Publisher_CRM.Models
{
    public class Remark
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [Display(Name = "Remarks")]
        public string Remarks { get; set; } = string.Empty;

        [MaxLength(100)]
        [Display(Name = "Module Name")]
        public string? ModuleName { get; set; }

        private int? _customerId;
        public int? CustomerId
        {
            get => _customerId;
            set
            {
                _customerId = value;
                if (value.HasValue) ModuleName = "Customer";
            }
        }

        private string? _enquiryId;
        [MaxLength(100)]
        public string? EnquiryId
        {
            get => _enquiryId;
            set
            {
                _enquiryId = value;
                if (!string.IsNullOrWhiteSpace(value)) ModuleName = "Enquiry";
            }
        }

        private string? _orderId;
        [MaxLength(100)]
        public string? OrderId
        {
            get => _orderId;
            set
            {
                _orderId = value;
                if (!string.IsNullOrWhiteSpace(value)) ModuleName = "Order";
            }
        }

        private int? _salesCallId;
        public int? SalesCallId
        {
            get => _salesCallId;
            set
            {
                _salesCallId = value;
                if (value.HasValue) ModuleName = "Sales Call";
            }
        }

        private int? _paymentId;
        public int? PaymentId
        {
            get => _paymentId;
            set
            {
                _paymentId = value;
                if (value.HasValue) ModuleName = "Payment";
            }
        }

        private int? _zoneId;
        public int? ZoneId
        {
            get => _zoneId;
            set
            {
                _zoneId = value;
                if (value.HasValue) ModuleName = "Zone";
            }
        }

        private int? _planId;
        public int? PlanId
        {
            get => _planId;
            set
            {
                _planId = value;
                if (value.HasValue) ModuleName = "Plan";
            }
        }

        private int? _catalogueId;
        public int? CatalogueId
        {
            get => _catalogueId;
            set
            {
                _catalogueId = value;
                if (value.HasValue) ModuleName = "Catalogue";
            }
        }

        // Standard audit fields
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        [MaxLength(100)]
        public string? CreatedBy { get; set; }
    }
}