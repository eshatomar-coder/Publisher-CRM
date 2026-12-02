using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Publisher_CRM.Data;
using Publisher_CRM.Models;
using Publisher_CRM.Services;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace Publisher_CRM.Controllers
{
    public class AccountController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IHierarchyService _hierarchyService; // 1. Add this

        public AccountController(ApplicationDbContext context, IHierarchyService hierarchyService)
        {
            _context = context;
            _hierarchyService = hierarchyService;
        }

        [HttpPost]
        public async Task<IActionResult> TriggerBcSync([FromServices] IBusinessCentralSyncService bcSyncService)
        {
            try
            {
                await bcSyncService.SyncAccountsFromApiAsync();
                return Json(new { success = true });
            }
            catch (Exception ex)
            {
                var innermost = ex;
                while (innermost.InnerException != null)
                {
                    innermost = innermost.InnerException;
                }

                var firstLine = ex.StackTrace?
                    .Split('\n')
                    .FirstOrDefault(l => l.Contains("BusinessCentralSyncService"))?
                    .Trim();

                return Json(new
                {
                    success = false,
                    error = $"{innermost.Message} | {firstLine}"
                });
            }
        }

        [HttpGet]
        public async Task<IActionResult> Create(int? id, string? mode)
        {
            Account model;
            string resolvedMode;

            if (id == null || id == 0)
            {
                model = new Account();
                resolvedMode = "create";

                if (User.Identity != null && User.Identity.IsAuthenticated)
                {
                    model.AccountOwner = User.FindFirstValue(ClaimTypes.NameIdentifier);
                }
            }
            else
            {
                var existing = await _context.Account.FindAsync(id.Value);
                if (existing == null) return NotFound();

                model = existing;
                resolvedMode = string.IsNullOrWhiteSpace(mode) ? "edit" : mode.Trim().ToLower();

                if (string.IsNullOrWhiteSpace(model.AccountOwner) && User.Identity != null && User.Identity.IsAuthenticated)
                {
                    model.AccountOwner = User.FindFirstValue(ClaimTypes.NameIdentifier);
                }
            }

            ViewBag.Mode = resolvedMode;
            ViewBag.OwnerList = await GetOwnerSelectListAsync();
            ViewBag.LinkedContact = (id.HasValue && id.Value > 0)
                ? await _context.Contacts.FirstOrDefaultAsync(c => c.AccountId == id.Value)
                : null;


            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
     Account account,
     [Bind(Prefix = "Contact")] Contact? contactInput,
     string? mode,
     IFormFile? attachmentFile,
     [FromServices] IBusinessCentralSyncService bcSyncService)
        {
            ModelState.Remove("PostCode");
            ModelState.Remove("CsvPostcodeId");
            ModelState.Remove("Contact.LastName");

            bool isNew = account.AccountId == 0;
            string resolvedMode = string.IsNullOrWhiteSpace(mode)
                ? (isNew ? "create" : "edit")
                : mode.Trim().ToLower();

            // Relax ModelState validation for fields not part of the active mode
            if (resolvedMode == "business")
            {
                ModelState.Remove("AccountName");
            }

            if (resolvedMode == "create" || resolvedMode == "edit")
            {
                if (string.IsNullOrWhiteSpace(account.Phone) && string.IsNullOrWhiteSpace(account.Email))
                {
                    ModelState.AddModelError("", "Please provide at least a Phone Number or an Email address.");
                }
            }

            if (ModelState.IsValid)
            {
                if (isNew)
                {
                    if (string.IsNullOrWhiteSpace(account.AccountOwner) && User.Identity != null && User.Identity.IsAuthenticated)
                    {
                        account.AccountOwner = User.FindFirstValue(ClaimTypes.NameIdentifier);
                    }

                    // New records created from SalesONE
                    if (string.IsNullOrWhiteSpace(account.Status)) account.Status = "New";
                    if (string.IsNullOrWhiteSpace(account.AccountStatus)) account.AccountStatus = "Potential";

                    _context.Account.Add(account);
                    await _context.SaveChangesAsync();

                    TempData["SuccessMessage"] = "Account created successfully!";
                    return RedirectToAction(nameof(Index));
                }
                else
                {
                    var existingAccount = await _context.Account.FindAsync(account.AccountId);
                    if (existingAccount == null) return NotFound();

                    bool isIndia = string.Equals(account.Country, "India", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(account.Country, "IN", StringComparison.OrdinalIgnoreCase);

                    if (resolvedMode == "activation")
                    {
                        existingAccount.AccountName = account.AccountName;
                        existingAccount.Address = account.Address;
                        existingAccount.Address2 = account.Address2;
                        existingAccount.Country = account.Country;
                        existingAccount.State = account.State;
                        existingAccount.Postcode = account.Postcode;
                        existingAccount.City = account.City;
                        existingAccount.PaymentTerm = account.PaymentTerm;
                        existingAccount.Structure = account.Structure;
                        existingAccount.PanNo = account.PanNo;
                        existingAccount.GSTRegistrationNo = account.GSTRegistrationNo;

                        if (!string.IsNullOrWhiteSpace(account.AccountOwner))
                        {
                            existingAccount.AccountOwner = account.AccountOwner;
                        }

                        if (!string.IsNullOrEmpty(account.Address) && account.Address.Length > 100)
                        {
                            TempData["ErrorMessage"] = "Address 1 cannot exceed 100 characters.";
                            ViewBag.Mode = resolvedMode;
                            ViewBag.OwnerList = await GetOwnerSelectListAsync();
                            ViewBag.LinkedContact = contactInput;
                            return View(account);
                        }

                        if (!string.IsNullOrEmpty(account.Address2) && account.Address2.Length > 50)
                        {
                            TempData["ErrorMessage"] = "Address 2 cannot exceed 50 characters.";
                            ViewBag.Mode = resolvedMode;
                            ViewBag.OwnerList = await GetOwnerSelectListAsync();
                            ViewBag.LinkedContact = contactInput;
                            return View(account);
                        }

                        // Auto-resolve 2-letter State_Code (e.g., UP, AP, AN) from Postcodes table if India
                        if (isIndia)
                        {
                            string? resolvedStateCode = null;

                            if (!string.IsNullOrWhiteSpace(account.State))
                            {
                                string cleanState = account.State.Split('(')[0].Trim();
                                resolvedStateCode = await _context.Postcodes
                                    .Where(p => p.State_Name == cleanState || p.State_Code == cleanState)
                                    .Select(p => p.State_Code)
                                    .FirstOrDefaultAsync();
                            }

                            if (string.IsNullOrWhiteSpace(resolvedStateCode) && !string.IsNullOrWhiteSpace(account.Postcode))
                            {
                                string cleanZip = account.Postcode.Trim();
                                resolvedStateCode = await _context.Postcodes
                                    .Where(p => p.ZipCode == cleanZip)
                                    .Select(p => p.State_Code)
                                    .FirstOrDefaultAsync();
                            }

                            // Only fall back to posted StateCode if it is alphabetic (never send numeric codes like "37" to BC)
                            if (string.IsNullOrWhiteSpace(resolvedStateCode)
                                && !string.IsNullOrWhiteSpace(account.StateCode)
                                && account.StateCode.Trim().All(char.IsLetter))
                            {
                                resolvedStateCode = account.StateCode;
                            }

                            existingAccount.StateCode = resolvedStateCode?.Trim().ToUpperInvariant();
                        }
                        else
                        {
                            existingAccount.StateCode = null;
                        }

                        string? submittedCurrency = isIndia ? null : Request.Form["CurrencyCode"].FirstOrDefault()?.Trim().ToUpperInvariant();

                        var currencyProp = existingAccount.GetType().GetProperty("CurrencyCode");
                        if (currencyProp != null && currencyProp.CanWrite)
                        {
                            currencyProp.SetValue(existingAccount, submittedCurrency);
                        }

                        await UpdatePostCodeRelationAsync(existingAccount, account.Postcode);

                        // Push activation data to Business Central
                        var bcResult = await bcSyncService.PushAccountForActivationAsync(existingAccount, submittedCurrency);
                        if (!bcResult.Success)
                        {
                            TempData["ErrorMessage"] = $"Failed to push to Business Central: {bcResult.ErrorMessage}";
                            ViewBag.Mode = resolvedMode;
                            ViewBag.OwnerList = await GetOwnerSelectListAsync();
                            ViewBag.LinkedContact = contactInput;
                            return View(account);
                        }

                        // Save BC Customer No. if BC returned one
                        if (!string.IsNullOrWhiteSpace(bcResult.BcCustomerNo))
                        {
                            existingAccount.BCAccountNo = bcResult.BcCustomerNo;
                            existingAccount.ERPCustomerCode = bcResult.BcCustomerNo;
                        }

                        // Update statuses once sent for activation
                        if (string.IsNullOrWhiteSpace(existingAccount.Status)) existingAccount.Status = "New";
                        existingAccount.AccountStatus = "Open";

                        // Save linked Customer Contact Details
                        await UpsertLinkedContactAsync(existingAccount, contactInput);

                        await _context.SaveChangesAsync();
                        TempData["SuccessMessage"] = "Account sent for activation and pushed to Business Central successfully!";
                        return RedirectToAction(nameof(Index));
                    }
                    else if (resolvedMode == "business")
                    {
                        existingAccount.CustomerChannel = account.CustomerChannel;
                        existingAccount.CustomerActivity = account.CustomerActivity;
                        existingAccount.CustomerGeography = account.CustomerGeography;
                        existingAccount.CustomerProductProfile = account.CustomerProductProfile;
                        existingAccount.Website = account.Website;
                        existingAccount.NoBranchesOutlets = account.NoBranchesOutlets;
                        existingAccount.PanNo = account.PanNo;
                        existingAccount.CompanyRegNoCIN = account.CompanyRegNoCIN;
                        existingAccount.GSTRegistrationNo = account.GSTRegistrationNo;
                        existingAccount.YearlyBusinessExpected = account.YearlyBusinessExpected;
                        existingAccount.YearsInOperation = account.YearsInOperation;
                        existingAccount.StateCode = account.StateCode;
                        existingAccount.FrequencyOfOrder = account.FrequencyOfOrder;
                        existingAccount.InitialOrderValue = account.InitialOrderValue;
                        existingAccount.PaymentTerm = account.PaymentTerm;
                        existingAccount.Balance = account.Balance;
                        existingAccount.DivisionCode = account.DivisionCode;
                        existingAccount.CustomerZone = account.CustomerZone;

                        if (attachmentFile != null && attachmentFile.Length > 0)
                        {
                            await HandleAccountFileUpload(existingAccount, attachmentFile);
                        }

                        await _context.SaveChangesAsync();
                        TempData["SuccessMessage"] = "Business profile updated successfully!";
                        return RedirectToAction(nameof(Index));
                    }
                    else // Full Edit Mode
                    {
                        existingAccount.AccountName = account.AccountName;
                        if (!string.IsNullOrWhiteSpace(account.AccountOwner))
                        {
                            existingAccount.AccountOwner = account.AccountOwner;
                        }
                        existingAccount.Phone = account.Phone;
                        existingAccount.Email = account.Email;
                        existingAccount.CustomerRelationship = account.CustomerRelationship;
                        existingAccount.Description = account.Description;

                        existingAccount.Address = account.Address;
                        existingAccount.Address2 = account.Address2;
                        existingAccount.Country = account.Country;
                        existingAccount.State = account.State;
                        existingAccount.StateCode = account.StateCode;
                        existingAccount.Postcode = account.Postcode;
                        existingAccount.City = account.City;
                        await UpdatePostCodeRelationAsync(existingAccount, account.Postcode);

                        existingAccount.CustomerChannel = account.CustomerChannel;
                        existingAccount.CustomerActivity = account.CustomerActivity;
                        existingAccount.CustomerGeography = account.CustomerGeography;
                        existingAccount.CustomerProductProfile = account.CustomerProductProfile;
                        existingAccount.Website = account.Website;
                        existingAccount.NoBranchesOutlets = account.NoBranchesOutlets;
                        existingAccount.PanNo = account.PanNo;
                        existingAccount.CompanyRegNoCIN = account.CompanyRegNoCIN;
                        existingAccount.GSTRegistrationNo = account.GSTRegistrationNo;
                        existingAccount.YearlyBusinessExpected = account.YearlyBusinessExpected;
                        existingAccount.YearsInOperation = account.YearsInOperation;
                        existingAccount.FrequencyOfOrder = account.FrequencyOfOrder;
                        existingAccount.InitialOrderValue = account.InitialOrderValue;
                        existingAccount.PaymentTerm = account.PaymentTerm;
                        existingAccount.Structure = account.Structure;
                        existingAccount.Balance = account.Balance;
                        existingAccount.DivisionCode = account.DivisionCode;
                        existingAccount.CustomerZone = account.CustomerZone;

                        var currencyProp = existingAccount.GetType().GetProperty("CurrencyCode");
                        if (currencyProp != null && currencyProp.CanWrite)
                        {
                            string? submittedCurrency = Request.Form["CurrencyCode"].FirstOrDefault();
                            currencyProp.SetValue(existingAccount, isIndia ? null : submittedCurrency);
                        }

                        if (attachmentFile != null && attachmentFile.Length > 0)
                        {
                            await HandleAccountFileUpload(existingAccount, attachmentFile);
                        }

                        // Save linked Customer Contact Details
                        await UpsertLinkedContactAsync(existingAccount, contactInput);

                        await _context.SaveChangesAsync();
                        TempData["SuccessMessage"] = "Customer account updated successfully!";
                        return RedirectToAction(nameof(Index));
                    }
                }
            }

            var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
            TempData["ErrorMessage"] = "Validation failed: " + string.Join(" | ", errors);

            ViewBag.Mode = resolvedMode;
            ViewBag.OwnerList = await GetOwnerSelectListAsync();
            ViewBag.LinkedContact = contactInput;
            return View(account);
        }

        private async Task UpsertLinkedContactAsync(Account existingAccount, Contact? contactInput)
        {
            if (contactInput == null) return;

            bool hasContactData =
                !string.IsNullOrWhiteSpace(contactInput.PrimaryContact) ||
                !string.IsNullOrWhiteSpace(contactInput.Position) ||
                !string.IsNullOrWhiteSpace(contactInput.Mobile) ||
                !string.IsNullOrWhiteSpace(contactInput.Email) ||
                !string.IsNullOrWhiteSpace(contactInput.SecondaryContact) ||
                !string.IsNullOrWhiteSpace(contactInput.Position2) ||
                !string.IsNullOrWhiteSpace(contactInput.Mobile2) ||
                !string.IsNullOrWhiteSpace(contactInput.Email2) ||
                !string.IsNullOrWhiteSpace(contactInput.ThirdContact) ||
                !string.IsNullOrWhiteSpace(contactInput.Position3) ||
                !string.IsNullOrWhiteSpace(contactInput.Mobile3) ||
                !string.IsNullOrWhiteSpace(contactInput.Email3);

            if (!hasContactData) return;

            var existingContact = await _context.Contacts
                .FirstOrDefaultAsync(c => c.AccountId == existingAccount.AccountId);

            if (existingContact == null)
            {
                existingContact = new Contact
                {
                    AccountId = existingAccount.AccountId,
                    AccountNameId = existingAccount.AccountId.ToString(),
                    AccountName = existingAccount.AccountName,
                    CreatedTime = DateTime.UtcNow
                };
                _context.Contacts.Add(existingContact);
            }

            existingContact.AccountName = existingAccount.AccountName;
            existingContact.PrimaryContact = contactInput.PrimaryContact?.Trim();
            existingContact.ContactName = contactInput.PrimaryContact?.Trim();
            existingContact.LastName = !string.IsNullOrWhiteSpace(contactInput.PrimaryContact)
                ? contactInput.PrimaryContact.Trim()
                : (existingContact.LastName ?? existingAccount.AccountName ?? "Contact");

            existingContact.Position = contactInput.Position?.Trim();
            existingContact.Mobile = contactInput.Mobile?.Trim();
            existingContact.Email = contactInput.Email?.Trim();

            existingContact.SecondaryContact = contactInput.SecondaryContact?.Trim();
            existingContact.Position2 = contactInput.Position2?.Trim();
            existingContact.Mobile2 = contactInput.Mobile2?.Trim();
            existingContact.Email2 = contactInput.Email2?.Trim();

            existingContact.ThirdContact = contactInput.ThirdContact?.Trim();
            existingContact.Position3 = contactInput.Position3?.Trim();
            existingContact.Mobile3 = contactInput.Mobile3?.Trim();
            existingContact.Email3 = contactInput.Email3?.Trim();
            existingContact.ModifiedTime = DateTime.UtcNow;
        }
        // Redirect any legacy /Account/Edit/{id} links to the unified Create view
        [HttpGet]
        public IActionResult Edit(int? id)
        {
            if (id == null) return NotFound();
            return RedirectToAction(nameof(Create), new { id = id.Value });
        }

        private async Task<List<SelectListItem>> GetOwnerSelectListAsync()
        {
            return await _context.Users
                .Where(u => !string.IsNullOrEmpty(u.RecordId))
                .Select(u => new SelectListItem
                {
                    Value = u.RecordId.Trim(),
                    Text = u.FirstName + " " + u.LastName
                })
                .ToListAsync();
        }

        private async Task UpdatePostCodeRelationAsync(Account targetAccount, string? newPostcode)
        {
            if (!string.IsNullOrWhiteSpace(newPostcode))
            {
                var matchedPostcode = await _context.Postcodes.FirstOrDefaultAsync(p => p.ZipCode == newPostcode.Trim());
                targetAccount.PostCodeId = matchedPostcode?.Id;
            }
            else
            {
                targetAccount.PostCodeId = null;
            }
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var usersList = await _context.Users.Where(u => !string.IsNullOrEmpty(u.RecordId)).ToListAsync();
            var accountsQuery = _context.Account.AsQueryable();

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
                    accountsQuery = accountsQuery.Where(a => allowedUserIds.Contains(a.AccountOwner));
                }
            }

            var accountsData = await accountsQuery.ToListAsync();

            // Map data for rapid JS rendering
            var accounts = accountsData.Select(a => {
                var ownerUser = usersList.FirstOrDefault(u => !string.IsNullOrEmpty(a.AccountOwner) && u.RecordId.Trim() == a.AccountOwner.Trim());
                string mappedOwnerName = ownerUser != null ? $"{ownerUser.FirstName} {ownerUser.LastName}" : (a.AccountOwner ?? "");

                return new
                {
                    accountId = a.AccountId,
                    accountName = !string.IsNullOrWhiteSpace(a.AccountName) ? a.AccountName.Trim() : "-",
                    accountOwner = !string.IsNullOrWhiteSpace(mappedOwnerName) ? mappedOwnerName : "-",
                    country = !string.IsNullOrWhiteSpace(a.Country) ? a.Country.Trim() : "-",
                    state = !string.IsNullOrWhiteSpace(a.State) ? a.State.Trim() : "-",
                    city = !string.IsNullOrWhiteSpace(a.City) ? a.City.Trim() : "-",
                    customerChannel = !string.IsNullOrWhiteSpace(a.CustomerChannel) ? a.CustomerChannel : "-",
                    customerActivity = !string.IsNullOrWhiteSpace(a.CustomerActivity) ? a.CustomerActivity : "-",
                    customerRelationship = !string.IsNullOrWhiteSpace(a.CustomerRelationship) ? a.CustomerRelationship : "-",
                    balance = a.Balance,
                    phone = !string.IsNullOrWhiteSpace(a.Phone) ? a.Phone : "-",
                    email = !string.IsNullOrWhiteSpace(a.Email) ? a.Email : "-",
                    customerGeography = !string.IsNullOrWhiteSpace(a.CustomerGeography) ? a.CustomerGeography : "-",
                    description = !string.IsNullOrWhiteSpace(a.Description) ? a.Description : "-",
                    website = !string.IsNullOrWhiteSpace(a.Website) ? a.Website : "-",
                    gstRegistrationNo = !string.IsNullOrWhiteSpace(a.GSTRegistrationNo) ? a.GSTRegistrationNo : "-",
                    erpCustomerCode = !string.IsNullOrWhiteSpace(a.ERPCustomerCode) ? a.ERPCustomerCode : "-",

                    // Dynamic Tabs based on Activity Status
                    tab = a.CustomerActivity == "Active" ? "Active" :
                          a.CustomerActivity == "Inactive" ? "Inactive" : "Other"
                };
            }).ToList();

            ViewBag.AccountsJson = System.Text.Json.JsonSerializer.Serialize(accounts);
            return View();
        }

        // NOTE: You can completely delete the old [HttpGet] public async Task<JsonResult> GetAccountsList() method now.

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
                            ShouldSkipRecord = args => args.Row.Parser.Record.All(string.IsNullOrWhiteSpace),
                            PrepareHeaderForMatch = args => args.Header.ToLower().Replace(" ", "").Replace(".", "")
                        };

                        using (var csv = new CsvReader(reader, csvConfig))
                        {
                            var dateOptions = new CsvHelper.TypeConversion.TypeConverterOptions
                            {
                                Formats = new[] {
                                    "dd-MM-yyyy HH:mm", "dd-MM-yyyy", "MM/dd/yyyy HH:mm",
                                    "yyyy-MM-dd", "M/d/yyyy", "d-M-yyyy HH:mm"
                                }
                            };
                            csv.Context.TypeConverterOptionsCache.AddOptions<DateTime>(dateOptions);
                            csv.Context.TypeConverterOptionsCache.AddOptions<DateTime?>(dateOptions);

                            var allRecords = csv.GetRecords<Account>().ToList();

                            var validRecords = allRecords.Where(a =>
                                !string.IsNullOrWhiteSpace(a.AccountName)
                            ).ToList();

                            int skippedCount = allRecords.Count - validRecords.Count;

                            if (validRecords.Any())
                            {
                                var csvPostcodeIds = validRecords
                                    .Where(a => !string.IsNullOrWhiteSpace(a.CsvPostcodeId))
                                    .Select(a => a.CsvPostcodeId.Trim())
                                    .Distinct()
                                    .ToList();

                                var postcodeMap = _context.Postcodes
                                    .Where(p => p.RecordId != null && csvPostcodeIds.Contains(p.RecordId))
                                    .ToDictionary(p => p.RecordId!, p => p.Id);

                                foreach (var acc in validRecords)
                                {
                                    if (!string.IsNullOrWhiteSpace(acc.CsvPostcodeId))
                                    {
                                        string cleanCsvId = acc.CsvPostcodeId.Trim();
                                        if (postcodeMap.TryGetValue(cleanCsvId, out int realDbId))
                                        {
                                            acc.PostCodeId = realDbId;
                                        }
                                    }
                                    acc.PostCode = null;
                                }

                                _context.Account.AddRange(validRecords);
                                _context.SaveChanges();

                                string successMsg = $"{validRecords.Count} Accounts imported successfully!";
                                if (skippedCount > 0)
                                {
                                    successMsg += $" (Skipped {skippedCount} rows missing the Account Name).";
                                }
                                TempData["SuccessMessage"] = successMsg;
                            }
                            else
                            {
                                TempData["ErrorMessage"] = "Upload failed. None of the rows in the CSV had an Account Name filled out.";
                            }
                        }
                    }
                }
                catch (System.Exception ex)
                {
                    var innerError = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                    TempData["ErrorMessage"] = $"Database Error during import: {innerError}";
                }
            }
            else
            {
                TempData["ErrorMessage"] = "Please select a valid CSV file.";
            }

            return RedirectToAction("Index");
        }

       

        // 2. UPDATE EDIT POST
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, Account account, IFormFile? attachmentFile)
        {
            if (id != account.AccountId) return NotFound();

            ModelState.Remove("PostCode");
            ModelState.Remove("CsvPostcodeId");

            if (ModelState.IsValid)
            {
                try
                {
                    var existingAccount = await _context.Account.FindAsync(id);
                    if (existingAccount == null) return NotFound();

                    if (!string.IsNullOrEmpty(account.Postcode) && account.Postcode != existingAccount.Postcode)
                    {
                        var matchedPostcode = await _context.Postcodes.FirstOrDefaultAsync(p => p.ZipCode == account.Postcode);
                        if (matchedPostcode != null) account.PostCodeId = matchedPostcode.Id;
                    }
                    else if (string.IsNullOrEmpty(account.Postcode)) account.PostCodeId = null;
                    else account.PostCodeId = existingAccount.PostCodeId;

                    // 🚀 Process file upload. If no new file is selected, preserve the old one.
                    if (attachmentFile != null && attachmentFile.Length > 0)
                    {
                        await HandleAccountFileUpload(account, attachmentFile);
                    }
                    else
                    {
                        account.AttachmentFileName = existingAccount.AttachmentFileName;
                        account.AttachmentFilePath = existingAccount.AttachmentFilePath;
                    }

                    _context.Entry(existingAccount).CurrentValues.SetValues(account);
                    await _context.SaveChangesAsync();

                    TempData["SuccessMessage"] = "Account updated successfully!";
                    return RedirectToAction(nameof(Index));
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    if (!AccountExists(account.AccountId)) return NotFound();
                    else throw new Exception("Database error: " + ex.Message);
                }
            }

            var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
            TempData["ErrorMessage"] = "Validation failed: " + string.Join(" | ", errors);
            return View(account);
        }

        // 3. ADD THIS HELPER METHOD ANYWHERE IN THE CONTROLLER
        private async Task HandleAccountFileUpload(Account account, IFormFile? attachmentFile)
        {
            if (attachmentFile != null && attachmentFile.Length > 0)
            {
                string uploadPath = @"C:\CRM_Files\AccountAttachments";

                if (!Directory.Exists(uploadPath))
                {
                    Directory.CreateDirectory(uploadPath);
                }

                string fileName = Guid.NewGuid().ToString() + "_" + Path.GetFileName(attachmentFile.FileName);
                string filePath = Path.Combine(uploadPath, fileName);

                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await attachmentFile.CopyToAsync(stream);
                }

                account.AttachmentFileName = attachmentFile.FileName;
                account.AttachmentFilePath = filePath;
            }
        }

        private bool AccountExists(int id)
        {
            return _context.Account.Any(e => e.AccountId == id);
        }

        // ---------------------------------------------------
        // API ENDPOINTS FOR DYNAMIC UI & DATATABLES
        // ---------------------------------------------------
        [HttpGet]
        public JsonResult GetUsers()
        {
            // FIX: Trim the Record ID to ensure the frontend JS dropdown binds correctly
            var users = _context.Users
                .Where(u => !string.IsNullOrEmpty(u.RecordId))
                .Select(u => new {
                    recordId = u.RecordId.Trim(),
                    fullName = u.FirstName + " " + u.LastName
                })
                .ToList();

            return Json(users);
        }

        [HttpGet]
        public JsonResult GetStates(string country)
        {
            // FIX: Trim state names and exclude nulls to fix the state filter
            var states = _context.Postcodes
                .Where(p => !string.IsNullOrEmpty(p.State_Name))
                .Select(p => p.State_Name.Trim())
                .Distinct()
                .OrderBy(s => s)
                .ToList();

            return Json(states);
        }

        [HttpGet]
        public JsonResult GetStateCode(string state)
        {
            if (string.IsNullOrWhiteSpace(state)) return Json("");
            string cleanState = state.Trim();

            var stateCode = _context.Postcodes
                .Where(p => p.State_Name == cleanState || p.State_Code == cleanState)
                .Select(p => p.State_Code)
                .FirstOrDefault();

            return Json(stateCode?.Trim() ?? "");
        }

        [HttpGet]
        public JsonResult GetPostcodes(string state)
        {
            if (string.IsNullOrEmpty(state)) return Json(null);
            string searchCode = state.Trim();

            if (state.Contains("(") && state.Contains(")"))
            {
                int startIndex = state.IndexOf("(") + 1;
                int endIndex = state.IndexOf(")");
                searchCode = state.Substring(startIndex, endIndex - startIndex).Trim();

                var postcodesByCode = _context.Postcodes
                    .Where(p => p.State_Code == searchCode)
                    .Select(p => p.ZipCode.Trim())
                    .Distinct().ToList();
                return Json(postcodesByCode);
            }
            else
            {
                var postcodesByName = _context.Postcodes
                    .Where(p => p.State_Name == searchCode || p.State_Code == searchCode)
                    .Select(p => p.ZipCode.Trim())
                    .Distinct().ToList();
                return Json(postcodesByName);
            }
        }

        [HttpGet]
        public JsonResult GetCity(string postcode)
        {
            var city = _context.Postcodes
                .Where(p => p.ZipCode == postcode)
                .Select(p => p.City)
                .FirstOrDefault();
            return Json(city);
        }



        [HttpGet]
        public async Task<JsonResult> GetAccountsList()
        {
            var usersList = await _context.Users
                .Where(u => !string.IsNullOrEmpty(u.RecordId))
                .ToListAsync();

            var accountsQuery = _context.Account.AsQueryable();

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

                    accountsQuery = accountsQuery.Where(a => allowedUserIds.Contains(a.AccountOwner));
                }
            }

            var accountsData = await accountsQuery.ToListAsync();

            // Fetch remarks and linked module IDs once for fast in-memory counting
            var allRemarks = await _context.Remarks
                .Select(r => new { r.CustomerId, r.EnquiryId, r.OrderId, r.SalesCallId })
                .ToListAsync();

            var leadsMap = await _context.Set<LeadViewModel>()
                .Where(l => !string.IsNullOrEmpty(l.AccountNameId))
                .Select(l => new { l.RecordId, AccName = l.AccountNameId!.Trim().ToLower() })
                .ToListAsync();

            var ordersMap = await _context.Set<OrderManagementViewModel>()
                .Where(o => !string.IsNullOrEmpty(o.AccountNameId))
                .Select(o => new { o.RecordId, AccName = o.AccountNameId!.Trim().ToLower() })
                .ToListAsync();

            var salesCallsMap = await _context.Salescall
                .Where(s => !string.IsNullOrEmpty(s.AccountName))
                .Select(s => new { s.Id, AccName = s.AccountName!.Trim().ToLower() })
                .ToListAsync();

            // Fetch open issues grouped by CustomerId
            var openIssueCounts = await _context.RaiseIssues
                .Where(i => i.CustomerId != null && (i.Status == null || (i.Status != "Resolved" && i.Status != "Closed")))
                .GroupBy(i => i.CustomerId!.Value)
                .ToDictionaryAsync(g => g.Key, g => g.Count());

            var accounts = accountsData.Select(a =>
            {
                var ownerUser = usersList.FirstOrDefault(u =>
                    !string.IsNullOrEmpty(a.AccountOwner) &&
                    u.RecordId.Trim() == a.AccountOwner.Trim());

                string mappedOwnerName = ownerUser != null
                    ? $"{ownerUser.FirstName} {ownerUser.LastName}"
                    : (a.AccountOwner ?? "");

                // Determine Activation Status (Draft vs Pending) for Potential Accounts
                bool hasExtraFields = !string.IsNullOrEmpty(a.Website) ||
                                      !string.IsNullOrEmpty(a.GSTRegistrationNo) ||
                                      !string.IsNullOrEmpty(a.State) ||
                                      !string.IsNullOrEmpty(a.City) ||
                                      !string.IsNullOrEmpty(a.Description);

                string activationStatus = hasExtraFields ? "Draft" : "Pending";

                // Combined remark count across Customer, Enquiry, Order, and Sales Call
                string accNameLower = a.AccountName?.Trim().ToLower() ?? "";
                var accEnquiryIds = leadsMap.Where(l => l.AccName == accNameLower).Select(l => l.RecordId).ToHashSet();
                var accOrderIds = ordersMap.Where(o => o.AccName == accNameLower).Select(o => o.RecordId).ToHashSet();
                var accSalesCallIds = salesCallsMap
                    .Where(s => !string.IsNullOrEmpty(accNameLower) && s.AccName.Contains(accNameLower))
                    .Select(s => s.Id)
                    .ToHashSet();

                int totalRemarks = allRemarks.Count(r =>
                    r.CustomerId == a.AccountId ||
                    (r.EnquiryId != null && accEnquiryIds.Contains(r.EnquiryId)) ||
                    (r.OrderId != null && accOrderIds.Contains(r.OrderId)) ||
                    (r.SalesCallId != null && accSalesCallIds.Contains(r.SalesCallId.Value)));

                openIssueCounts.TryGetValue(a.AccountId, out int openIssues);

                return new
                {
                    accountId = a.AccountId,
                    accountName = a.AccountName?.Trim() ?? "",
              
                    accountOwner = mappedOwnerName,
                  
                    source = a.Source ?? "-",
                    twelveMonthBusiness = a.TwelveMonthBusiness ?? 0,
                    contactName = a.ContactName ?? "-",
                    activationStatus = activationStatus,
                    status = a.Status ?? "New",
                    accountStatus = a.AccountStatus ?? "Potential",

                    remarkCount = totalRemarks,
                    issueCount = openIssues,
                    salesCallCount = a.SalesCallCount ?? 0,
                    enquiryCount = a.EnquiryCount ?? 0,
                    orderCount = a.OrderCount ?? 0
                };
            }).ToList();

            return Json(accounts);
        }


        [HttpPost]
        public async Task<IActionResult> DeleteBulk([FromBody] List<int> accountIds)
        {
            if (accountIds == null || !accountIds.Any())
            {
                return Json(new { success = false, message = "No accounts selected." });
            }

            try
            {
                var accountsToDelete = await _context.Account
                    .Where(a => accountIds.Contains(a.AccountId))
                    .ToListAsync();

                if (accountsToDelete.Any())
                {
                    _context.Account.RemoveRange(accountsToDelete);
                    await _context.SaveChangesAsync();
                    return Json(new { success = true, message = $"{accountsToDelete.Count} accounts deleted successfully." });
                }

                return Json(new { success = false, message = "Selected accounts not found." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Error deleting accounts: " + ex.Message });
            }
        }

        // --- HELPER METHOD ---
        // This recursively digs through your Roles table to find everyone below the current user
        private List<int> GetSubordinateRoleIds(List<Role> allRoles, int parentId)
        {
            var subordinateIds = new List<int>();
            var children = allRoles.Where(r => r.ParentRoleId == parentId).ToList();

            foreach (var child in children)
            {
                subordinateIds.Add(child.Id);
                // Recursively get the children of the children
                subordinateIds.AddRange(GetSubordinateRoleIds(allRoles, child.Id));
            }

            return subordinateIds;
        }
    }
}