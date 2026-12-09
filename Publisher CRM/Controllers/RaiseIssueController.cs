using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Publisher_CRM.Data;
using Publisher_CRM.Models;
using SalesONE.Models;

namespace Publisher_CRM.Controllers
{
    public class RaiseIssueController : Controller
    {
        private readonly ApplicationDbContext _context;

        public RaiseIssueController(ApplicationDbContext context)
        {
            _context = context;
        }

        // GET: RaiseIssue
        [HttpGet]
        [Route("RaiseIssue")]
        [Route("RaiseIssue/Index")]
        [Route("IssueMaster/Index")]
        [Route("IssueMaster/Salescall")]
        public async Task<IActionResult> Index(string? moduleName, string? status)
        {
            var query = _context.RaiseIssues.AsQueryable();

            if (!string.IsNullOrEmpty(moduleName))
            {
                query = query.Where(x => x.ModuleName == moduleName);
            }

            if (!string.IsNullOrEmpty(status))
            {
                query = query.Where(x => x.Status == status);
            }

            var issues = await query
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

            ViewBag.CustomerNames = await _context.Account
                .ToDictionaryAsync(a => a.AccountId, a => a.AccountName ?? $"Customer #{a.AccountId}");

            return View("~/Views/IssueMaster/Salescall.cshtml", issues);
        }

        // GET: RaiseIssue/Create
        // Accepts the ID from whichever module the user clicks "Raise Issue"
        [HttpGet]
        public IActionResult Create(
     int? customerId = null,
     string? enquiryId = null,
     string? orderId = null,
     int? salesCallId = null,
     int? paymentManagementId = null)
        {
            var model = new RaiseIssue
            {
                CustomerId = customerId,
                EnquiryId = enquiryId,

                SalesCallId = salesCallId,
                PaymentManagementId = paymentManagementId,
                OrderId = orderId,
            };

            model.SetModuleName();

            return View(model);
        }

        // GET: RaiseIssue/GetModuleRecords?customerId=123&moduleName=SalesCall
        [HttpGet]
        public async Task<JsonResult> GetModuleRecords(int customerId, string moduleName)
        {
            var account = await _context.Account.FindAsync(customerId);
            if (account == null) return Json(Array.Empty<object>());

            string accName = (account.AccountName ?? "").Trim().ToLower();
            string accRecordId = (account.RecordId ?? "").Trim().ToLower();
            string accIdStr = account.AccountId.ToString();

            if (moduleName == "SalesCall")
            {
                var calls = await _context.Salescall
                    .Where(s => s.AccountName != null && (
                        s.AccountName.Trim().ToLower() == accName ||
                        s.AccountName.Trim().ToLower().Contains(accName) ||
                        (!string.IsNullOrEmpty(accRecordId) && s.AccountName.Trim().ToLower() == accRecordId)
                    ))
                    .OrderByDescending(s => s.Id)
                    .Select(s => new { id = s.Id, text = $"SalesCall #{s.Id} — {s.AccountName}" })
                    .ToListAsync();

                return Json(calls);
            }

            if (moduleName == "Enquiry")
            {
                var leads = await _context.Set<LeadViewModel>()
                    .Where(l => l.AccountNameId != null && (
                        l.AccountNameId.Trim().ToLower() == accName ||
                        l.AccountNameId.Trim().ToLower().Contains(accName) ||
                        (!string.IsNullOrEmpty(accRecordId) && l.AccountNameId.Trim().ToLower() == accRecordId) ||
                        l.AccountNameId.Trim() == accIdStr
                    ))
                    .Select(l => new
                    {
                        id = l.RecordId,
                        text = $"{l.AccountNameId} ({l.RecordId})"
                    })
                    .ToListAsync();

                return Json(leads);
            }

            if (moduleName == "PaymentManagement")
            {
                var payments = await _context.Set<PaymentViewModel>()
                    .Where(p => p.CustomerName != null && (
                        p.CustomerName.Trim().ToLower() == accName ||
                        p.CustomerName.Trim().ToLower().Contains(accName)
                    ))
                    .OrderByDescending(p => p.Id)
                    .Select(p => new
                    {
                        id = p.Id,
                        text = $"Payment #{p.Id} — ₹{p.CustomerBalance:N2} ({p.Status})"
                    })
                    .ToListAsync();

                return Json(payments);
            }

            if (moduleName == "Order")
            {
                var orders = await _context.Set<OrderManagementViewModel>()
                    .Where(o => o.AccountNameId != null && (
                        o.AccountNameId.Trim().ToLower() == accName ||
                        o.AccountNameId.Trim().ToLower().Contains(accName) ||
                        (!string.IsNullOrEmpty(accRecordId) && o.AccountNameId.Trim().ToLower() == accRecordId) ||
                        o.AccountNameId.Trim() == accIdStr
                    ))
                    .Select(o => new { id = o.RecordId, text = $"Order #{o.RecordId}" })
                    .ToListAsync();

                return Json(orders);
            }

            return Json(Array.Empty<object>());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<JsonResult> CreateFromPopup(
     int customerId,
     string moduleName,
     string? moduleRecordId,
     string subject,
     string description,
     bool isHoOverride = false)
        {
            if (customerId <= 0 || string.IsNullOrWhiteSpace(description))
                return Json(new { success = false, message = "Customer and Issue Description are required." });

            var userProfile = User.Claims.FirstOrDefault(c => c.Type == "Profile")?.Value ?? "";
            bool isHo = isHoOverride
                     || userProfile.Equals("HO", StringComparison.OrdinalIgnoreCase)
                     || userProfile.Equals("Administrator", StringComparison.OrdinalIgnoreCase);

            int? parsedIntId = int.TryParse(moduleRecordId, out int numId) ? numId : null;

            var model = new RaiseIssue
            {
                CustomerId = customerId,
                ModuleName = string.IsNullOrWhiteSpace(moduleName) ? "Customer" : moduleName,
                EnquiryId = moduleName == "Enquiry" ? moduleRecordId : null,
                OrderId = moduleName == "Order" ? moduleRecordId : null,
                SalesCallId = moduleName == "SalesCall" ? parsedIntId : null,
                PaymentManagementId = moduleName == "PaymentManagement" ? parsedIntId : null,
                Subject = string.IsNullOrWhiteSpace(subject) ? $"{moduleName} Issue" : subject.Trim(),
                Description = description.Trim(),
                Status = "Open",
                IsRaisedByHo = isHo,
                CreatedBy = User.Identity?.Name ?? "System",
                CreatedAt = DateTime.Now
            };

            _context.RaiseIssues.Add(model);

            if (model.ModuleName == "Enquiry")
            {
                await MoveEnquiryToHoEndAsync(model.EnquiryId);
            }

            await _context.SaveChangesAsync();

            return Json(new { success = true, message = "Issue raised successfully." });
        }

        // GET: RaiseIssue/GetAllCustomers
        [HttpGet]
        public async Task<JsonResult> GetAllCustomers()
        {
            var customers = await _context.Account
                .Where(a => !string.IsNullOrEmpty(a.AccountName))
                .OrderBy(a => a.AccountName)
                .Select(a => new
                {
                    id = a.AccountId,
                    name = a.AccountName.Trim(),
                    city = a.City ?? "",
                    code = a.ERPCustomerCode ?? a.BCAccountNo ?? ""
                })
                .ToListAsync();

            return Json(customers);
        }


        [HttpGet]
        public async Task<JsonResult> GetModuleIssues(string moduleName, string accountId)
        {
            var query = _context.RaiseIssues.AsQueryable();

            if (moduleName == "Customer" && int.TryParse(accountId, out int custId))
            {
                query = query.Where(x => x.CustomerId == custId);
            }
            else if (moduleName == "Enquiry")
            {
                query = query.Where(x => x.EnquiryId == accountId);
            }
            else if (moduleName == "Order")
            {
                query = query.Where(x => x.OrderId == accountId);
            }
            else if (moduleName == "SalesCall" && int.TryParse(accountId, out int callId))
            {
                query = query.Where(x => x.SalesCallId == callId);
            }
            else if (moduleName == "PaymentManagement" && int.TryParse(accountId, out int payId))
            {
                query = query.Where(x => x.PaymentManagementId == payId);
            }

            var issues = await query
      .OrderByDescending(x => x.CreatedAt)
      .Select(x => new
      {
          id = x.Id,
          moduleName = x.ModuleName,
          issue = x.Description,
          resolutionRemark = x.ResolutionRemark,
          solution = x.ResolutionRemark,
          status = x.Status,
          isRaisedByHo = x.IsRaisedByHo,
          createdBy = x.CreatedBy,
          createdAt = x.CreatedAt
      })
      .ToListAsync();

            return Json(issues);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<JsonResult> SaveIssueSolution(int issueId, string? solution, string? status)
        {
            var issue = await _context.RaiseIssues.FindAsync(issueId);
            if (issue == null)
                return Json(new { success = false, message = "Issue not found." });

            if (!string.IsNullOrWhiteSpace(solution))
            {
                issue.ResolutionRemark = solution.Trim();
                issue.Status = string.IsNullOrWhiteSpace(status) ? "Resolved" : status;
            }
            else if (!string.IsNullOrWhiteSpace(status))
            {
                issue.Status = status;
            }

            issue.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync();

            if (!string.IsNullOrWhiteSpace(issue.EnquiryId))
            {
                if (string.Equals(issue.Status, "Resolved", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(issue.Status, "Closed", StringComparison.OrdinalIgnoreCase))
                {
                    await RestoreEnquiryIfAllIssuesResolvedAsync(issue.EnquiryId);
                }
                else
                {
                    await MoveEnquiryToHoEndAsync(issue.EnquiryId);
                    await _context.SaveChangesAsync();
                }
            }

            return Json(new
            {
                success = true,
                status = issue.Status,
                solution = issue.ResolutionRemark,
                resolutionRemark = issue.ResolutionRemark,
                updatedAt = issue.UpdatedAt.Value.ToString("dd MMM yyyy, hh:mm tt")
            });
        }

        // POST: RaiseIssue/AddModuleIssue?moduleName=Enquiry
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<JsonResult> AddModuleIssue(string moduleName, string accountId, string issue)
        {
            if (string.IsNullOrWhiteSpace(issue))
                return Json(new { success = false, message = "Issue description is required." });

            var userProfile = User.Claims.FirstOrDefault(c => c.Type == "Profile")?.Value ?? "";
            bool isHo = userProfile.Equals("HO", StringComparison.OrdinalIgnoreCase)
                     || userProfile.Equals("Administrator", StringComparison.OrdinalIgnoreCase);

            int? customerId = null;
            string? enquiryId = null;
            string? orderId = null;
            int? salesCallId = null;
            int? paymentManagementId = null;

            if (moduleName == "Customer" && int.TryParse(accountId, out int custId))
            {
                customerId = custId;
            }
            else if (moduleName == "Enquiry")
            {
                enquiryId = accountId;

                var lead = await _context.Set<LeadViewModel>().FirstOrDefaultAsync(l => l.RecordId == accountId);
                if (lead != null && !string.IsNullOrWhiteSpace(lead.AccountNameId))
                {
                    string accName = lead.AccountNameId.Trim().ToLower();
                    var acc = await _context.Account.FirstOrDefaultAsync(a => a.AccountName.ToLower() == accName);
                    if (acc != null) customerId = acc.AccountId;
                }
            }
            else if (moduleName == "Order")
            {
                orderId = accountId;

                var order = await _context.Set<OrderManagementViewModel>().FirstOrDefaultAsync(o => o.RecordId == accountId);
                if (order != null && !string.IsNullOrWhiteSpace(order.AccountNameId))
                {
                    string accName = order.AccountNameId.Trim().ToLower();
                    var acc = await _context.Account.FirstOrDefaultAsync(a => a.AccountName.ToLower() == accName);
                    if (acc != null) customerId = acc.AccountId;
                }
            }
            else if (moduleName == "SalesCall" && int.TryParse(accountId, out int callId))
            {
                salesCallId = callId;

                var call = await _context.Salescall.FirstOrDefaultAsync(s => s.Id == callId);
                if (call != null && !string.IsNullOrWhiteSpace(call.AccountName))
                {
                    string accName = call.AccountName.Trim().ToLower();
                    var acc = await _context.Account.FirstOrDefaultAsync(a => a.AccountName.ToLower() == accName);
                    if (acc != null) customerId = acc.AccountId;
                }
            }
            else if (moduleName == "PaymentManagement" && int.TryParse(accountId, out int payId))
            {
                paymentManagementId = payId;

                var payment = await _context.Set<PaymentViewModel>().FirstOrDefaultAsync(p => p.Id == payId);
                if (payment != null && !string.IsNullOrWhiteSpace(payment.CustomerName))
                {
                    string accName = payment.CustomerName.Trim().ToLower();
                    var acc = await _context.Account.FirstOrDefaultAsync(a => a.AccountName.ToLower() == accName);
                    if (acc != null) customerId = acc.AccountId;
                }
            }

            var model = new RaiseIssue
            {
                CustomerId = customerId,
                EnquiryId = enquiryId,
                OrderId = orderId,
                SalesCallId = salesCallId,
                PaymentManagementId = paymentManagementId,
                ModuleName = string.IsNullOrWhiteSpace(moduleName) ? "General" : moduleName,
                Subject = $"{moduleName} Issue",
                Description = issue.Trim(),
                Status = "Open",
                IsRaisedByHo = isHo,
                CreatedBy = User.Identity?.Name ?? "System",
                CreatedAt = DateTime.Now
            };

            _context.RaiseIssues.Add(model);

            if (moduleName == "Enquiry")
            {
                await MoveEnquiryToHoEndAsync(enquiryId);
            }

            await _context.SaveChangesAsync();

            return Json(new { success = true, message = "Issue raised successfully." });

        }

        // GET: IssueMaster/HoIndex
        [HttpGet]
        [Route("RaiseIssue/HoIndex")]
        [Route("IssueMaster/HoIndex")]
        public async Task<IActionResult> HoIndex(string? moduleName, string? status)
        {
            var query = _context.RaiseIssues
                .Where(x => x.IsRaisedByHo)
                .AsQueryable();

            if (!string.IsNullOrEmpty(moduleName))
            {
                query = query.Where(x => x.ModuleName == moduleName);
            }

            if (!string.IsNullOrEmpty(status))
            {
                query = query.Where(x => x.Status == status);
            }

            var issues = await query
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

            ViewBag.CustomerNames = await _context.Account
                .ToDictionaryAsync(a => a.AccountId, a => a.AccountName ?? $"Customer #{a.AccountId}");

            return View("~/Views/IssueMaster/HoIndex.cshtml", issues);
        }

        // POST: RaiseIssue/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(RaiseIssue model)
        {
            // Populate ModuleName from whichever ID was passed
            model.SetModuleName();

            // Clear ModuleName from ModelState since it is set server-side
            ModelState.Remove(nameof(RaiseIssue.ModuleName));

            if (ModelState.IsValid)
            {
                model.CreatedBy = User.Identity?.Name ?? "System";
                model.CreatedAt = DateTime.Now;
                model.Status = string.IsNullOrEmpty(model.Status) ? "Open" : model.Status;

                _context.RaiseIssues.Add(model);

                if (!string.IsNullOrWhiteSpace(model.EnquiryId))
                {
                    await MoveEnquiryToHoEndAsync(model.EnquiryId);
                }

                await _context.SaveChangesAsync();

                TempData["SuccessMessage"] = "Issue raised successfully.";
                return RedirectToAction(nameof(Index));
            }

            return View(model);
        }


        private async Task MoveEnquiryToHoEndAsync(string? enquiryRecordId)
        {
            if (string.IsNullOrWhiteSpace(enquiryRecordId)) return;

            var lead = await _context.Set<LeadViewModel>().FindAsync(enquiryRecordId);
            if (lead == null) return;

            if (!string.Equals(lead.Stage, "HO End", StringComparison.OrdinalIgnoreCase))
            {
                lead.PreviousStage = string.IsNullOrWhiteSpace(lead.Stage) ? "Open" : lead.Stage;
                lead.Stage = "HO End";
                lead.ModifiedTime = DateTime.Now;
            }
        }

        private async Task RestoreEnquiryIfAllIssuesResolvedAsync(string? enquiryRecordId)
        {
            if (string.IsNullOrWhiteSpace(enquiryRecordId)) return;

            bool hasOpenIssues = await _context.RaiseIssues.AnyAsync(i =>
                i.EnquiryId == enquiryRecordId &&
                (i.Status == null || (i.Status != "Resolved" && i.Status != "Closed")));

            if (!hasOpenIssues)
            {
                var lead = await _context.Set<LeadViewModel>().FindAsync(enquiryRecordId);
                if (lead != null && string.Equals(lead.Stage, "HO End", StringComparison.OrdinalIgnoreCase))
                {
                    lead.Stage = !string.IsNullOrWhiteSpace(lead.PreviousStage) &&
                                 !lead.PreviousStage.Equals("HO End", StringComparison.OrdinalIgnoreCase)
                        ? lead.PreviousStage
                        : "Open";
                    lead.ModifiedTime = DateTime.Now;
                    await _context.SaveChangesAsync();
                }
            }
        }
    }
}