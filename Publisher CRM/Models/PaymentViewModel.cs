using System;

namespace SalesONE.Models
{
    public class PaymentViewModel
    {
        public int Id { get; set; }
        public string CustomerName { get; set; }
        public decimal CustomerBalance { get; set; }
        public DateTime CustomerBalanceSince { get; set; }
        public string Status { get; set; } // "Overdue", "Due", "Not Due"

        public decimal OverdueBalance { get; set; }
        public decimal DueBalance { get; set; }
        public decimal NotDueBalance { get; set; }

        public int RemarkCount { get; set; }
        public int IssueCount { get; set; }
    }
}