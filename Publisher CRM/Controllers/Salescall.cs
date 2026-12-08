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
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;

namespace Publisher_CRM.Controllers
{
    public class SalesCallController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly string _uploadBasePath = @"C:\CRM_Publisher\SalesCalls";
        private readonly IHierarchyService _hierarchyService;

        // Static HttpClient prevents ERR_HTTP2_PROTOCOL_ERROR port exhaustion
        private static readonly HttpClient _proxyClient = new HttpClient(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true,
            UseProxy = false
        })
        { Timeout = TimeSpan.FromSeconds(15) };

        public SalesCallController(ApplicationDbContext context, IHierarchyService hierarchyService)
        {
            _context = context;
            _hierarchyService = hierarchyService;
        }

        // ==========================================
        // 1. INDEX (LIST VIEW & JSON API)
        // ==========================================
        [HttpGet]
        public IActionResult Index()
        {
            return View();
        }

        [HttpGet]
        public async Task<JsonResult> GetSalesCallsList()
        {
            var usersList = await _context.Users.Where(u => !string.IsNullOrEmpty(u.RecordId)).ToListAsync();
            var query = _context.Set<Salescall>().AsQueryable();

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

                            var allowedRoleNames = allRoles
                                .Where(r => subordinateRoleIds.Contains(r.Id))
                                .Select(r => r.Name)
                                .ToList();

                            var subordinateUserIds = usersList
                                .Where(u => allowedRoleNames.Contains(u.Role))
                                .Select(u => u.RecordId)
                                .ToList();

                            allowedUserIds.AddRange(subordinateUserIds);
                        }
                    }

                    query = query.Where(s => allowedUserIds.Contains(s.Owner));
                }
            }

            var callsData = await query.ToListAsync();

            var remarkCounts = await _context.Remarks
    .Where(r => r.SalesCallId != null)
    .GroupBy(r => r.SalesCallId!.Value)
    .ToDictionaryAsync(g => g.Key, g => g.Count());

            var issueCounts = await _context.RaiseIssues
    .Where(i => i.SalesCallId != null && (i.Status == null || (i.Status != "Resolved" && i.Status != "Closed")))
    .GroupBy(i => i.SalesCallId!.Value)
    .ToDictionaryAsync(g => g.Key, g => g.Count());

            var followUpRecords = await _context.Followups
                .Where(f => f.SalesCallId != null)
                .ToListAsync();

            var followUpCounts = followUpRecords
                .GroupBy(f => f.SalesCallId!.Value)
                .ToDictionary(g => g.Key, g => g.Count());

            var latestFollowUpDates = followUpRecords
                .Where(f => f.FollowUpDate != null)
                .GroupBy(f => f.SalesCallId!.Value)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First().FollowUpDate);



            var calls = callsData.Select(s =>
            {
                var ownerUser = usersList.FirstOrDefault(u => !string.IsNullOrEmpty(s.Owner) && u.RecordId.Trim() == s.Owner.Trim());
                string mappedOwner = ownerUser != null ? $"{ownerUser.FirstName} {ownerUser.LastName}".Trim() : (s.Owner ?? "-");

                var teamUser = usersList.FirstOrDefault(u => !string.IsNullOrEmpty(s.TeamMember) && u.RecordId.Trim() == s.TeamMember.Trim());
                string mappedTeamMember = teamUser != null ? $"{teamUser.FirstName} {teamUser.LastName}".Trim() : (s.TeamMember ?? "-");

                var effectiveFollowUpDate = (latestFollowUpDates.TryGetValue(s.Id, out var latestFDate) ? latestFDate : null)
                    ?? s.FollowUpDate;

                // Inside GetSalesCallsList, update the return new { ... } block to this:
                return new
                {
                    id = s.Id,
                    accountName = s.AccountName ?? "New/Event Customer",
                    callDateTime = s.CallDateTime.ToString("yyyy-MM-dd HH:mm"),
                    owner = mappedOwner,

                    // Core logic fields for UI
                    potentialOrder = s.PotentialOrder,
                    hasOrder = s.HasOrder,
                    followUpDate = s.FollowUpDate.HasValue ? s.FollowUpDate.Value.ToString("yyyy-MM-dd") : null,
                    remarks = s.Remarks ?? "-",

                    // Counters for action badges
                    remarkCount = remarkCounts.TryGetValue(s.Id, out var rCount) ? rCount : 0,
                    issueCount = issueCounts.TryGetValue(s.Id, out var iCount) ? iCount : 0,
                    followUpCount = followUpCounts.TryGetValue(s.Id, out var fCount) ? fCount : 0,

                    // Additional fields for sidebar filtering
                    contacts = s.Contacts ?? "-",
                    eventName = s.EventId != null ? "Event Linked" : "-",
                    callType = s.CallType ?? "-",
                    callSubType = s.CallSubType ?? "-"
                };
            }).ToList();

            return Json(calls);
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

        [HttpGet]
        public async Task<JsonResult> GetAccountDetails(string accountName)
        {
            if (string.IsNullOrEmpty(accountName)) return Json(null);

            var account = await _context.Account.FirstOrDefaultAsync(a => a.AccountName.ToLower() == accountName.Trim().ToLower());
            if (account == null) return Json(null);

            return Json(new
            {
                customerChannel = account.CustomerChannel,
                customerActivity = account.CustomerActivity,
                customerGeography = account.CustomerGeography,
                customerZone = account.CustomerZone,
                customerProductProfile = account.CustomerProductProfile,
                customerRelationship = account.CustomerRelationship
            });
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

        // ==========================================
        // 2. CREATE (GET & POST)
        // ==========================================
        [HttpGet]
        public IActionResult Create()
        {
            var model = new Salescall();

            string currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (User.Identity.IsAuthenticated)
            {
                model.Owner = currentUserId;
            }

            var currentUserInfo = _context.Users.FirstOrDefault(u => u.RecordId == currentUserId);
            ViewBag.IsWholeSalesCall = (currentUserInfo != null && currentUserInfo.SalesCallAssign == "Whole SalesCall");

            var usersFromDbList = _context.Users.Where(u => !string.IsNullOrEmpty(u.RecordId)).ToList();
            ViewBag.OwnerList = usersFromDbList.Select(u => new SelectListItem { Value = u.RecordId.Trim(), Text = $"{u.FirstName} {u.LastName}".Trim() }).ToList();
            ViewBag.Users = usersFromDbList.Select(u => new SelectListItem { Text = $"{u.FirstName} {u.LastName}".Trim(), Value = u.RecordId.Trim() }).ToList();

            ViewBag.Accounts = _context.Account.Select(a => a.AccountName).ToList();
            ViewBag.Events = _context.EventMaster.Select(e => new SelectListItem { Text = e.EventName, Value = e.Id.ToString() }).ToList();
            ViewBag.Contacts = new List<string>();

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
              [FromForm] Salescall model,
              int? EventId,
              string? FollowUpsJson,
              string? RemarksJson,
              List<string> SelectedCallActions,
              List<string> SelectedCustomers,
              List<string> SelectedAssociates)
        {
            bool hasEnquiryAction = SelectedCallActions != null && SelectedCallActions.Contains("Enquiry");
            bool hasOrderAction = SelectedCallActions != null && SelectedCallActions.Contains("Order");

            model.CallSubType = SelectedCallActions != null && SelectedCallActions.Any()
                ? string.Join(", ", SelectedCallActions)
                : null;

            model.AccountName = SelectedCustomers != null && SelectedCustomers.Any()
                ? string.Join(", ", SelectedCustomers)
                : null;

            model.Associates = SelectedAssociates != null && SelectedAssociates.Any()
                ? string.Join(", ", SelectedAssociates)
                : null;

            if (model.CallType != "Physical" || !EventId.HasValue)
            {
                if (string.IsNullOrEmpty(model.AccountName))
                {
                    ModelState.AddModelError("AccountName", "Customer is mandatory unless linking to a Physical Event.");
                }
            }

            if (!hasEnquiryAction && !hasOrderAction)
            {
                ModelState.AddModelError("CallSubType", "Please select at least one Call Action (Enquiry or Order).");
            }

            string currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(model.Owner)) model.Owner = currentUserId;
            string safeOwner = model.Owner ?? "1";

            // Parse multiple follow-ups from JSON
            var followUpEntries = new List<FollowUpItemDto>();
            if (!string.IsNullOrWhiteSpace(FollowUpsJson))
            {
                try
                {
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    followUpEntries = JsonSerializer.Deserialize<List<FollowUpItemDto>>(FollowUpsJson, options) ?? new List<FollowUpItemDto>();
                }
                catch { }
            }

            // 👇 PASTE YOUR REMARK PARSING BLOCK RIGHT HERE
            var remarkEntries = new List<string>();
            if (!string.IsNullOrWhiteSpace(RemarksJson))
            {
                try
                {
                    remarkEntries = JsonSerializer.Deserialize<List<string>>(RemarksJson) ?? new List<string>();
                    remarkEntries = remarkEntries.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).ToList();
                }
                catch { }
            }
            if (!remarkEntries.Any() && !string.IsNullOrWhiteSpace(model.Remarks))
            {
                remarkEntries.Add(model.Remarks.Trim());
            }
            if (remarkEntries.Any())
            {
                model.Remarks = string.Join(" | ", remarkEntries);
            }
            // 👆 END OF BLOCK

            if (!model.FollowUpDate.HasValue && followUpEntries.Any(f => f.followUpDate.HasValue))
            {
                model.FollowUpDate = followUpEntries
                    .Where(f => f.followUpDate.HasValue)
                    .OrderBy(f => f.followUpDate!.Value)
                    .Select(f => f.followUpDate)
                    .FirstOrDefault();
            }

            ModelState.Remove("UploadedFiles");
            ModelState.Remove("SalesCallName");
            ModelState.Remove("AccountName");
            ModelState.Remove("EnquiryItems");
            ModelState.Remove("CallSubType");

            if (ModelState.IsValid)
            {
                try
                {
                    string accountLabel = string.IsNullOrEmpty(model.AccountName) ? "New/Event Customer" : model.AccountName.Split(',')[0];
                    model.SalesCallName = $"{accountLabel} - {DateTime.Now:yyyy-MM-dd HH:mm}";
                    model.EventId = EventId;

                    model.HasOrder = hasOrderAction;
                    model.PotentialOrder = hasEnquiryAction;
                    model.OrderType = null;
                    if (!model.PotentialOrder) model.SampleRequired = false;

                    _context.Salescall.Add(model);
                    await _context.SaveChangesAsync();

                    // 👇 PASTE YOUR REMARK SAVE BLOCK RIGHT HERE
                    if (remarkEntries.Any())
                    {
                        var currentUser = await _context.Users.FirstOrDefaultAsync(u => u.RecordId == currentUserId);
                        string createdByName = currentUser != null
                            ? $"{currentUser.FirstName} {currentUser.LastName}".Trim()
                            : (User.Identity?.Name ?? "System");

                        foreach (var remarkText in remarkEntries)
                        {
                            _context.Remarks.Add(new Remark
                            {
                                SalesCallId = model.Id, // Automatically sets ModuleName = "Sales Call"
                                Remarks = remarkText,
                                CreatedAt = DateTime.Now,
                                CreatedBy = createdByName
                            });
                        }
                        await _context.SaveChangesAsync();
                    }

                    // Save Remark into the Remarks table using the Remark model
                    if (!string.IsNullOrWhiteSpace(model.Remarks))
                    {
                        var currentUser = await _context.Users.FirstOrDefaultAsync(u => u.RecordId == currentUserId);
                        string createdByName = currentUser != null
                            ? $"{currentUser.FirstName} {currentUser.LastName}".Trim()
                            : (User.Identity?.Name ?? "System");

                        _context.Remarks.Add(new Remark
                        {
                            SalesCallId = model.Id, // Automatically sets ModuleName = "Sales Call"
                            Remarks = model.Remarks.Trim(),
                            CreatedAt = DateTime.Now,
                            CreatedBy = createdByName
                        });
                        await _context.SaveChangesAsync();
                    }



                    // Save all added Follow-Ups to Followups table
                    if (followUpEntries.Any())
                    {
                        foreach (var fu in followUpEntries)
                        {
                            if (!fu.followUpDate.HasValue && string.IsNullOrWhiteSpace(fu.remark)) continue;

                            _context.Followups.Add(new Followup
                            {
                                ModuleName = "SalesCall",
                                SalesCallId = model.Id,
                                FollowUpDate = fu.followUpDate,
                                Remark = !string.IsNullOrWhiteSpace(fu.remark)
                                    ? fu.remark.Trim()
                                    : (model.Remarks?.Trim() ?? "Follow-up scheduled")
                            });
                        }
                        await _context.SaveChangesAsync();
                    }

                    // Create Open Orders if Order checkbox was checked
                    if (hasOrderAction && SelectedCustomers != null && SelectedCustomers.Any())
                    {
                        int index = 1;
                        foreach (var customer in SelectedCustomers)
                        {
                            _context.Set<OrderManagementViewModel>().Add(new OrderManagementViewModel
                            {
                                RecordId = Guid.NewGuid().ToString(),
                                OrderId = $"ORD-{DateTime.Now:yyyyMMddHHmmss}-{index++}", // Unique Order No
                                AccountNameId = customer.Trim(),                         // Customer
                                SalesCallId = model.Id,
                                OrderManagementOwnerId = safeOwner,                      // Owner
                                Stage = "Draft",                                         // Order Status = Draft
                                CreatedTime = DateTime.Now,                              // Date and Time
                                ModifiedTime = DateTime.Now
                            });
                        }
                        await _context.SaveChangesAsync();
                    }

                    // Create Open Enquiries/Leads if Enquiry checkbox was checked
                    if (hasEnquiryAction && SelectedCustomers != null && SelectedCustomers.Any())
                    {
                        int index = 1;
                        foreach (var customer in SelectedCustomers)
                        {
                            string cleanCustomer = customer.Trim();

                            var existingLead = await _context.Set<LeadViewModel>()
                                .FirstOrDefaultAsync(l => l.AccountNameId == cleanCustomer && l.SalesCallId == model.Id);

                            if (existingLead == null)
                            {
                                _context.Set<LeadViewModel>().Add(new LeadViewModel
                                {
                                    RecordId = Guid.NewGuid().ToString(),
                                    EnquiryId = $"ENQ-{DateTime.Now:yyyyMMddHHmmss}-{index++}",
                                    AccountNameId = cleanCustomer,                       // Customer
                                    SalesCallId = model.Id,
                                    LeadOwnerId = safeOwner,                             // Owner
                                    Stage = "Draft",                                     // Status = Draft
                                    CreatedTime = DateTime.Now,                          // Created Date and Time
                                    ModifiedTime = DateTime.Now
                                });
                            }
                        }
                        await _context.SaveChangesAsync();
                    }


                    // Update Event count if Physical Event linked
                    if (EventId.HasValue && model.CallType == "Physical")
                    {
                        var existingEvent = await _context.EventMaster.FindAsync(EventId.Value);
                        if (existingEvent != null)
                        {
                            existingEvent.NumberOfCustomerMet += SelectedCustomers?.Count ?? 1;
                            existingEvent.ModifiedBy = User.Identity?.Name ?? "System";
                            _context.EventMaster.Update(existingEvent);
                            await _context.SaveChangesAsync();
                        }
                    }

                    TempData["SuccessMessage"] = "Sales Call processed and routed successfully!";
                    return RedirectToAction(nameof(Index));
                }
                catch (Exception ex)
                {
                    ModelState.AddModelError("", "Database error occurred: " + (ex.InnerException?.Message ?? ex.Message));
                }
            }

            var usersFromDbList = _context.Users.Where(u => !string.IsNullOrEmpty(u.RecordId)).ToList();
            ViewBag.OwnerList = usersFromDbList.Select(u => new SelectListItem { Value = u.RecordId.Trim(), Text = $"{u.FirstName} {u.LastName}".Trim() }).ToList();
            ViewBag.Users = ViewBag.OwnerList;
            ViewBag.Accounts = _context.Account.Select(a => a.AccountName).ToList();
            ViewBag.Events = _context.EventMaster.Select(e => new SelectListItem { Text = e.EventName, Value = e.Id.ToString() }).ToList();

            return View(model);
        }

        public class FollowUpItemDto
        {
            public DateTime? followUpDate { get; set; }
            public string? remark { get; set; }
        }

        // ==========================================
        // 3. EDIT (GET & POST)
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var salesCall = await _context.Salescall.FindAsync(id);
            if (salesCall == null) return NotFound();

            ViewBag.IsWholeSalesCall = true;

            var usersFromDb = _context.Users.Where(u => !string.IsNullOrEmpty(u.RecordId)).ToList();

            ViewBag.OwnerName = usersFromDb.FirstOrDefault(u => u.RecordId.Trim() == salesCall.Owner?.Trim()) is Users ownerUser
                ? $"{ownerUser.FirstName} {ownerUser.LastName}".Trim()
                : salesCall.Owner;

            ViewBag.OwnerList = usersFromDb.Select(u => new SelectListItem
            {
                Text = $"{u.FirstName} {u.LastName}".Trim(),
                Value = u.RecordId.Trim(),
                Selected = (u.RecordId.Trim() == salesCall.Owner?.Trim())
            }).ToList();

            ViewBag.Users = usersFromDb.Select(u => new SelectListItem
            {
                Text = $"{u.FirstName} {u.LastName}".Trim(),
                Value = u.RecordId.Trim()
            }).ToList();

            ViewBag.Accounts = _context.Account.Select(a => a.AccountName).ToList();

            ViewBag.Events = _context.EventMaster.Select(e => new SelectListItem
            {
                Text = e.EventName,
                Value = e.Id.ToString(),
                Selected = (e.Id == salesCall.EventId)
            }).ToList();

            var savedEnquiries = await _context.Set<SalesCallEnquiryItem>()
                .Where(e => e.SalesCallId == salesCall.Id)
                .Select(e => new
                {
                    e.BrandName,
                    e.SeriesName,
                    e.Title,
                    e.Isbn,
                    e.Category,
                    e.Quantity,
                    e.TargetPrice,
                    e.OfferedPrice,
                    e.UnitCost,
                    e.Specification,
                    e.InternalRemark,
                    e.ExternalRemark
                })
                .ToListAsync();

            ViewBag.SavedEnquiriesJson = JsonSerializer.Serialize(savedEnquiries);
            ViewBag.Attachments = await _context.File.Where(f => f.ModuleName == "SalesCall" && f.RecordId == salesCall.Id.ToString()).ToListAsync();

            var followUpHistory = await _context.Followups
                .Where(f => f.SalesCallId == salesCall.Id)
                .OrderByDescending(f => f.Id)
                .ToListAsync();

            ViewBag.FollowUpHistory = followUpHistory;

            ViewBag.RemarkHistory = await _context.Remarks
    .Where(r => r.SalesCallId == salesCall.Id)
    .OrderByDescending(r => r.Id)
    .ToListAsync();

            var latestFollowUp = followUpHistory.FirstOrDefault();
            if (latestFollowUp != null)
            {
                if (!salesCall.FollowUpDate.HasValue)
                    salesCall.FollowUpDate = latestFollowUp.FollowUpDate;

                ViewBag.LatestFollowUpRemark = latestFollowUp.Remark;
            }

            return View(salesCall);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(
              int id,
              [FromForm] Salescall model,
              int? EventId,
              string? FollowUpsJson,
              string? RemarksJson, // 👈 ADD THIS
              List<string> SelectedCallActions,
              List<string> SelectedCustomers,
              List<string> SelectedAssociates)
        {
            if (model == null || id != model.Id) return NotFound();

            bool hasEnquiryAction = SelectedCallActions != null && SelectedCallActions.Contains("Enquiry");
            bool hasOrderAction = SelectedCallActions != null && SelectedCallActions.Contains("Order");

            model.CallSubType = SelectedCallActions != null && SelectedCallActions.Any()
                ? string.Join(", ", SelectedCallActions)
                : null;

            model.AccountName = SelectedCustomers != null && SelectedCustomers.Any()
                ? string.Join(", ", SelectedCustomers)
                : null;

            model.Associates = SelectedAssociates != null && SelectedAssociates.Any()
                ? string.Join(", ", SelectedAssociates)
                : null;

            if (model.CallType != "Physical" || !EventId.HasValue)
            {
                if (string.IsNullOrEmpty(model.AccountName))
                {
                    ModelState.AddModelError("AccountName", "Customer is mandatory unless linking to a Physical Event.");
                }
            }

            if (!hasEnquiryAction && !hasOrderAction)
            {
                ModelState.AddModelError("CallSubType", "Please select at least one Call Action (Enquiry or Order).");
            }

            string currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(model.Owner)) model.Owner = currentUserId;
            string safeOwner = model.Owner ?? "1";

            var followUpEntries = new List<FollowUpItemDto>();
            if (!string.IsNullOrWhiteSpace(FollowUpsJson))
            {
                try
                {
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    followUpEntries = JsonSerializer.Deserialize<List<FollowUpItemDto>>(FollowUpsJson, options) ?? new List<FollowUpItemDto>();
                }
                catch { }
            }

            var remarkEntries = new List<string>();
            if (!string.IsNullOrWhiteSpace(RemarksJson))
            {
                try
                {
                    remarkEntries = JsonSerializer.Deserialize<List<string>>(RemarksJson) ?? new List<string>();
                    remarkEntries = remarkEntries.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).ToList();
                }
                catch { }
            }

            ModelState.Remove("UploadedFiles");
            ModelState.Remove("SalesCallName");
            ModelState.Remove("AccountName");
            ModelState.Remove("EnquiryItems");
            ModelState.Remove("CallSubType");

            if (ModelState.IsValid)
            {
                try
                {
                    var existingCall = await _context.Salescall.FindAsync(id);
                    if (existingCall == null) return NotFound();

                    existingCall.CallDateTime = model.CallDateTime;
                    existingCall.CallType = model.CallType;
                    existingCall.CallSubType = model.CallSubType;
                    existingCall.EventId = EventId;
                    existingCall.Owner = safeOwner;
                    existingCall.Associates = model.Associates;
                    existingCall.AccountName = model.AccountName;
                    existingCall.Remarks = model.Remarks?.Trim();
                    existingCall.HasOrder = hasOrderAction;
                    existingCall.PotentialOrder = hasEnquiryAction;
                    existingCall.OrderType = null;

                    if (followUpEntries.Any(f => f.followUpDate.HasValue))
                    {
                        existingCall.FollowUpDate = followUpEntries
                            .Where(f => f.followUpDate.HasValue)
                            .OrderByDescending(f => f.followUpDate!.Value)
                            .Select(f => f.followUpDate)
                            .FirstOrDefault();
                    }

                    await _context.SaveChangesAsync();

                    // 👇 PASTE YOUR REMARK INSERT BLOCK RIGHT HERE
                    if (remarkEntries.Any())
                    {
                        var currentUser = await _context.Users.FirstOrDefaultAsync(u => u.RecordId == currentUserId);
                        string createdByName = currentUser != null
                            ? $"{currentUser.FirstName} {currentUser.LastName}".Trim()
                            : (User.Identity?.Name ?? "System");

                        foreach (var remarkText in remarkEntries)
                        {
                            _context.Remarks.Add(new Remark
                            {
                                SalesCallId = existingCall.Id, // Automatically sets ModuleName = "Sales Call"
                                Remarks = remarkText,
                                CreatedAt = DateTime.Now,
                                CreatedBy = createdByName
                            });
                        }
                        await _context.SaveChangesAsync();
                    }

                    // Insert all newly added Follow-Ups into Followups table
                    if (followUpEntries.Any())
                    {
                        foreach (var fu in followUpEntries)
                        {
                            if (!fu.followUpDate.HasValue && string.IsNullOrWhiteSpace(fu.remark)) continue;

                            _context.Followups.Add(new Followup
                            {
                                ModuleName = "SalesCall",
                                SalesCallId = existingCall.Id,
                                FollowUpDate = fu.followUpDate,
                                Remark = !string.IsNullOrWhiteSpace(fu.remark)
                                    ? fu.remark.Trim()
                                    : (existingCall.Remarks ?? "Follow-up scheduled")
                            });
                        }
                        await _context.SaveChangesAsync();
                    }

                    // Create Open Orders if Order checkbox is selected
                    if (hasOrderAction && SelectedCustomers != null && SelectedCustomers.Any())
                    {
                        foreach (var customer in SelectedCustomers)
                        {
                            var existing = await _context.Set<OrderManagementViewModel>()
                                .FirstOrDefaultAsync(o => o.AccountNameId == customer && o.SalesCallId == existingCall.Id);

                            if (existing == null)
                            {
                                _context.Set<OrderManagementViewModel>().Add(new OrderManagementViewModel
                                {
                                    RecordId = Guid.NewGuid().ToString(),
                                    OrderId = "ORD-" + DateTime.Now.ToString("yyyyMMddHHmmss"),
                                    AccountNameId = customer,
                                    SalesCallId = existingCall.Id,
                                    OrderManagementOwnerId = safeOwner,
                                    Stage = "Open",
                                    TentativeDispatchDate = DateTime.Now.AddDays(7),
                                    OrderValue = 0m,
                                    Currency = "INR",
                                    CreatedTime = DateTime.Now,
                                    ModifiedTime = DateTime.Now
                                });
                            }
                        }
                        await _context.SaveChangesAsync();
                    }

                    // Create Open Enquiries/Leads if Enquiry checkbox is selected
                    if (hasEnquiryAction && SelectedCustomers != null && SelectedCustomers.Any())
                    {
                        var ownerUser = await _context.Users.FirstOrDefaultAsync(u => u.RecordId == safeOwner);
                        bool isWholeSalesCall = ownerUser != null && ownerUser.SalesCallAssign == "Whole SalesCall";

                        if (!isWholeSalesCall)
                        {
                            foreach (var customer in SelectedCustomers)
                            {
                                var existingLead = await _context.Set<LeadViewModel>()
                                    .FirstOrDefaultAsync(l => l.AccountNameId == customer && l.SalesCallId == existingCall.Id);

                                if (existingLead == null)
                                {
                                    _context.Set<LeadViewModel>().Add(new LeadViewModel
                                    {
                                        RecordId = Guid.NewGuid().ToString(),
                                        EnquiryId = "ENQ-" + DateTime.Now.ToString("yyyyMMddHHmmss"),
                                        AccountNameId = customer,
                                        SalesCallId = existingCall.Id,
                                        LeadOwnerId = safeOwner,
                                        Stage = "Open",
                                        EnquiryType = "Sales Call",
                                        Currency = "INR",
                                        CreatedTime = DateTime.Now,
                                        ModifiedTime = DateTime.Now
                                    });
                                }
                            }
                            await _context.SaveChangesAsync();
                        }
                    }

                    TempData["SuccessMessage"] = "Sales Call updated successfully!";
                    return RedirectToAction(nameof(Index));
                }
                catch (Exception ex)
                {
                    ModelState.AddModelError("", "Database error occurred: " + (ex.InnerException?.Message ?? ex.Message));
                }
            }

            var usersFromDbList = _context.Users.Where(u => !string.IsNullOrEmpty(u.RecordId)).OrderBy(u => u.FirstName).ToList();
            ViewBag.OwnerList = usersFromDbList.Select(u => new SelectListItem { Value = u.RecordId.Trim(), Text = $"{u.FirstName} {u.LastName}".Trim() }).ToList();
            ViewBag.Users = ViewBag.OwnerList;
            ViewBag.Accounts = _context.Account.Where(a => !string.IsNullOrEmpty(a.AccountName)).Select(a => a.AccountName.Trim()).Distinct().OrderBy(a => a).ToList();
            ViewBag.Events = _context.EventMaster.Select(e => new SelectListItem { Text = e.EventName, Value = e.Id.ToString() }).ToList();
            ViewBag.FollowUpHistory = await _context.Followups.Where(f => f.SalesCallId == model.Id).OrderByDescending(f => f.Id).ToListAsync();

            return View(model);
        }

        // ==========================================
        // 4. ATTACHMENT MANAGEMENT & APIs
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> DownloadFile(int id)
        {
            var fileRecord = await _context.File.FindAsync(id);
            if (fileRecord == null || string.IsNullOrEmpty(fileRecord.FilePath) || !System.IO.File.Exists(fileRecord.FilePath))
            {
                return NotFound("File not found on server.");
            }

            var fileBytes = await System.IO.File.ReadAllBytesAsync(fileRecord.FilePath);
            return File(fileBytes, "application/octet-stream", fileRecord.FileName);
        }

        [HttpPost]
        public async Task<JsonResult> DeleteFile(int id)
        {
            try
            {
                var fileRecord = await _context.File.FindAsync(id);
                if (fileRecord == null) return Json(new { success = false, message = "File record not found." });

                if (!string.IsNullOrEmpty(fileRecord.FilePath) && System.IO.File.Exists(fileRecord.FilePath))
                {
                    System.IO.File.Delete(fileRecord.FilePath);
                }

                _context.File.Remove(fileRecord);
                await _context.SaveChangesAsync();

                return Json(new { success = true, message = "File deleted successfully." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Error deleting file: " + ex.Message });
            }
        }

        [HttpGet]
        public async Task<IActionResult> GetMarketingData()
        {
            try
            {
                using (var client = new System.Net.Http.HttpClient())
                {
                    client.Timeout = TimeSpan.FromSeconds(30);
                    var response = await client.GetAsync("http://192.168.0.88:8080/api/marketing/series-and-titles");
                    response.EnsureSuccessStatusCode();

                    var jsonString = await response.Content.ReadAsStringAsync();
                    return Content(jsonString, "application/json");
                }
            }
            catch (System.Exception ex)
            {
                return Json(new { success = false, message = "API Error: " + ex.Message });
            }
        }

        [HttpGet]
        public async Task<IActionResult> GetEnquiryApiData()
        {
            try
            {
                using var client = new HttpClient();
                var response = await client.GetAsync("http://192.168.0.88:8080/api/marketing/series-and-titles");

                if (response.IsSuccessStatusCode)
                {
                    var jsonString = await response.Content.ReadAsStringAsync();
                    return Content(jsonString, "application/json");
                }
                return BadRequest(new { message = "Failed to fetch data from the marketing API." });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { message = ex.Message });
            }
        }

        [HttpGet]
        public async Task<IActionResult> GetExternalImage(string imageUrl)
        {
            if (string.IsNullOrEmpty(imageUrl)) return NotFound();

            try
            {
                var response = await _proxyClient.GetAsync(imageUrl);

                if (response.IsSuccessStatusCode)
                {
                    var fileBytes = await response.Content.ReadAsByteArrayAsync();
                    var contentType = response.Content.Headers.ContentType?.ToString() ?? "image/jpeg";
                    return File(fileBytes, contentType);
                }
                return NotFound();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load image: {ex.Message}");
                return NotFound();
            }
        }

        // ==========================================
        // 5. HELPER QUICK-CREATE LOGIC
        // ==========================================
        [HttpPost]
        public async Task<JsonResult> QuickCreateEvent(string eventName, string accountName)
        {
            if (string.IsNullOrWhiteSpace(eventName)) return Json(new { success = false, message = "Event Name is required." });

            try
            {
                var existingEvent = await _context.EventMaster.FirstOrDefaultAsync(e => e.EventName.ToLower() == eventName.Trim().ToLower());
                if (existingEvent != null) return Json(new { success = true, eventId = existingEvent.Id, eventName = existingEvent.EventName, isDuplicate = true });

                var newEvent = new EventMaster
                {
                    EventName = eventName.Trim(),
                    EventDateFrom = DateTime.Now,
                    EventDateTo = DateTime.Now.AddHours(1),
                    EventLocation = "TBD",
                    SalespersonCode = "TBD",
                    NumberOfCustomerMet = 0,
                    EventStatus = EventStatus.Open,
                    EventMasterOwnerId = User.FindFirstValue(ClaimTypes.NameIdentifier),
                    CreatedBy = User.Identity?.Name ?? "System",
                    ModifiedBy = User.Identity?.Name ?? "System"
                };

                _context.EventMaster.Add(newEvent);
                await _context.SaveChangesAsync();

                return Json(new { success = true, eventId = newEvent.Id, eventName = newEvent.EventName, isDuplicate = false });
            }
            catch (Exception ex)
            {
                string errorMessage = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                return Json(new { success = false, message = "DB Error: " + errorMessage });
            }
        }

        [HttpPost]
        public async Task<JsonResult> QuickCreateContact(string firstName, string lastName, string accountName, string email, string title, string department, string mobile)
        {
            if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName)) return Json(new { success = false, message = "First and Last Name are required." });

            try
            {
                string fullName = $"{firstName.Trim()} {lastName.Trim()}";

                var existingContact = await _context.Contacts
                    .FirstOrDefaultAsync(c => c.FirstName.ToLower() == firstName.Trim().ToLower() &&
                                              c.LastName.ToLower() == lastName.Trim().ToLower() &&
                                              c.AccountName.ToLower() == accountName.Trim().ToLower());

                if (existingContact != null) return Json(new { success = true, contactName = fullName, isDuplicate = true });

                var newContact = new Contact
                {
                    FirstName = firstName.Trim(),
                    LastName = lastName.Trim(),
                    AccountName = accountName.Trim(),
                    Email = email?.Trim(),
                    Title = title?.Trim(),
                    Department = department?.Trim(),
                    Mobile = mobile?.Trim(),
                };

                _context.Contacts.Add(newContact);
                await _context.SaveChangesAsync();

                return Json(new { success = true, contactName = fullName, isDuplicate = false });
            }
            catch (Exception ex)
            {
                string errorMessage = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                return Json(new { success = false, message = "DB Error: " + errorMessage });
            }
        }

        [HttpGet]
        public JsonResult GetUsers()
        {
            var users = _context.Users
                .Where(u => !string.IsNullOrEmpty(u.RecordId))
                .ToList()
                .Select(u => new
                {
                    recordId = u.RecordId.Trim(),
                    fullName = $"{u.FirstName} {u.LastName}".Trim()
                })
                .ToList();

            return Json(users);
        }

        [HttpPost]
        public IActionResult ImportCsv(IFormFile file)
        {
            if (file != null && file.Length > 0)
            {
                try
                {
                    using (var reader = new StreamReader(file.OpenReadStream()))
                    {
                        var csvConfig = new CsvConfiguration(CultureInfo.InvariantCulture)
                        {
                            HeaderValidated = null,
                            MissingFieldFound = null,
                            Delimiter = ",",
                            ShouldSkipRecord = args => args.Row.Parser.Record.All(string.IsNullOrWhiteSpace)
                        };

                        using (var csv = new CsvReader(reader, csvConfig))
                        {
                            var records = csv.GetRecords<Salescall>().ToList();
                            foreach (var record in records)
                            {
                                record.SalesCallName = $"{record.AccountName} - {DateTime.Now:yyyy-MM-dd}";
                            }
                            _context.Salescall.AddRange(records);
                            _context.SaveChanges();
                            TempData["SuccessMessage"] = $"{records.Count} Sales Calls imported successfully!";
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
                TempData["ErrorMessage"] = "Please select a valid CSV file.";
            }

            return RedirectToAction(nameof(Index));
        }
    }

    public class EnquiryPayloadDto
    {
        public string id { get; set; }
        public string brandName { get; set; }
        public string seriesName { get; set; }
        public string title { get; set; }
        public string isbn { get; set; }
        public string category { get; set; }
        public EnquiryDetailsDto enquiryDetails { get; set; }
    }

    public class EnquiryDetailsDto
    {
        public decimal quantity { get; set; }
        public decimal targetPrice { get; set; }
        public decimal offeredPrice { get; set; }
        public decimal unitCost { get; set; }
        public string specification { get; set; }
        public string internalRemark { get; set; }
        public string externalRemark { get; set; }
    }

    public class NumberToStringConverter : System.Text.Json.Serialization.JsonConverter<string>
    {
        public override string Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
        {
            if (reader.TokenType == System.Text.Json.JsonTokenType.Number)
                return reader.GetDecimal().ToString(System.Globalization.CultureInfo.InvariantCulture);

            if (reader.TokenType == System.Text.Json.JsonTokenType.String)
                return reader.GetString();

            return null;
        }

        public override void Write(System.Text.Json.Utf8JsonWriter writer, string value, System.Text.Json.JsonSerializerOptions options)
        {
            writer.WriteStringValue(value);
        }
    }
}
