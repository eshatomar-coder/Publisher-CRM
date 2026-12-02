using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Publisher_CRM.Data;
using Publisher_CRM.Models;

namespace Publisher_CRM.Controllers
{
    public class RemarkController : Controller
    {
        private readonly ApplicationDbContext _context;

        public RemarkController(ApplicationDbContext context)
        {
            _context = context;
        }

        // GET: /Remark/Index
        public async Task<IActionResult> Index(string? moduleName, string? search)
        {
            var query = _context.Remarks.AsQueryable();

            if (!string.IsNullOrWhiteSpace(moduleName))
            {
                query = query.Where(r => r.ModuleName == moduleName);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(r =>
                    r.Remarks.Contains(search) ||
                    (r.CreatedBy != null && r.CreatedBy.Contains(search)));
            }

            ViewBag.SelectedModule = moduleName;
            ViewBag.Search = search;

            var remarks = await query
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync();

            return View(remarks);
        }

        // POST: /Remark/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Remark model, string? returnUrl = null)
        {
            if (ModelState.IsValid)
            {
                model.CreatedAt = DateTime.Now;
                model.CreatedBy = User.Identity?.Name ?? "System";

                _context.Remarks.Add(model);
                await _context.SaveChangesAsync();

                TempData["Success"] = "Remark saved successfully.";

                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                {
                    return Redirect(returnUrl);
                }

                return RedirectToAction(nameof(Index));
            }

            TempData["Error"] = "Please enter a valid remark.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> GetModuleRemarks(string moduleName, string accountId)
        {
            var query = _context.Remarks.AsQueryable();
            int.TryParse(accountId, out int intId);

            if (moduleName == "Customer")
            {
                var account = await _context.Account.FindAsync(intId);
                var accName = account?.AccountName?.Trim();

                var enquiryIds = new List<string>();
                var orderIds = new List<string>();
                var salesCallIds = new List<int>();

                if (!string.IsNullOrEmpty(accName))
                {
                    enquiryIds = await _context.Set<LeadViewModel>()
                        .Where(l => l.AccountNameId == accName)
                        .Select(l => l.RecordId)
                        .ToListAsync();

                    orderIds = await _context.Set<OrderManagementViewModel>()
                        .Where(o => o.AccountNameId == accName)
                        .Select(o => o.RecordId)
                        .ToListAsync();

                    salesCallIds = await _context.Salescall
                        .Where(s => s.AccountName != null && s.AccountName.Contains(accName))
                        .Select(s => s.Id)
                        .ToListAsync();
                }

                query = query.Where(r =>
                    r.CustomerId == intId ||
                    (r.EnquiryId != null && enquiryIds.Contains(r.EnquiryId)) ||
                    (r.OrderId != null && orderIds.Contains(r.OrderId)) ||
                    (r.SalesCallId != null && salesCallIds.Contains(r.SalesCallId.Value)));
            }
            else
            {
                query = moduleName switch
                {
                    "Enquiry" => query.Where(r => r.EnquiryId == accountId),
                    "Order" => query.Where(r => r.OrderId == accountId),
                    "Sales Call" => query.Where(r => r.SalesCallId == intId),
                    "Payment" => query.Where(r => r.PaymentId == intId),
                    "Zone" => query.Where(r => r.ZoneId == intId),
                    "Plan" => query.Where(r => r.PlanId == intId),
                    "Catalogue" => query.Where(r => r.CatalogueId == intId),
                    _ => query.Where(r => false)
                };
            }

            var remarks = await query
                .OrderByDescending(r => r.CreatedAt)
                .Select(r => new
                {
                    id = r.Id,
                    remark = r.Remarks,
                    moduleName = r.ModuleName ?? "General",
                    createdBy = r.CreatedBy ?? "System",
                    createdAt = r.CreatedAt
                })
                .ToListAsync();

            return Json(remarks);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddModuleRemark(string moduleName, string accountId, string remark)
        {
            if (string.IsNullOrWhiteSpace(remark))
            {
                return Json(new { success = false, message = "Remark cannot be empty." });
            }

            var entity = new Remark
            {
                Remarks = remark.Trim(),
                CreatedAt = DateTime.Now,
                CreatedBy = User.Identity?.Name ?? "System"
            };

            int.TryParse(accountId, out int intId);

            switch (moduleName)
            {
                case "Customer": entity.CustomerId = intId; break;
                case "Enquiry": entity.EnquiryId = accountId; break;
                case "Order": entity.OrderId = accountId; break;
                case "Sales Call": entity.SalesCallId = intId; break;
                case "Payment": entity.PaymentId = intId; break;
                case "Zone": entity.ZoneId = intId; break;
                case "Plan": entity.PlanId = intId; break;
                case "Catalogue": entity.CatalogueId = intId; break;
                default:
                    return Json(new { success = false, message = "Invalid module name." });
            }

            _context.Remarks.Add(entity);
            await _context.SaveChangesAsync();

            return Json(new { success = true, id = entity.Id, moduleName = entity.ModuleName });
        }

        // POST: /Remark/AddAjax (Use this if saving remarks via fetch/AJAX from other modules)
        [HttpPost]
        public async Task<IActionResult> AddAjax([FromBody] Remark model)
        {
            if (string.IsNullOrWhiteSpace(model.Remarks))
            {
                return BadRequest(new { success = false, message = "Remark text is required." });
            }

            model.CreatedAt = DateTime.Now;
            model.CreatedBy = User.Identity?.Name ?? "System";

            _context.Remarks.Add(model);
            await _context.SaveChangesAsync();

            return Json(new
            {
                success = true,
                data = new
                {
                    model.Id,
                    model.Remarks,
                    model.ModuleName,
                    model.CreatedBy,
                    CreatedAt = model.CreatedAt.ToString("dd MMM yyyy hh:mm tt")
                }
            });
        }
    }
}