using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Publisher_CRM.Data;
using SalesONE.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SalesONE.Controllers
{
    public class PaymentController : Controller
    {
        private readonly ApplicationDbContext _context;

        public PaymentController(ApplicationDbContext context)
        {
            _context = context;
        }

        public IActionResult Index()
        {
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> GetPaymentsList()
        {
            var remarkCounts = await _context.Remarks
                .Where(r => r.PaymentId != null)
                .GroupBy(r => r.PaymentId!.Value)
                .ToDictionaryAsync(g => g.Key, g => g.Count());

            var issueCounts = await _context.RaiseIssues
    .Where(i => i.PaymentManagementId != null && (i.Status == null || (i.Status != "Resolved" && i.Status != "Closed")))
    .GroupBy(i => i.PaymentManagementId!.Value)
    .ToDictionaryAsync(g => g.Key, g => g.Count());

            // Placeholder data - replace with actual database query
            var data = new List<PaymentViewModel>
            {
                new PaymentViewModel { Id = 1, CustomerName = "Brainbees Solutions Ltd (Intelli)", CustomerBalance = 15000, CustomerBalanceSince = DateTime.Now.AddDays(-45), Status = "Overdue", OverdueBalance = 15000, DueBalance = 0, NotDueBalance = 0, IssueCount = 1 },
                new PaymentViewModel { Id = 2, CustomerName = "Monkey Tales", CustomerBalance = 5000, CustomerBalanceSince = DateTime.Now.AddDays(-10), Status = "Due", OverdueBalance = 0, DueBalance = 5000, NotDueBalance = 0, IssueCount = 0 },
                new PaymentViewModel { Id = 3, CustomerName = "INDIAN RETAIL HOSPITALITY", CustomerBalance = 20000, CustomerBalanceSince = DateTime.Now.AddDays(-2), Status = "Not Due", OverdueBalance = 0, DueBalance = 0, NotDueBalance = 20000, IssueCount = 0 }
            };

            foreach (var item in data)
            {
                item.RemarkCount = remarkCounts.TryGetValue(item.Id, out var rCount) ? rCount : 0;
                item.IssueCount = issueCounts.TryGetValue(item.Id, out var iCount) ? iCount : 0;
            }

            return Json(data);
        }

        // Placeholder Endpoints for UX completeness
        [HttpPost] public IActionResult DeleteBulk([FromBody] List<int> ids) => Json(new { success = true, message = "Deleted successfully." });
        [HttpGet] public IActionResult GetRemarks(int id) => Json(new List<object>());
        [HttpPost] public IActionResult AddRemark(int id, string remark) => Json(new { success = true });
        [HttpGet] public IActionResult GetIssues(int id) => Json(new List<object>());
        [HttpPost] public IActionResult AddIssue(int id, string issue) => Json(new { success = true });

        // This handles the "View Payment" action
        [HttpGet]
        public IActionResult Details(int id)
        {
            return View(); // Create a Details.cshtml later
        }
    }
}