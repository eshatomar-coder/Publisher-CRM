using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Publisher_CRM.Data;
using Publisher_CRM.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Publisher_CRM.Controllers
{
    public class OrderManagementController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly string _uploadBasePath = @"C:\CRM_Publisher\Orders";

        public OrderManagementController(ApplicationDbContext context)
        {
            _context = context;
        }

        // ==========================================
        // 1. INDEX & API
        // ==========================================
        public IActionResult Index()
        {
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> GetOrdersList()
        {
            var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var userProfile = User.Claims.FirstOrDefault(c => c.Type == "Profile")?.Value;
            var usersList = await _context.Users.Where(u => !string.IsNullOrEmpty(u.RecordId)).ToListAsync();

            var query = _context.Set<OrderManagementViewModel>().AsQueryable();

            if (userProfile != "Administrator" && !string.IsNullOrEmpty(currentUserId))
            {
                query = query.Where(o => o.OrderManagementOwnerId == currentUserId);
            }

            var rawOrders = await query.OrderByDescending(o => o.CreatedTime).ToListAsync();

            var remarkCounts = await _context.Remarks
                .Where(r => r.OrderId != null)
                .GroupBy(r => r.OrderId!)
                .ToDictionaryAsync(g => g.Key, g => g.Count());

            var issueCounts = await _context.RaiseIssues
                .Where(i => i.OrderId != null && (i.Status == null || (i.Status != "Resolved" && i.Status != "Closed")))
                .GroupBy(i => i.OrderId!)
                .ToDictionaryAsync(g => g.Key, g => g.Count());

            // Aggregate No. of Titles & Total Quantity from SalesCallEnquiryItems
            var itemStats = await _context.Set<SalesCallEnquiryItem>()
                .Where(i => i.OrderRecordId != null)
                .GroupBy(i => i.OrderRecordId!)
                .Select(g => new
                {
                    OrderRecordId = g.Key,
                    TitleCount = g.Count(),
                    TotalQty = g.Sum(x => x.Quantity)
                })
                .ToDictionaryAsync(x => x.OrderRecordId);

            // Lookup Account Status by AccountName (adjust a.Status if your Account model uses ApprovalStatus/AccountStatus)
            var accountStatusMap = (await _context.Account
                .Where(a => !string.IsNullOrEmpty(a.AccountName))
                .Select(a => new { Name = a.AccountName!.Trim(), Status = a.Status ?? "Pending" })
                .ToListAsync())
                .GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Status, StringComparer.OrdinalIgnoreCase);

            var result = rawOrders.Select(o =>
            {
                var ownerUser = usersList.FirstOrDefault(u => u.RecordId == o.OrderManagementOwnerId);
                string mappedOwner = ownerUser != null ? $"{ownerUser.FirstName} {ownerUser.LastName}".Trim() : (o.OrderManagementOwnerId ?? "-");

                string accName = (o.AccountNameId ?? "-").Trim();
                string accStatus = accountStatusMap.TryGetValue(accName, out var st) ? st : "-";

                itemStats.TryGetValue(o.RecordId, out var stats);
                string formattedValue = (o.Currency ?? "INR") + " " + (o.OrderValue ?? 0).ToString("0.00");

                return new
                {
                    recordId = o.RecordId,
                    orderId = !string.IsNullOrWhiteSpace(o.BcSoNo) ? o.BcSoNo : (o.OrderId ?? "-"),
                    bcSoNo = o.BcSoNo ?? "",
                    accountName = accName,
                    accountStatus = accStatus,
                    status = o.Stage ?? "Open",
                    owner = mappedOwner,
                    orderDateTime = (o.BcSoDate ?? o.CreatedTime)?.ToString("yyyy-MM-dd HH:mm") ?? "-",
                    noOfTitles = stats?.TitleCount ?? 0,
                    totalQuantity = stats?.TotalQty ?? 0,
                    totalValue = formattedValue,
                    orderValue = formattedValue,
                    hoExpectedDate = o.TentativeDispatchDate.HasValue ? o.TentativeDispatchDate.Value.ToString("yyyy-MM-dd") : "-",
                    dispatchDate = o.TentativeDispatchDate.HasValue ? o.TentativeDispatchDate.Value.ToString("yyyy-MM-dd") : "-",
                    orderPromiseDate = o.PromiseDate.HasValue ? o.PromiseDate.Value.ToString("yyyy-MM-dd") : "-",
                    orderType = o.OrderType ?? "-",
                    remarkCount = remarkCounts.TryGetValue(o.RecordId, out var rCount) ? rCount : 0,
                    issueCount = issueCounts.TryGetValue(o.RecordId, out var iCount) ? iCount : 0
                };
            }).ToList();

            return Json(new { data = result });
        }



        [HttpGet]
        public async Task<JsonResult> GetSalesCallsByAccount(string accountName)
        {
            if (string.IsNullOrEmpty(accountName)) return Json(new List<object>());
            var salesCalls = await _context.Set<Salescall>()
                .Where(s => s.AccountName != null && s.AccountName.Contains(accountName))
                .Select(s => new { value = s.Id.ToString(), text = s.SalesCallName })
                .ToListAsync();
            return Json(salesCalls);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteBulk([FromBody] List<string> recordIds)
        {
            if (recordIds == null || !recordIds.Any())
                return Json(new { success = false, message = "No orders selected." });

            try
            {
                var orders = await _context.Set<OrderManagementViewModel>()
                    .Where(o => recordIds.Contains(o.RecordId))
                    .ToListAsync();

                if (!orders.Any())
                    return Json(new { success = false, message = "Selected orders were not found." });

                var ids = orders.Select(o => o.RecordId).ToList();

                var items = await _context.Set<SalesCallEnquiryItem>()
                    .Where(i => i.OrderRecordId != null && ids.Contains(i.OrderRecordId))
                    .ToListAsync();
                if (items.Any()) _context.Set<SalesCallEnquiryItem>().RemoveRange(items);

                var remarks = await _context.Remarks
                    .Where(r => r.OrderId != null && ids.Contains(r.OrderId))
                    .ToListAsync();
                if (remarks.Any()) _context.Remarks.RemoveRange(remarks);

                var issues = await _context.RaiseIssues
                    .Where(i => i.OrderId != null && ids.Contains(i.OrderId))
                    .ToListAsync();
                if (issues.Any()) _context.RaiseIssues.RemoveRange(issues);

                _context.Set<OrderManagementViewModel>().RemoveRange(orders);
                await _context.SaveChangesAsync();

                return Json(new { success = true, message = $"{orders.Count} order{(orders.Count == 1 ? "" : "s")} deleted successfully." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Delete failed: " + (ex.InnerException?.Message ?? ex.Message) });
            }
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
        // 2. UNIFIED CREATE & EDIT (GET & POST — SAVE AS-IS)
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> Create(string? id = null, string? accountName = null, int? salesCallId = null)
        {
            bool isEdit = !string.IsNullOrWhiteSpace(id);
            OrderManagementViewModel model;
            string salesPersonName = "";

            if (isEdit)
            {
                var existing = await _context.Set<OrderManagementViewModel>()
                    .FirstOrDefaultAsync(o => o.RecordId == id);

                if (existing == null) return NotFound();
                model = existing;

                if (!string.IsNullOrWhiteSpace(model.OrderManagementOwnerId))
                {
                    var owner = await _context.Users
                        .FirstOrDefaultAsync(u => u.RecordId != null && u.RecordId.Trim() == model.OrderManagementOwnerId.Trim());
                    salesPersonName = owner != null
                        ? $"{owner.FirstName} {owner.LastName}".Trim()
                        : model.OrderManagementOwnerId;
                }

                // Hydrate saved Order Items from unified SalesCallEnquiryItems table
                var savedItems = await _context.Set<SalesCallEnquiryItem>()
                    .AsNoTracking()
                    .Where(i => i.OrderRecordId == model.RecordId)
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
                        customPrice = i.CustomPrice > 0 ? i.CustomPrice : i.OfferedPrice,
                        customRemark = i.CustomRemark ?? ""
                    })
                    .ToListAsync();

                model.OrderTitlesJson = JsonSerializer.Serialize(savedItems);
            }
            else
            {
                model = new OrderManagementViewModel
                {
                    RecordId = Guid.NewGuid().ToString(),
                    OrderId = "ORD-" + DateTime.Now.ToString("yyyyMMddHHmmss"),
                    AccountNameId = accountName ?? "",
                    SalesCallId = salesCallId,
                    Stage = "Open",
                    TitleStatus = "Open",
                    Currency = "INR",
                    OrderTitlesJson = "[]"
                };

                if (User.Identity != null && User.Identity.IsAuthenticated)
                {
                    var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim();
                    model.OrderManagementOwnerId = currentUserId;

                    var user = !string.IsNullOrEmpty(currentUserId)
                        ? await _context.Users.FirstOrDefaultAsync(u => u.RecordId != null && u.RecordId.Trim() == currentUserId)
                        : null;

                    salesPersonName = user != null
                        ? $"{user.FirstName} {user.LastName}".Trim()
                        : (User.Identity.Name ?? currentUserId ?? "Logged-in User");
                }
            }

            ViewBag.IsEdit = isEdit;
            ViewBag.SalesPersonName = string.IsNullOrWhiteSpace(salesPersonName) ? (User.Identity?.Name ?? "User") : salesPersonName;
            PopulateDropdowns(model);
            return View(model);
        }

        // Redirect any /OrderManagement/Edit/{id} links to the unified Create view
        [HttpGet]
        public IActionResult Edit(string id)
        {
            if (string.IsNullOrEmpty(id)) return NotFound();
            return RedirectToAction(nameof(Create), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(OrderManagementViewModel model, string? initialRemark)
        {
            // Relax validation on optional fields for "Save" (saves form as-is)
            ModelState.Remove(nameof(model.OrderTitlesJson));
            ModelState.Remove(nameof(model.Remarks));
            ModelState.Remove(nameof(model.ContactNameId));
            ModelState.Remove(nameof(model.OrderType));
            ModelState.Remove(nameof(model.AgreementPoFile));
            ModelState.Remove(nameof(model.CommercialTerms));

            var existingOrder = !string.IsNullOrWhiteSpace(model.RecordId)
                ? await _context.Set<OrderManagementViewModel>().FirstOrDefaultAsync(o => o.RecordId == model.RecordId)
                : null;

            bool isEdit = existingOrder != null;

            if (string.IsNullOrWhiteSpace(model.AccountNameId))
                ModelState.AddModelError(nameof(model.AccountNameId), "Customer Name is mandatory.");

            var items = new List<EnquiryTitleItem>();
            if (!string.IsNullOrWhiteSpace(model.OrderTitlesJson))
            {
                try
                {
                    items = JsonSerializer.Deserialize<List<EnquiryTitleItem>>(
                        model.OrderTitlesJson,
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
                        : (model.OrderValue ?? 0m);

                    string targetRecordId;

                    if (isEdit)
                    {
                        existingOrder!.AccountNameId = model.AccountNameId;
                        existingOrder.OrderType = model.OrderType;
                        existingOrder.PromiseDate = model.PromiseDate;
                        // TentativeDispatchDate and Stage are read-only on this form — do not overwrite
                        existingOrder.Currency = model.Currency ?? "INR";
                        existingOrder.OrderValue = calculatedValue;
                        existingOrder.CommercialTerms = model.CommercialTerms;
                        existingOrder.ModifiedTime = DateTime.Now;

                        if (model.AgreementPoFile != null && model.AgreementPoFile.Length > 0)
                            existingOrder.AgreementPoFilePath = await SaveFileAsync(model.AgreementPoFile, existingOrder.AgreementPoFilePath);

                        targetRecordId = existingOrder.RecordId;

                        var oldItems = await _context.Set<SalesCallEnquiryItem>()
                            .Where(i => i.OrderRecordId == targetRecordId)
                            .ToListAsync();

                        if (oldItems.Any())
                            _context.Set<SalesCallEnquiryItem>().RemoveRange(oldItems);
                    }
                    else
                    {
                        model.RecordId = string.IsNullOrWhiteSpace(model.RecordId) ? Guid.NewGuid().ToString() : model.RecordId;
                        model.OrderId = string.IsNullOrWhiteSpace(model.OrderId) ? "ORD-" + DateTime.Now.ToString("yyyyMMddHHmmss") : model.OrderId;
                        model.Stage = string.IsNullOrWhiteSpace(model.Stage) ? "Open" : model.Stage;
                        model.TitleStatus = string.IsNullOrWhiteSpace(model.TitleStatus) ? "Open" : model.TitleStatus;
                        model.Currency = string.IsNullOrWhiteSpace(model.Currency) ? "INR" : model.Currency;
                        model.OrderValue = calculatedValue;
                        model.OrderManagementOwnerId = currentUserId;
                        model.Remarks = null;
                        model.CreatedTime = DateTime.Now;
                        model.ModifiedTime = DateTime.Now;

                        if (model.AgreementPoFile != null && model.AgreementPoFile.Length > 0)
                            model.AgreementPoFilePath = await SaveFileAsync(model.AgreementPoFile, null);

                        _context.Set<OrderManagementViewModel>().Add(model);
                        targetRecordId = model.RecordId;
                    }

                    // Append remark into Remarks table if provided
                    if (!string.IsNullOrWhiteSpace(initialRemark))
                    {
                        _context.Remarks.Add(new Remark
                        {
                            OrderId = targetRecordId,
                            Remarks = initialRemark.Trim(),
                            CreatedBy = createdByName,
                            CreatedAt = DateTime.Now
                        });
                    }

                    // Save current items (optional on Save)
                    foreach (var item in items)
                    {
                        _context.Set<SalesCallEnquiryItem>().Add(new SalesCallEnquiryItem
                        {
                            SalesCallId = isEdit ? existingOrder!.SalesCallId : model.SalesCallId,
                            OrderRecordId = targetRecordId,
                            BcSoNo = isEdit ? existingOrder!.BcSoNo : null,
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
                        ? $"Order {existingOrder!.OrderId} saved successfully!"
                        : $"Order {model.OrderId} saved successfully!";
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
            ViewBag.SalesPersonName = User.Identity?.Name ?? "User";
            PopulateDropdowns(model);
            return View(model);
        }

        // ==========================================
        // 3. CREATE ORDER IN BUSINESS CENTRAL (HEADER + LINES)
        // ==========================================
        public class CreateOrderInBcRequest
        {
            public string? RecordId { get; set; }
            public DateTime? PromiseDate { get; set; }
            public string? OrderId { get; set; }
            public int? SalesCallId { get; set; }
            public string AccountNameId { get; set; } = "";
            public string? OrderType { get; set; }
            public string? Currency { get; set; }
            public DateTime? TentativeDispatchDate { get; set; }
            public string? CommercialTerms { get; set; }
            public string? InitialRemark { get; set; }
            public List<EnquiryTitleItem> Items { get; set; } = new();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateOrderInBc([FromBody] CreateOrderInBcRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.AccountNameId))
                return Json(new { success = false, message = "Customer Name is mandatory." });

            if (req.Items == null || !req.Items.Any())
                return Json(new { success = false, message = "Please select at least one item to create an Order in Business Central." });

            string customerName = req.AccountNameId.Trim();

            var existingOrder = !string.IsNullOrWhiteSpace(req.RecordId)
                ? await _context.Set<OrderManagementViewModel>().FirstOrDefaultAsync(o => o.RecordId == req.RecordId)
                : null;

            if (existingOrder != null && !string.IsNullOrWhiteSpace(existingOrder.BcSoNo))
            {
                return Json(new
                {
                    success = false,
                    message = $"This order is already created in Business Central (BC Order No: {existingOrder.BcSoNo})."
                });
            }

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

            // 2. Validate Items (Last 5 digits of ISBN + Qty > 0)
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

            // 3. Configure BC HTTP Client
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
                    return Json(new { success = false, message = $"BC Header API Error ({(int)headerResp.StatusCode}): {ExtractBcError(headerBody)}" });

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

            // 6. SAVE / SYNC ORDER & LINES IN SALESONE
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
                OrderManagementViewModel targetOrder;

                if (existingOrder != null)
                {
                    existingOrder.AccountNameId = customerName;
                    existingOrder.OrderType = req.OrderType ?? existingOrder.OrderType;
                    existingOrder.TentativeDispatchDate = req.TentativeDispatchDate ?? existingOrder.TentativeDispatchDate;
                    existingOrder.PromiseDate = req.PromiseDate ?? existingOrder.PromiseDate;
                    existingOrder.Currency = string.IsNullOrWhiteSpace(req.Currency) ? (existingOrder.Currency ?? "INR") : req.Currency;
                    existingOrder.CommercialTerms = req.CommercialTerms ?? existingOrder.CommercialTerms;
                    existingOrder.OrderValue = totalOrderValue;
                    
                    existingOrder.Stage = "Sent";
                    existingOrder.BcSoNo = bcSoNo;
                    existingOrder.BcSoDate = bcDocDate;
                    existingOrder.ModifiedTime = DateTime.Now;
                    targetOrder = existingOrder;

                    var oldItems = await _context.Set<SalesCallEnquiryItem>()
                        .Where(i => i.OrderRecordId == targetOrder.RecordId)
                        .ToListAsync();
                    if (oldItems.Any())
                        _context.Set<SalesCallEnquiryItem>().RemoveRange(oldItems);
                }
                else
                {
                    targetOrder = new OrderManagementViewModel
                    {
                        RecordId = string.IsNullOrWhiteSpace(req.RecordId) ? Guid.NewGuid().ToString() : req.RecordId,
                        OrderId = string.IsNullOrWhiteSpace(req.OrderId) ? $"ORD-BC-{DateTime.Now:yyMMddHHmm}-{Random.Shared.Next(100, 999)}" : req.OrderId,
                        SalesCallId = req.SalesCallId,
                        AccountNameId = customerName,
                        PromiseDate = req.PromiseDate,
                        OrderType = req.OrderType,
                        Stage = "Sent",
                        TentativeDispatchDate = req.TentativeDispatchDate,
                        OrderValue = totalOrderValue,
                        Currency = string.IsNullOrWhiteSpace(req.Currency) ? "INR" : req.Currency,
                        CommercialTerms = req.CommercialTerms,
                        BcSoNo = bcSoNo,
                        BcSoDate = bcDocDate,
                        TitleStatus = "Open",
                        OrderManagementOwnerId = currentUserId,
                        CreatedTime = DateTime.Now,
                        ModifiedTime = DateTime.Now
                    };
                    _context.Set<OrderManagementViewModel>().Add(targetOrder);
                }

                foreach (var (item, bcLineNo, bcUnitPrice) in syncedLines)
                {
                    _context.Set<SalesCallEnquiryItem>().Add(new SalesCallEnquiryItem
                    {
                        SalesCallId = targetOrder.SalesCallId,
                        OrderRecordId = targetOrder.RecordId,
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

                if (!string.IsNullOrWhiteSpace(req.InitialRemark))
                {
                    _context.Remarks.Add(new Remark
                    {
                        OrderId = targetOrder.RecordId,
                        Remarks = req.InitialRemark.Trim(),
                        CreatedBy = createdByName,
                        CreatedAt = DateTime.Now
                    });
                }

                _context.Remarks.Add(new Remark
                {
                    OrderId = targetOrder.RecordId,
                    Remarks = $"Created in Business Central — BC Order No: {bcSoNo} ({syncedLines.Count} item(s)).",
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
                    orderRecordId = targetOrder.RecordId,
                    message = msg,
                    redirectUrl = Url.Action("Create", "OrderManagement", new { id = targetOrder.RecordId })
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

        // ==========================================
        // 4. HELPERS & BC SYNC
        // ==========================================
        private async Task<string> SaveFileAsync(IFormFile file, string? existingPath)
        {
            if (file != null && file.Length > 0)
            {
                if (!Directory.Exists(_uploadBasePath)) Directory.CreateDirectory(_uploadBasePath);
                var fileName = Guid.NewGuid() + "_" + Path.GetFileName(file.FileName);
                var filePath = Path.Combine(_uploadBasePath, fileName);

                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await file.CopyToAsync(stream);
                }
                return filePath;
            }
            return existingPath ?? "";
        }

        private void PopulateDropdowns(OrderManagementViewModel model)
        {
            model.AccountsList = _context.Account
                .Select(a => new SelectListItem { Value = a.AccountName, Text = a.AccountName })
                .OrderBy(a => a.Text)
                .ToList();

            try
            {
                model.OwnersList = _context.Users.Where(u => !string.IsNullOrEmpty(u.RecordId))
                    .Select(u => new SelectListItem { Value = u.RecordId, Text = u.FirstName + " " + u.LastName }).ToList();
            }
            catch { model.OwnersList = new List<SelectListItem>(); }

            model.OrderTypesList = new List<SelectListItem> {
                new SelectListItem { Value = "OEM", Text = "OEM" },
                new SelectListItem { Value = "White Labeling", Text = "White Labeling" },
                new SelectListItem { Value = "Distribution", Text = "Distribution" }
            };

            model.StatusList = new List<SelectListItem> {
                new SelectListItem { Value = "Open", Text = "Open" },
                new SelectListItem { Value = "Released", Text = "Released" },
                new SelectListItem { Value = "In Working", Text = "In Working" },
                new SelectListItem { Value = "Closed - Won", Text = "Closed - Won" },
                new SelectListItem { Value = "Closed - Lost", Text = "Closed - Lost" }
            };

            model.TitleStatusList = new List<SelectListItem> {
                new SelectListItem { Value = "Open", Text = "Open" },
                new SelectListItem { Value = "Created", Text = "Created" }
            };

            model.CurrencyList = new List<SelectListItem> {
                new SelectListItem { Value = "INR", Text = "INR (₹)" },
                new SelectListItem { Value = "USD", Text = "USD ($)" },
                new SelectListItem { Value = "EUR", Text = "EUR (€)" },
                new SelectListItem { Value = "GBP", Text = "GBP (£)" }
            };
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SyncBCOrders()
        {
            try
            {
                var handler = new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = (sender, cert, chain, sslPolicyErrors) => true
                };

                using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) })
                {
                    var authString = "bjain\\bjainapi:Pass@2025";
                    var base64Auth = Convert.ToBase64String(Encoding.ASCII.GetBytes(authString));
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", base64Auth);

                    var url = "https://bjain-bc.bjain.com:8443/BJPL-BC250/ODataV4/Company('B.%20Jain%20Publishers%20Pvt.%20Ltd.')/Sales_Order_API";
                    var response = await client.GetAsync(url);

                    if (!response.IsSuccessStatusCode)
                    {
                        return Json(new { success = false, message = $"API Error: {response.StatusCode}" });
                    }

                    var jsonString = await response.Content.ReadAsStringAsync();
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    var bcData = JsonSerializer.Deserialize<BcODataResponse>(jsonString, options);

                    if (bcData?.value == null || !bcData.value.Any())
                    {
                        return Json(new { success = true, message = "No orders found to sync." });
                    }

                    int ordersAdded = 0;
                    int ordersUpdated = 0;
                    string loggedInUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);

                    var crmUsers = await _context.Users
                        .Where(u => !string.IsNullOrEmpty(u.RecordId) && !string.IsNullOrEmpty(u.SalespersonCode))
                        .ToListAsync();

                    var existingOrderMap = (await _context.Set<OrderManagementViewModel>()
                        .Where(o => !string.IsNullOrEmpty(o.BcSoNo))
                        .ToListAsync())
                        .GroupBy(o => o.BcSoNo.Trim(), StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                    foreach (var bcOrder in bcData.value)
                    {
                        if (string.IsNullOrWhiteSpace(bcOrder.No)) continue;
                        string bcSoNo = bcOrder.No.Trim();

                        string resolvedOwnerId = loggedInUserId;
                        if (!string.IsNullOrWhiteSpace(bcOrder.Salesperson_Code))
                        {
                            var matchedUser = crmUsers.FirstOrDefault(u =>
                                u.SalespersonCode.Trim().Equals(bcOrder.Salesperson_Code.Trim(), StringComparison.OrdinalIgnoreCase));
                            if (matchedUser != null)
                                resolvedOwnerId = matchedUser.RecordId;
                        }

                        var account = await _context.Account.FirstOrDefaultAsync(a =>
                            a.BCAccountNo == bcOrder.Sell_to_Customer_No ||
                            a.ERPCustomerCode == bcOrder.Sell_to_Customer_No);

                        if (account != null)
                        {
                            account.AccountOwner = resolvedOwnerId;
                        }
                        else if (!string.IsNullOrWhiteSpace(bcOrder.Sell_to_Customer_No))
                        {
                            account = new Account
                            {
                                RecordId = Guid.NewGuid().ToString(),
                                BCAccountNo = bcOrder.Sell_to_Customer_No,
                                ERPCustomerCode = bcOrder.Sell_to_Customer_No,
                                AccountName = string.IsNullOrWhiteSpace(bcOrder.Sell_to_Customer_Name) ? "Unknown BC Account" : bcOrder.Sell_to_Customer_Name,
                                AccountOwner = resolvedOwnerId
                            };
                            _context.Account.Add(account);
                            await _context.SaveChangesAsync();
                        }

                        Contact contact = null;
                        if (account != null && !string.IsNullOrWhiteSpace(bcOrder.Sell_to_Contact))
                        {
                            contact = await _context.Contacts.FirstOrDefaultAsync(c =>
                                c.AccountNameId == account.RecordId &&
                                c.ContactName == bcOrder.Sell_to_Contact);

                            if (contact != null)
                            {
                                contact.ContactOwnerId = resolvedOwnerId;
                            }
                            else
                            {
                                var nameParts = bcOrder.Sell_to_Contact.Trim().Split(' ', 2);
                                string firstName = nameParts.Length > 1 ? nameParts[0] : "";
                                string lastName = nameParts.Length > 1 ? nameParts[1] : nameParts[0];

                                contact = new Contact
                                {
                                    RecordId = Guid.NewGuid().ToString(),
                                    AccountNameId = account.RecordId,
                                    AccountName = account.AccountName,
                                    ContactName = bcOrder.Sell_to_Contact,
                                    FirstName = firstName,
                                    LastName = string.IsNullOrWhiteSpace(lastName) ? "-" : lastName,
                                    ContactOwnerId = resolvedOwnerId,
                                    CreatedTime = DateTime.Now
                                };
                                _context.Contacts.Add(contact);
                                await _context.SaveChangesAsync();
                            }
                        }

                        string accountDisplayName = account != null ? account.AccountName : bcOrder.Sell_to_Customer_Name;
                        string contactDisplayName = contact != null ? contact.ContactName : bcOrder.Sell_to_Contact;
                        string currency = string.IsNullOrWhiteSpace(bcOrder.Currency_Code) ? "INR" : bcOrder.Currency_Code;

                        if (existingOrderMap.TryGetValue(bcSoNo, out var existingOrder))
                        {
                            existingOrder.AccountNameId = accountDisplayName;
                            existingOrder.ContactNameId = contactDisplayName;
                            existingOrder.BcSoDate = bcOrder.Document_Date;
                            existingOrder.OrderValue = bcOrder.Amount;
                            existingOrder.Currency = currency;
                            existingOrder.Stage = bcOrder.Status;
                            existingOrder.OrderManagementOwnerId = resolvedOwnerId;
                            existingOrder.ModifiedTime = DateTime.Now;

                            ordersUpdated++;
                        }
                        else
                        {
                            ordersAdded++;
                            var newOrder = new OrderManagementViewModel
                            {
                                RecordId = Guid.NewGuid().ToString(),
                                OrderId = $"ORD-BC-{DateTime.Now:yyMMddHHmm}-{ordersAdded:D3}{Random.Shared.Next(10, 99)}",
                                BcSoNo = bcSoNo,
                                AccountNameId = accountDisplayName,
                                ContactNameId = contactDisplayName,
                                BcSoDate = bcOrder.Document_Date,
                                OrderValue = bcOrder.Amount,
                                Currency = currency,
                                Stage = bcOrder.Status,
                                CreatedTime = DateTime.Now,
                                ModifiedTime = DateTime.Now,
                                OrderManagementOwnerId = resolvedOwnerId
                            };

                            _context.Add(newOrder);
                            existingOrderMap[bcSoNo] = newOrder;
                        }
                    }

                    await _context.SaveChangesAsync();
                    return Json(new
                    {
                        success = true,
                        message = $"Sync complete: {ordersAdded} new order(s) inserted, {ordersUpdated} existing order(s) updated."
                    });
                }
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = $"Sync failed: {ex.InnerException?.Message ?? ex.Message}" });
            }
        }
    }
}