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

            var accounts = await _context.Account
                .AsNoTracking()
                .Where(a => !string.IsNullOrEmpty(a.AccountName))
                .ToListAsync();

            var data = accounts.Select(a =>
            {
                decimal overdue = a.Overdue_Amount ?? 0m;
                decimal due = a.Due_Amount ?? 0m;
                decimal notDue = a.Not_Due_Amount ?? 0m;
                decimal creditLimit = a.Credit_Limit_LCY ?? 0m;

                string status = overdue > 0
                    ? "Overdue"
                    : (due > 0 || a.Due == true)
                        ? "Due"
                        : "Not Due";

                return new PaymentViewModel
                {
                    Id = a.AccountId,
                    CustomerName = a.AccountName?.Trim() ?? "Unknown Customer",
                    CustomerBalance = creditLimit,
                    Status = status,
                    OverdueBalance = overdue,
                    DueBalance = due,
                    NotDueBalance = notDue,
                    RemarkCount = remarkCounts.TryGetValue(a.AccountId, out var rCount) ? rCount : 0,
                    IssueCount = issueCounts.TryGetValue(a.AccountId, out var iCount) ? iCount : 0
                };
            }).ToList();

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
