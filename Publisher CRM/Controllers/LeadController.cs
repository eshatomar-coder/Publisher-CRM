using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Publisher_CRM.Data;
using Publisher_CRM.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Publisher_CRM.Controllers
{
    public class LeadController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IHierarchyService _hierarchyService;

        public LeadController(ApplicationDbContext context, IHierarchyService hierarchyService)
        {
            _context = context;
            _hierarchyService = hierarchyService;
        }

        // ==========================================
        // 1. INDEX & GRID DATA API
        // ==========================================
        [HttpGet]
        public IActionResult Index()
        {
            return View();
        }

        [HttpGet]
        public async Task<JsonResult> GetLeadsList()
        {
            var usersList = await _context.Users.Where(u => !string.IsNullOrEmpty(u.RecordId)).ToListAsync();
            var leadsQuery = _context.Set<LeadViewModel>().AsQueryable();

            // SECURITY FILTER: Check for Administrator Profile OR Role Hierarchy
            if (User.Identity.IsAuthenticated)
            {
                string currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
                var userProfile = User.Claims.FirstOrDefault(c => c.Type == "Profile")?.Value;

                if (userProfile != "Administrator" && !string.IsNullOrEmpty(currentUserId))
                {
                    var currentUser = usersList.FirstOrDefault(u => u.RecordId == currentUserId);
                    List<string> allowedUserIds = new List<string> { currentUserId };

                    if (currentUser != null && !string.IsNullOrEmpty(currentUser.Role))
                    {
                        var currentRole = await _context.Roles.FirstOrDefaultAsync(r => r.Name == currentUser.Role);
                        if (currentRole != null)
                        {
                            var allRoles = await _context.Roles.ToListAsync();
                            var subordinateRoleIds = GetSubordinateRoleIds(allRoles, currentRole.Id);
                            var allowedRoleNames = allRoles.Where(r => subordinateRoleIds.Contains(r.Id)).Select(r => r.Name).ToList();
                            var subordinateUserIds = usersList.Where(u => allowedRoleNames.Contains(u.Role)).Select(u => u.RecordId).ToList();

                            allowedUserIds.AddRange(subordinateUserIds);
                        }
                    }

                    // Apply the list to the query to restrict visibility
                    leadsQuery = leadsQuery.Where(l => allowedUserIds.Contains(l.LeadOwnerId));
                }
            }

            var leadsData = await leadsQuery.OrderByDescending(l => l.CreatedTime).ToListAsync();

            var today = DateTime.Today;
            var terminalStatuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "Expired", "Converted to Order", "Closed - Won", "Closed - Lost", "Lost", "Closed"
};

            bool anyExpired = false;
            foreach (var l in leadsData)
            {
                if (l.Deadline.HasValue && l.Deadline.Value.Date < today &&
                    !terminalStatuses.Contains((l.Stage ?? "Open").Trim()))
                {
                    l.PreviousStage = string.IsNullOrWhiteSpace(l.Stage) ? "Open" : l.Stage;
                    l.Stage = "Expired";
                    l.ModifiedTime = DateTime.Now;
                    anyExpired = true;
                }
            }
            if (anyExpired)
            {
                await _context.SaveChangesAsync();
            }

            var remarkCounts = await _context.Remarks
    .Where(r => r.EnquiryId != null)
    .GroupBy(r => r.EnquiryId!)
    .ToDictionaryAsync(g => g.Key, g => g.Count());

            var issueCounts = await _context.RaiseIssues
    .Where(i => i.EnquiryId != null && (i.Status == null || (i.Status != "Resolved" && i.Status != "Closed")))
    .GroupBy(i => i.EnquiryId!)
    .ToDictionaryAsync(g => g.Key, g => g.Count());

            var leads = leadsData.Select(l => {
                var ownerUser = usersList.FirstOrDefault(u => !string.IsNullOrEmpty(l.LeadOwnerId) && u.RecordId.Trim() == l.LeadOwnerId.Trim());
                string mappedOwnerName = ownerUser != null ? $"{ownerUser.FirstName} {ownerUser.LastName}".Trim() : (l.LeadOwnerId ?? "-");

                return new
                {
                    recordId = l.RecordId,
                    enquiryId = l.EnquiryId,
                    salesCallId = l.SalesCallId,
                    accountNameId = l.AccountNameId ?? "-",
                    enquiryType = l.EnquiryType ?? "-",
                    nature = l.Nature ?? "-",
                    enquiryDate = l.EnquiryDate.HasValue ? l.EnquiryDate.Value.ToString("yyyy-MM-dd") : "",
                    deadline = l.Deadline.HasValue ? l.Deadline.Value.ToString("yyyy-MM-dd") : "",
                    followupDate = l.FollowupDate.HasValue ? l.FollowupDate.Value.ToString("yyyy-MM-dd") : "",
                    stage = l.Stage ?? "Open",
                    enquiryValue = l.EnquiryValue ?? 0m,
                    currency = l.Currency ?? "INR",
                    owner = mappedOwnerName,
                    leadOwnerId = mappedOwnerName,
                    remarkCount = remarkCounts.TryGetValue(l.RecordId, out var rCount) ? rCount : 0,
                    issueCount = issueCounts.TryGetValue(l.RecordId, out var iCount) ? iCount : 0,
                    createdTime = l.CreatedTime.HasValue ? l.CreatedTime.Value.ToString("yyyy-MM-dd HH:mm") : "",
                    modifiedTime = l.ModifiedTime.HasValue ? l.ModifiedTime.Value.ToString("yyyy-MM-dd HH:mm") : "",
                    source = l.Source ?? "-"
                };
            }).ToList();

            // Wrapped in { data = ... } to match frontend DataTables configuration
            return Json(new { data = leads });
        }

        private List<int> GetSubordinateRoleIds(List<Role> allRoles, int parentId)
        {
            var subordinateIds = new List<int>();
            var children = allRoles.Where(r => r.ParentRoleId == parentId).ToList();

            foreach (var child in children)
            {
                subordinateIds.Add(child.Id);
                subordinateIds.AddRange(GetSubordinateRoleIds(allRoles, child.Id));
            }

            return subordinateIds;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteBulk([FromBody] List<string> recordIds)
        {
            if (recordIds == null || !recordIds.Any())
                return Json(new { success = false, message = "No enquiries selected." });

            try
            {
                var leads = await _context.Set<LeadViewModel>()
                    .Where(l => recordIds.Contains(l.RecordId))
                    .ToListAsync();

                if (!leads.Any())
                    return Json(new { success = false, message = "Selected enquiries were not found." });

                var ids = leads.Select(l => l.RecordId).ToList();

                var items = await _context.Set<SalesCallEnquiryItem>()
                    .Where(i => i.EnquiryRecordId != null && ids.Contains(i.EnquiryRecordId))
                    .ToListAsync();
                if (items.Any()) _context.Set<SalesCallEnquiryItem>().RemoveRange(items);

                var remarks = await _context.Remarks
                    .Where(r => r.EnquiryId != null && ids.Contains(r.EnquiryId))
                    .ToListAsync();
                if (remarks.Any()) _context.Remarks.RemoveRange(remarks);

                var issues = await _context.RaiseIssues
                    .Where(i => i.EnquiryId != null && ids.Contains(i.EnquiryId))
                    .ToListAsync();
                if (issues.Any()) _context.RaiseIssues.RemoveRange(issues);

                _context.Set<LeadViewModel>().RemoveRange(leads);
                await _context.SaveChangesAsync();

                return Json(new { success = true, message = $"{leads.Count} enquir{(leads.Count == 1 ? "y" : "ies")} deleted successfully." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Delete failed: " + (ex.InnerException?.Message ?? ex.Message) });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RevokeEnquiry(string id, DateTime? newDeadline)
        {
            if (string.IsNullOrWhiteSpace(id))
                return Json(new { success = false, message = "Invalid enquiry ID." });

            if (!newDeadline.HasValue || newDeadline.Value.Date < DateTime.Today)
                return Json(new { success = false, message = "Please select a valid future Deadline (today or later)." });

            var lead = await _context.Set<LeadViewModel>().FirstOrDefaultAsync(l => l.RecordId == id);
            if (lead == null)
                return Json(new { success = false, message = "Enquiry not found." });

            string restoredStage = !string.IsNullOrWhiteSpace(lead.PreviousStage) &&
                                   !lead.PreviousStage.Equals("Expired", StringComparison.OrdinalIgnoreCase)
                ? lead.PreviousStage
                : "Open";

            lead.Deadline = newDeadline.Value.Date;
            lead.Stage = restoredStage;
            lead.ModifiedTime = DateTime.Now;

            _context.Remarks.Add(new Remark
            {
                EnquiryId = lead.RecordId,
                Remarks = $"Enquiry revoked back to '{restoredStage}' with new deadline {newDeadline.Value:dd-MMM-yyyy}.",
                CreatedBy = User.Identity?.Name ?? "System",
                CreatedAt = DateTime.Now
            });

            await _context.SaveChangesAsync();
            return Json(new { success = true, message = $"Enquiry revoked to '{restoredStage}' with deadline {newDeadline.Value:dd MMM yyyy}." });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkCustomerEnd(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return Json(new { success = false, message = "Invalid enquiry ID." });

            var lead = await _context.Set<LeadViewModel>().FirstOrDefaultAsync(l => l.RecordId == id);
            if (lead == null)
                return Json(new { success = false, message = "Enquiry not found." });

            // Prevent moving out of HO End while any issue is still unresolved
            bool hasOpenIssue = await _context.RaiseIssues.AnyAsync(i =>
                i.EnquiryId == lead.RecordId &&
                (i.Status == null || (i.Status != "Resolved" && i.Status != "Closed")));

            if (hasOpenIssue)
            {
                return Json(new
                {
                    success = false,
                    hasOpenIssue = true,
                    message = "This enquiry has an open issue. Please resolve the issue first before moving it to Customer End."
                });
            }

            if (!string.Equals(lead.Stage, "Customer End", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(lead.Stage, "Expired", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(lead.Stage, "HO End", StringComparison.OrdinalIgnoreCase))
                {
                    lead.PreviousStage = string.IsNullOrWhiteSpace(lead.Stage) ? "Open" : lead.Stage;
                }

                lead.Stage = "Customer End";
                lead.ModifiedTime = DateTime.Now;

                _context.Remarks.Add(new Remark
                {
                    EnquiryId = lead.RecordId,
                    Remarks = "Status changed to Customer End.",
                    CreatedBy = User.Identity?.Name ?? "System",
                    CreatedAt = DateTime.Now
                });

                await _context.SaveChangesAsync();
            }

            return Json(new { success = true, message = "Enquiry moved to Customer End." });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkLost(string id, string? reason)
        {
            if (string.IsNullOrWhiteSpace(id))
                return Json(new { success = false, message = "Invalid enquiry ID." });

            var lead = await _context.Set<LeadViewModel>().FirstOrDefaultAsync(l => l.RecordId == id);
            if (lead == null)
                return Json(new { success = false, message = "Enquiry not found." });

            string currentStage = (lead.Stage ?? "").Trim();
            if (currentStage.Equals("Converted to Order", StringComparison.OrdinalIgnoreCase) ||
                currentStage.Equals("Converted", StringComparison.OrdinalIgnoreCase))
            {
                return Json(new { success = false, message = "Cannot mark a 'Converted to Order' enquiry as Lost." });
            }

            if (!currentStage.Equals("Lost", StringComparison.OrdinalIgnoreCase))
            {
                lead.PreviousStage = string.IsNullOrWhiteSpace(lead.Stage) ? "Open" : lead.Stage;
                lead.Stage = "Lost";
                lead.ModifiedTime = DateTime.Now;

                string remarkText = string.IsNullOrWhiteSpace(reason)
                    ? "Enquiry marked as Lost."
                    : $"Enquiry marked as Lost. Reason: {reason.Trim()}";

                _context.Remarks.Add(new Remark
                {
                    EnquiryId = lead.RecordId,
                    Remarks = remarkText,
                    CreatedBy = User.Identity?.Name ?? "System",
                    CreatedAt = DateTime.Now
                });

                await _context.SaveChangesAsync();
            }

            return Json(new { success = true, message = "Enquiry marked as Lost." });
        }

        // ==========================================
        // 2. UNIFIED CREATE & EDIT (GET & POST)
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> Create(string? id, int? salesCallId, bool createOrder = false)
        {
            bool isEdit = !string.IsNullOrWhiteSpace(id);
            LeadViewModel model;

            if (isEdit)
            {
                var existing = await _context.Set<LeadViewModel>()
                    .FirstOrDefaultAsync(l => l.RecordId == id);

                if (existing == null) return NotFound();
                model = existing;

                // Resolve saved Sales Person name from LeadOwnerId
                if (!string.IsNullOrWhiteSpace(model.LeadOwnerId))
                {
                    var owner = await _context.Users
                        .FirstOrDefaultAsync(u => u.RecordId != null && u.RecordId.Trim() == model.LeadOwnerId.Trim());
                    model.SalesPersonName = owner != null
                        ? $"{owner.FirstName} {owner.LastName}".Trim()
                        : model.LeadOwnerId;
                }

                // Load existing Enquiry Items and serialize for JS hydration
                var savedItems = await _context.Set<SalesCallEnquiryItem>()
                    .AsNoTracking()
                    .Where(i => i.EnquiryRecordId == model.RecordId)
                    .OrderBy(i => i.Id)
                    .Select(i => new
                    {
                        seriesId = i.SeriesId,
                        seriesName = i.SeriesName ?? "",
                        brandName = i.BrandName ?? "",
                        isbn = i.Isbn ?? "",
                        titleName = i.Title ?? "",
                        coverImageUrl = i.CoverImageUrl ?? "",
                        qty = i.Quantity,
                        customPrice = i.CustomPrice,
                        customRemark = i.CustomRemark ?? ""
                    })
                    .ToListAsync();

                model.EnquiryTitlesJson = JsonSerializer.Serialize(savedItems);
            }
            else
            {
                model = new LeadViewModel
                {
                    RecordId = Guid.NewGuid().ToString(),
                    EnquiryId = "ENQ-" + DateTime.Now.ToString("yyyyMMddHHmmss"),
                    SalesCallId = salesCallId,
                    Stage = "Open",
                    Currency = "INR",
                    EnquiryDate = DateTime.Today,
                    Deadline = null,
                    Source = salesCallId.HasValue ? "Sales Call" : "",
                    EnquiryTitlesJson = "[]"
                };

                if (User.Identity != null && User.Identity.IsAuthenticated)
                {
                    var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim();
                    model.LeadOwnerId = currentUserId;

                    var user = !string.IsNullOrEmpty(currentUserId)
                        ? await _context.Users.FirstOrDefaultAsync(u => u.RecordId != null && u.RecordId.Trim() == currentUserId)
                        : null;

                    model.SalesPersonName = user != null
                        ? $"{user.FirstName} {user.LastName}".Trim()
                        : (User.Identity.Name ?? currentUserId ?? "Logged-in User");
                }

                if (salesCallId.HasValue)
                {
                    var salesCall = await _context.Salescall.FirstOrDefaultAsync(s => s.Id == salesCallId.Value);
                    if (salesCall != null)
                    {
                        model.AccountNameId = salesCall.AccountName;
                        model.CallType = salesCall.CallType;
                        model.LastSalesCallDate = salesCall.CallDateTime;
                        model.LastCallRemark = salesCall.Remarks;
                    }
                }
            }

            ViewBag.IsEdit = isEdit;
            ViewBag.CreateOrderMode = isEdit && createOrder;
            PopulateDropdowns(model);
            return View(model);
        }

        [HttpGet]
        public IActionResult Edit(string id, bool createOrder = false)
        {
            if (string.IsNullOrEmpty(id)) return NotFound();
            return RedirectToAction(nameof(Create), new { id, createOrder });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(LeadViewModel model)
        {
            // Relax validation on optional fields
            ModelState.Remove(nameof(model.Remarks));
            ModelState.Remove(nameof(model.ContactNameId));
            ModelState.Remove(nameof(model.EnquiryTitlesJson));
            ModelState.Remove(nameof(model.EventName));
            ModelState.Remove(nameof(model.Source));
            ModelState.Remove(nameof(model.Nature));
            ModelState.Remove(nameof(model.Deadline));

            var existingLead = !string.IsNullOrWhiteSpace(model.RecordId)
                ? await _context.Set<LeadViewModel>().FirstOrDefaultAsync(l => l.RecordId == model.RecordId)
                : null;

            bool isEdit = existingLead != null;

            if (string.IsNullOrWhiteSpace(model.AccountNameId))
                ModelState.AddModelError(nameof(model.AccountNameId), "Customer Name is mandatory.");

            // Remark is mandatory on Create, optional on Edit
            if (!isEdit && string.IsNullOrWhiteSpace(model.InitialRemark))
                ModelState.AddModelError(nameof(model.InitialRemark), "Remark is mandatory.");

            var items = new List<EnquiryTitleItem>();
            if (!string.IsNullOrWhiteSpace(model.EnquiryTitlesJson))
            {
                try
                {
                    items = JsonSerializer.Deserialize<List<EnquiryTitleItem>>(
                        model.EnquiryTitlesJson,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new List<EnquiryTitleItem>();
                }
                catch
                {
                    items = new List<EnquiryTitleItem>();
                }
            }

            if (ModelState.IsValid)
            {
                try
                {
                    string currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim() ?? "";
                    var currentUser = !string.IsNullOrEmpty(currentUserId)
                        ? await _context.Users.FirstOrDefaultAsync(u => u.RecordId != null && u.RecordId.Trim() == currentUserId)
                        : null;

                    string createdByName = currentUser != null
                        ? $"{currentUser.FirstName} {currentUser.LastName}".Trim()
                        : (User.Identity?.Name ?? "System");

                    decimal calculatedValue = items.Any()
                        ? items.Sum(i => (i.Qty > 0 ? i.Qty : 0) * i.CustomPrice)
                        : (model.EnquiryValue ?? 0m);

                    DateTime resolvedEnquiryDate = model.EnquiryDate ?? DateTime.Today;
                    DateTime resolvedDeadline = model.Deadline ?? resolvedEnquiryDate.AddDays(60);
                    string targetRecordId;

                    if (isEdit)
                    {
                        // UPDATE EXISTING ENQUIRY
                        existingLead!.AccountNameId = model.AccountNameId;
                        existingLead.Nature = model.Nature;
                        existingLead.Stage = string.IsNullOrWhiteSpace(model.Stage) ? existingLead.Stage : model.Stage;
                        existingLead.EnquiryDate = resolvedEnquiryDate;
                        existingLead.Deadline = resolvedDeadline;
                        existingLead.Source = model.Source;
                        existingLead.EventName = model.Source == "Event" ? model.EventName : null;
                        existingLead.Currency = model.Currency ?? "INR";
                        existingLead.EnquiryValue = calculatedValue;
                        existingLead.ModifiedTime = DateTime.Now;

                        targetRecordId = existingLead.RecordId;

                        // Append new remark to Remarks table only if user entered one
                        if (!string.IsNullOrWhiteSpace(model.InitialRemark))
                        {
                            _context.Remarks.Add(new Remark
                            {
                                EnquiryId = targetRecordId,
                                Remarks = model.InitialRemark.Trim(),
                                CreatedBy = createdByName,
                                CreatedAt = DateTime.Now
                            });
                        }

                        // Replace old enquiry items with current selection
                        var oldItems = await _context.Set<SalesCallEnquiryItem>()
                            .Where(i => i.EnquiryRecordId == targetRecordId)
                            .ToListAsync();

                        if (oldItems.Any())
                            _context.Set<SalesCallEnquiryItem>().RemoveRange(oldItems);
                    }
                    else
                    {
                        // INSERT NEW ENQUIRY
                        model.RecordId = string.IsNullOrWhiteSpace(model.RecordId) ? Guid.NewGuid().ToString() : model.RecordId;
                        model.Stage = "Open";
                        model.Remarks = null;
                        model.LeadOwnerId = currentUserId;
                        model.EnquiryDate = resolvedEnquiryDate;
                        model.Deadline = resolvedDeadline;
                        model.EventName = model.Source == "Event" ? model.EventName : null;
                        model.EnquiryValue = calculatedValue;
                        model.CreatedTime = DateTime.Now;
                        model.ModifiedTime = DateTime.Now;

                        _context.Set<LeadViewModel>().Add(model);
                        targetRecordId = model.RecordId;

                        _context.Remarks.Add(new Remark
                        {
                            EnquiryId = targetRecordId,
                            Remarks = model.InitialRemark!.Trim(),
                            CreatedBy = createdByName,
                            CreatedAt = DateTime.Now
                        });
                    }

                    // Save current items (Create & Edit)
                    foreach (var item in items)
                    {
                        _context.Set<SalesCallEnquiryItem>().Add(new SalesCallEnquiryItem
                        {
                            SalesCallId = isEdit ? existingLead!.SalesCallId : model.SalesCallId,
                            EnquiryRecordId = targetRecordId,
                            SeriesId = item.SeriesId,
                            BrandName = item.BrandName,
                            SeriesName = item.SeriesName,
                            Title = item.TitleName,
                            Isbn = item.Isbn,
                            CoverImageUrl = item.CoverImageUrl,
                            Quantity = item.Qty > 0 ? item.Qty : 0,
                            CustomPrice = item.CustomPrice,
                            OfferedPrice = item.CustomPrice,
                            CustomRemark = string.IsNullOrWhiteSpace(item.CustomRemark) ? null : item.CustomRemark.Trim(),
                            CreatedTime = DateTime.Now
                        });
                    }

                    await _context.SaveChangesAsync();

                    TempData["SuccessMessage"] = isEdit
                        ? $"Enquiry {existingLead!.EnquiryId} updated successfully!"
                        : $"Enquiry {model.EnquiryId} created successfully!";
                    return RedirectToAction(nameof(Create), new { id = targetRecordId });
                }
                catch (Exception ex)
                {
                    TempData["ErrorMessage"] = "Database error: " + (ex.InnerException?.Message ?? ex.Message);
                }
            }
            else
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Where(m => !string.IsNullOrWhiteSpace(m));
                TempData["ErrorMessage"] = string.Join(" | ", errors);
            }

            ViewBag.IsEdit = isEdit;
            if (string.IsNullOrWhiteSpace(model.SalesPersonName))
                model.SalesPersonName = User.Identity?.Name ?? "";

            PopulateDropdowns(model);
            return View(model);
        }

        [HttpGet]
        public async Task<IActionResult> GetEnquiryApiData()
        {
            try
            {
                using var handler = new System.Net.Http.HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = (_, _, _, _) => true
                };
                using var client = new System.Net.Http.HttpClient(handler)
                {
                    Timeout = TimeSpan.FromSeconds(30)
                };
                client.DefaultRequestHeaders.Add("X-Api-Key", "PEMS_SALESONE_SYNC_2026");

                var url = "http://192.168.0.88:8080/api/marketing/salesone-catalogue";
                var response = await client.GetAsync(url);
                var body = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                {
                    return Content(body, "application/json");
                }

                return StatusCode((int)response.StatusCode, new
                {
                    message = $"PEMS returned HTTP {(int)response.StatusCode} from {url}. {(string.IsNullOrWhiteSpace(body) ? "" : body.Substring(0, Math.Min(body.Length, 200)))}"
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { message = $"Cannot reach PEMS API: {ex.InnerException?.Message ?? ex.Message}" });
            }
        }

        private static readonly System.Net.Http.HttpClient _pemsImgClient = new System.Net.Http.HttpClient(
    new System.Net.Http.HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (_, _, _, _) => true
    })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        [HttpGet]
        [ResponseCache(Duration = 3600, VaryByQueryKeys = new[] { "url" })]
        public async Task<IActionResult> PemsImage(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return NotFound();

            // Allow PEMS asset URLs regardless of http/https or port
            if (!uri.AbsolutePath.Contains("/Marketing/GetAssetFile", StringComparison.OrdinalIgnoreCase))
                return NotFound();

            try
            {
                using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, uri);
                req.Headers.Add("X-Api-Key", "PEMS_SALESONE_SYNC_2026");

                using var res = await _pemsImgClient.SendAsync(req);
                if (!res.IsSuccessStatusCode) return NotFound();

                var contentType = res.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
                if (contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
                    return NotFound();

                var bytes = await res.Content.ReadAsByteArrayAsync();
                return File(bytes, contentType);
            }
            catch
            {
                return NotFound();
            }
        }

      
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, LeadViewModel model)
        {
            if (id != model.RecordId) return NotFound();

            if (ModelState.IsValid)
            {
                try
                {
                    model.ModifiedTime = DateTime.Now;

                    _context.Update(model);
                    await _context.SaveChangesAsync();

                    // Handle updating of EnquiryTitlesJson child records here if applicable

                    TempData["SuccessMessage"] = "Enquiry updated successfully!";
                    return RedirectToAction(nameof(Index));
                }
                catch (Exception ex)
                {
                    ModelState.AddModelError("", "Database error occurred: " + (ex.InnerException?.Message ?? ex.Message));
                }
            }

            PopulateDropdowns(model);
            return View(model);
        }

       

        [HttpGet]
        public JsonResult GetContactsByAccount(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName)) return Json(new List<string>());

            var account = _context.Account.FirstOrDefault(a => a.AccountName.ToLower() == accountName.Trim().ToLower());
            if (account == null) return Json(new List<string>());

            string accountIdString = account.AccountId.ToString();
            string accountRecordId = account.RecordId ?? "";

            var contacts = _context.Contacts
                .Where(c => c.AccountNameId == accountIdString ||
                            (!string.IsNullOrEmpty(accountRecordId) && c.AccountNameId == accountRecordId) ||
                            c.AccountName == account.AccountName)
                .Select(c => (c.FirstName + " " + c.LastName).Trim())
                .Distinct()
                .ToList();

            return Json(contacts);
        }

        [HttpPost]
        public IActionResult ParseTitlesFile(IFormFile uploadFile)
        {
            if (uploadFile == null || uploadFile.Length == 0)
                return Json(new { success = false, message = "Please select a valid file." });

            try
            {
                var titles = new List<EnquiryTitleItem>();
                using (var reader = new StreamReader(uploadFile.OpenReadStream()))
                {
                    var config = new CsvConfiguration(CultureInfo.InvariantCulture)
                    {
                        HasHeaderRecord = true,
                        MissingFieldFound = null,
                        HeaderValidated = null
                    };

                    using (var csv = new CsvReader(reader, config))
                    {
                        var records = csv.GetRecords<dynamic>().ToList();
                        foreach (var row in records)
                        {
                            var rowDict = (IDictionary<string, object>)row;

                            string isbn = GetDictValue(rowDict, "ISBN", "Isbn", "Barcode");
                            string title = GetDictValue(rowDict, "Title", "Title Name", "Book");
                            int.TryParse(GetDictValue(rowDict, "Qty", "Quantity"), out int qty);
                            decimal.TryParse(GetDictValue(rowDict, "Custom Price", "Net Price", "Price", "NetPrice"), out decimal price);

                            string remark = GetDictValue(rowDict, "Custom Remark", "Remark", "Remarks").Trim();

                            if (!string.IsNullOrWhiteSpace(isbn) || !string.IsNullOrWhiteSpace(title))
                            {
                                titles.Add(new EnquiryTitleItem
                                {
                                    Isbn = isbn ?? "",
                                    TitleName = title ?? "",
                                    SeriesName = "Excel Upload",
                                    Qty = qty > 0 ? qty : 1,
                                    CustomPrice = price,
                                    CustomRemark = remark
                                });
                            }
                        }
                    }
                }
                return Json(new { success = true, data = titles });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Error parsing file: " + ex.Message });
            }
        }

        private string GetDictValue(IDictionary<string, object> dict, params string[] keys)
        {
            foreach (var key in keys)
            {
                var match = dict.Keys.FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));
                if (match != null && dict[match] != null) return dict[match].ToString();
            }
            return "";
        }

        // ==========================================
        // 5. CSV LEAD EXPORT IMPORTER (Adapted for new Architecture)
        // ==========================================
        [HttpPost]
        public async Task<IActionResult> ImportCsv(IFormFile uploadFile)
        {
            if (uploadFile != null && uploadFile.Length > 0)
            {
                try
                {
                    using (var reader = new StreamReader(uploadFile.OpenReadStream()))
                    {
                        var csvConfig = new CsvConfiguration(CultureInfo.InvariantCulture)
                        {
                            HeaderValidated = null,
                            MissingFieldFound = null,
                            Delimiter = ",",
                            IgnoreBlankLines = true
                        };

                        using (var csv = new CsvReader(reader, csvConfig))
                        {
                            csv.Context.RegisterClassMap<CsvLeadImportMap>();
                            var importedRecords = csv.GetRecords<CsvLeadImport>().ToList();
                            var validLeadsToInsert = new List<LeadViewModel>();
                            int skippedRows = 0;

                            foreach (var record in importedRecords)
                            {
                                string contactName = $"{record.FirstName} {record.LastName}".Trim();
                                string accountName = record.Company;

                                if (string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(record.LeadOwnerId))
                                {
                                    skippedRows++;
                                    continue;
                                }

                                var newEnquiry = new LeadViewModel
                                {
                                    RecordId = string.IsNullOrWhiteSpace(record.RecordId) ? Guid.NewGuid().ToString() : record.RecordId,
                                    EnquiryId = "ENQ-" + Guid.NewGuid().ToString().Substring(0, 8).ToUpper(),
                                    LeadOwnerId = record.LeadOwnerId,
                                    AccountNameId = accountName,
                                    ContactNameId = contactName,
                                    EnquiryType = record.LeadSource, // Mapping LeadSource to EnquiryType for backwards compat
                                    Stage = "Open",
                                    Currency = "INR",
                                    CreatedTime = DateTime.Now,
                                    ModifiedTime = DateTime.Now
                                };

                                validLeadsToInsert.Add(newEnquiry);
                            }

                            if (validLeadsToInsert.Any())
                            {
                                _context.AddRange(validLeadsToInsert);
                                await _context.SaveChangesAsync();

                                string msg = $"Successfully imported {validLeadsToInsert.Count} enquiries into the CRM!";
                                if (skippedRows > 0) msg += $" (Skipped {skippedRows} rows missing Company or Owner ID).";
                                TempData["SuccessMessage"] = msg;
                            }
                            else
                            {
                                TempData["ErrorMessage"] = "Upload failed. No valid rows were found in the CSV.";
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    TempData["ErrorMessage"] = $"Import Error: {ex.Message}";
                }
            }
            else
            {
                TempData["ErrorMessage"] = "Please select a valid CSV file to upload.";
            }

            return RedirectToAction(nameof(Index));
        }

        private class CsvLeadImport
        {
            public string RecordId { get; set; }
            public string LeadOwnerId { get; set; }
            public string Company { get; set; }
            public string FirstName { get; set; }
            public string LastName { get; set; }
            public string LeadSource { get; set; }
        }

        private sealed class CsvLeadImportMap : ClassMap<CsvLeadImport>
        {
            public CsvLeadImportMap()
            {
                Map(m => m.RecordId).Name("Record Id").Optional();
                Map(m => m.LeadOwnerId).Name("Lead Owner.id").Optional();
                Map(m => m.Company).Name("Company").Optional();
                Map(m => m.FirstName).Name("First Name").Optional();
                Map(m => m.LastName).Name("Last Name").Optional();
                Map(m => m.LeadSource).Name("Lead Source").Optional();
            }
        }

        // ==========================================
        // 6. VIEW HELPERS
        // ==========================================
        private void PopulateDropdowns(LeadViewModel model)
        {
            model.AccountsList = GetRealAccounts();

            model.EnquiryTypesList = new List<SelectListItem> {
                new SelectListItem { Value = "OEM", Text = "OEM" },
                new SelectListItem { Value = "White Labeling", Text = "White Labeling" },
                new SelectListItem { Value = "Distribution", Text = "Distribution" }
            };

            model.NaturesList = new List<SelectListItem> {
                new SelectListItem { Value = "Hot", Text = "Hot" },
                new SelectListItem { Value = "Warm", Text = "Warm" },
                new SelectListItem { Value = "Cold", Text = "Cold" }
            };

            model.StatusList = new List<SelectListItem> {
                new SelectListItem { Value = "Open", Text = "Open" },
                new SelectListItem { Value = "In Working", Text = "In Working" },
                new SelectListItem { Value = "Closed - Won", Text = "Closed - Won" },
                new SelectListItem { Value = "Closed - Lost", Text = "Closed - Lost" }
            };

            model.CurrencyList = new List<SelectListItem> {
                new SelectListItem { Value = "INR", Text = "INR (₹)" },
                new SelectListItem { Value = "USD", Text = "USD ($)" },
                new SelectListItem { Value = "EUR", Text = "EUR (€)" },
                new SelectListItem { Value = "GBP", Text = "GBP (£)" }
            };

            ViewBag.OwnerList = GetRealUsers();
        }

        private IEnumerable<SelectListItem> GetRealUsers()
        {
            try
            {
                return _context.Users.Select(u => new SelectListItem
                {
                    Value = u.RecordId.ToString(),
                    Text = u.FirstName + " " + u.LastName
                }).ToList();
            }
            catch
            {
                return new List<SelectListItem> { new SelectListItem { Value = "1", Text = "System Admin" } };
            }
        }

        private IEnumerable<SelectListItem> GetRealAccounts()
        {
            try
            {
                return _context.Account.Select(a => new SelectListItem
                {
                    Value = a.AccountName,
                    Text = a.AccountName
                }).ToList();
            }
            catch
            {
                return new List<SelectListItem> { new SelectListItem { Value = "Default Account", Text = "Default Account" } };
            }
        }

        public class CreateOrderFromEnquiryRequest
        {
            public string RecordId { get; set; } = "";
            public string AccountNameId { get; set; } = "";
            public string? Nature { get; set; }
            public string? Source { get; set; }
            public string? EventName { get; set; }
            public string? Currency { get; set; }
            public DateTime? EnquiryDate { get; set; }
            public DateTime? Deadline { get; set; }
            public List<EnquiryTitleItem> Items { get; set; } = new();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateOrderInBc([FromBody] CreateOrderFromEnquiryRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.RecordId))
                return Json(new { success = false, message = "Invalid enquiry reference." });

            if (req.Items == null || !req.Items.Any())
                return Json(new { success = false, message = "Please select at least one item to create an Order on HO." });

            var lead = await _context.Set<LeadViewModel>().FirstOrDefaultAsync(l => l.RecordId == req.RecordId);
            if (lead == null)
                return Json(new { success = false, message = "Enquiry not found." });

            string customerName = !string.IsNullOrWhiteSpace(req.AccountNameId) ? req.AccountNameId.Trim() : (lead.AccountNameId ?? "").Trim();
            if (string.IsNullOrWhiteSpace(customerName))
                return Json(new { success = false, message = "Customer Name is required." });

            // 1. Resolve Account & BC Customer No.
            var account = await _context.Account.FirstOrDefaultAsync(a =>
                a.AccountName != null && a.AccountName.Trim().ToLower() == customerName.ToLower());

            string? bcCustomerNo = !string.IsNullOrWhiteSpace(account?.BCAccountNo)
                ? account!.BCAccountNo.Trim()
                : account?.ERPCustomerCode?.Trim();

            if (string.IsNullOrWhiteSpace(bcCustomerNo))
            {
                return Json(new
                {
                    success = false,
                    message = $"Customer '{customerName}' does not have a BC Account No. Please activate or sync this customer in Business Central first."
                });
            }

            // 2. Validate items (Last 5 digits of ISBN + Qty > 0)
            var preparedLines = new List<(EnquiryTitleItem Item, string ItemNo, int Qty)>();
            foreach (var item in req.Items)
            {
                string digitsOnly = new string((item.Isbn ?? "").Where(char.IsLetterOrDigit).ToArray());
                if (digitsOnly.Length < 5)
                    return Json(new { success = false, message = $"Invalid ISBN '{item.Isbn}' for '{item.TitleName}'. At least 5 characters are required." });

                if (item.Qty <= 0)
                    return Json(new { success = false, message = $"Quantity must be greater than 0 for ISBN '{item.Isbn}' ({item.TitleName})." });

                string last5 = digitsOnly.Substring(digitsOnly.Length - 5);
                preparedLines.Add((item, last5, item.Qty));
            }

            // 3. Configure BC HTTP Client (Dev URL — move to appsettings.json when switching to prod)
            const string bcBaseUrl = "http://erp-dev.bjain.com:1215/AUGUST-BC250/ODataV4/Company('B.%20Jain%20Publishers%20Pvt.%20Ltd.')";
            string headerUrl = $"{bcBaseUrl}/SalesOrder_Header_API";
            string lineUrl = $"{bcBaseUrl}/SalesOrder_Line_API";

            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, _, _, _) => true
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(2) };

            var base64Auth = Convert.ToBase64String(Encoding.ASCII.GetBytes("bjain\\bjainapi:Pass@2025"));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", base64Auth);
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            // 4. POST HEADER TO BC
            string bcSoNo;
            DateTime bcDocDate = DateTime.Today;
            string bcStatus = "Open";

            try
            {
                var headerPayload = new
                {
                    Document_Type = "Order",
                    Sell_to_Customer_No = bcCustomerNo
                };

                var headerContent = new StringContent(JsonSerializer.Serialize(headerPayload), Encoding.UTF8, "application/json");
                var headerResp = await client.PostAsync(headerUrl, headerContent);
                var headerBody = await headerResp.Content.ReadAsStringAsync();

                if (!headerResp.IsSuccessStatusCode)
                {
                    return Json(new { success = false, message = $"BC Header API Error ({(int)headerResp.StatusCode}): {ExtractBcError(headerBody)}" });
                }

                using var doc = JsonDocument.Parse(headerBody);
                var root = doc.RootElement;

                bcSoNo = root.TryGetProperty("No", out var noEl) ? (noEl.GetString() ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(bcSoNo))
                    return Json(new { success = false, message = "BC created the header but did not return an Order No." });

                if (root.TryGetProperty("Document_Date", out var dtEl) && DateTime.TryParse(dtEl.GetString(), out var parsedDt))
                    bcDocDate = parsedDt;

                if (root.TryGetProperty("Status", out var stEl) && !string.IsNullOrWhiteSpace(stEl.GetString()))
                    bcStatus = stEl.GetString()!;
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = $"Failed to connect to BC Header API: {ex.InnerException?.Message ?? ex.Message}" });
            }

            // 5. POST LINES TO BC
            var syncedLines = new List<(EnquiryTitleItem Item, int BcLineNo, decimal BcUnitPrice)>();
            var lineErrors = new List<string>();
            int lineNoCounter = 10000;

            foreach (var (item, itemNo, qty) in preparedLines)
            {
                try
                {
                    var linePayload = new
                    {
                        Document_Type = "Order",
                        Document_No = bcSoNo,
                        Line_No = lineNoCounter,
                        Type = "Item",
                        No = itemNo,
                        Quantity = qty
                    };

                    var lineContent = new StringContent(JsonSerializer.Serialize(linePayload), Encoding.UTF8, "application/json");
                    var lineResp = await client.PostAsync(lineUrl, lineContent);
                    var lineBody = await lineResp.Content.ReadAsStringAsync();

                    if (!lineResp.IsSuccessStatusCode)
                    {
                        lineErrors.Add($"ISBN {item.Isbn} (Item {itemNo}): {ExtractBcError(lineBody)}");
                        continue;
                    }

                    int createdLineNo = lineNoCounter;
                    decimal unitPrice = item.CustomPrice;

                    using var lDoc = JsonDocument.Parse(lineBody);
                    if (lDoc.RootElement.TryGetProperty("Line_No", out var lnEl) && lnEl.TryGetInt32(out var lnVal))
                        createdLineNo = lnVal;
                    if (lDoc.RootElement.TryGetProperty("Unit_Price", out var upEl) && upEl.TryGetDecimal(out var upVal) && upVal > 0)
                        unitPrice = upVal;

                    syncedLines.Add((item, createdLineNo, unitPrice));
                    lineNoCounter += 10000;
                }
                catch (Exception ex)
                {
                    lineErrors.Add($"ISBN {item.Isbn} (Item {itemNo}): {ex.Message}");
                }
            }

            if (!syncedLines.Any())
            {
                return Json(new
                {
                    success = false,
                    message = $"BC Order Header {bcSoNo} was created, but all order lines failed: " + string.Join(" | ", lineErrors)
                });
            }

            // 6. SYNC & CREATE ORDER + LINES IN SALESONE
            try
            {
                string currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim() ?? "";
                var currentUser = !string.IsNullOrEmpty(currentUserId)
                    ? await _context.Users.FirstOrDefaultAsync(u => u.RecordId != null && u.RecordId.Trim() == currentUserId)
                    : null;
                string createdByName = currentUser != null
                    ? $"{currentUser.FirstName} {currentUser.LastName}".Trim()
                    : (User.Identity?.Name ?? "System");

                decimal totalOrderValue = syncedLines.Sum(x => x.Item.Qty * (x.Item.CustomPrice > 0 ? x.Item.CustomPrice : x.BcUnitPrice));

                // Create SalesONE Order
                var newOrder = new OrderManagementViewModel
                {
                    RecordId = Guid.NewGuid().ToString(),
                    OrderId = $"ORD-BC-{DateTime.Now:yyMMddHHmm}-{Random.Shared.Next(100, 999)}",
                    SalesCallId = lead.SalesCallId,
                    AccountNameId = customerName,
                    ContactNameId = lead.ContactNameId,
                    OrderType = lead.EnquiryType,
                    Stage = bcStatus,
                    OrderValue = totalOrderValue,
                    Currency = string.IsNullOrWhiteSpace(req.Currency) ? (lead.Currency ?? "INR") : req.Currency,
                    CommercialTerms = lead.CommercialTerms,
                    BcSoNo = bcSoNo,
                    BcSoDate = bcDocDate,
                    TitleStatus = "Open",
                    OrderManagementOwnerId = !string.IsNullOrWhiteSpace(lead.LeadOwnerId) ? lead.LeadOwnerId : currentUserId,
                    CreatedTime = DateTime.Now,
                    ModifiedTime = DateTime.Now
                };
                _context.Set<OrderManagementViewModel>().Add(newOrder);

                // Update Enquiry status & latest values
                lead.AccountNameId = customerName;
                lead.Nature = req.Nature ?? lead.Nature;
                lead.Source = req.Source ?? lead.Source;
                lead.EventName = req.Source == "Event" ? req.EventName : null;
                lead.Currency = newOrder.Currency;
                lead.EnquiryDate = req.EnquiryDate ?? lead.EnquiryDate;
                lead.Deadline = req.Deadline ?? lead.Deadline;
                lead.EnquiryValue = totalOrderValue;
                lead.Stage = "Converted to Order";
                lead.ModifiedTime = DateTime.Now;

                // Replace Enquiry items with synced Order items (linked to both Enquiry & Order)
                var oldItems = await _context.Set<SalesCallEnquiryItem>()
                    .Where(i => i.EnquiryRecordId == lead.RecordId)
                    .ToListAsync();
                if (oldItems.Any())
                    _context.Set<SalesCallEnquiryItem>().RemoveRange(oldItems);

                foreach (var (item, bcLineNo, bcUnitPrice) in syncedLines)
                {
                    _context.Set<SalesCallEnquiryItem>().Add(new SalesCallEnquiryItem
                    {
                        SalesCallId = lead.SalesCallId,
                        EnquiryRecordId = lead.RecordId,
                        OrderRecordId = newOrder.RecordId,
                        BcSoNo = bcSoNo,
                        BcLineNo = bcLineNo,
                        SeriesId = item.SeriesId,
                        BrandName = item.BrandName,
                        SeriesName = item.SeriesName,
                        Title = item.TitleName,
                        Isbn = item.Isbn,
                        CoverImageUrl = item.CoverImageUrl,
                        Quantity = item.Qty,
                        CustomPrice = item.CustomPrice > 0 ? item.CustomPrice : bcUnitPrice,
                        OfferedPrice = bcUnitPrice,
                        CustomRemark = string.IsNullOrWhiteSpace(item.CustomRemark) ? null : item.CustomRemark.Trim(),
                        CreatedTime = DateTime.Now
                    });
                }

                // Log Remarks on both Enquiry and Order
                _context.Remarks.Add(new Remark
                {
                    EnquiryId = lead.RecordId,
                    Remarks = $"Converted to BC Sales Order {bcSoNo} ({syncedLines.Count} item(s)).",
                    CreatedBy = createdByName,
                    CreatedAt = DateTime.Now
                });

                _context.Remarks.Add(new Remark
                {
                    OrderId = newOrder.RecordId,
                    Remarks = $"Created from Enquiry {lead.EnquiryId} — BC Order No: {bcSoNo}.",
                    CreatedBy = createdByName,
                    CreatedAt = DateTime.Now
                });

                await _context.SaveChangesAsync();

                string msg = $"Order {bcSoNo} created in BC and synced to SalesONE ({syncedLines.Count} line(s)).";
                if (lineErrors.Any())
                    msg += $" Warning — {lineErrors.Count} line(s) skipped: " + string.Join(" | ", lineErrors);

                TempData["SuccessMessage"] = msg;
                return Json(new
                {
                    success = true,
                    bcSoNo,
                    orderRecordId = newOrder.RecordId,
                    message = msg,
                    redirectUrl = Url.Action("Create", "Lead", new { id = lead.RecordId })
                });
            }
            catch (Exception ex)
            {
                return Json(new
                {
                    success = false,
                    message = $"BC Order {bcSoNo} was created, but SalesONE sync failed: {ex.InnerException?.Message ?? ex.Message}"
                });
            }
        }

        private static string ExtractBcError(string rawBody)
        {
            if (string.IsNullOrWhiteSpace(rawBody)) return "Unknown BC error.";
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                if (doc.RootElement.TryGetProperty("error", out var err) &&
                    err.TryGetProperty("message", out var msg))
                {
                    return msg.GetString() ?? rawBody;
                }
            }
            catch { }
            return rawBody.Length > 250 ? rawBody.Substring(0, 250) : rawBody;
        }


        [HttpGet]
        public IActionResult DownloadItemsTemplate()
        {
            var sb = new StringBuilder();
            sb.AppendLine("ISBN,QTY,Custom Price,Custom Remark");
            sb.AppendLine("9788131900000,10,150.00,Sample remark");
            var bytes = Encoding.UTF8.GetBytes(sb.ToString());
            return File(bytes, "text/csv", "Enquiry_Items_Template.csv");
        }
    }
}