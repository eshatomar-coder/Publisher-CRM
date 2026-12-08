using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Publisher_CRM.Data;
using Publisher_CRM.Models;
using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;


namespace Publisher_CRM.Services
{
    public interface IBusinessCentralSyncService
    {
        Task SyncAccountsFromApiAsync();
        Task<(bool Success, string? BcCustomerNo, string? ErrorMessage)> PushAccountForActivationAsync(Account account, string? currencyCode = null, Contact? contact = null);
    }

    public class BusinessCentralSyncService : IBusinessCentralSyncService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IConfiguration _config;

        public BusinessCentralSyncService(
            IServiceScopeFactory scopeFactory,
            IHttpClientFactory httpClientFactory,
            IConfiguration config)
        {
            _scopeFactory = scopeFactory;
            _httpClientFactory = httpClientFactory;
            _config = config;
        }

        public async Task SyncAccountsFromApiAsync()
        {
            // 1. Read Settings
            var username = _config["BusinessCentral:Username"]?.Trim();
            var password = _config["BusinessCentral:Password"]?.Trim();
            var customerApiUrl = _config["BusinessCentral:CustomerApiUrl"]?.Trim();

            if (string.IsNullOrEmpty(customerApiUrl))
            {
                throw new InvalidOperationException("BusinessCentral:CustomerApiUrl is missing in appsettings.json.");
            }

            using (var scope = _scopeFactory.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await FetchAndProcessData(customerApiUrl, "bjpl", username, password, context);
                await context.SaveChangesAsync();
            }
        }

        public async Task<(bool Success, string? BcCustomerNo, string? ErrorMessage)> PushAccountForActivationAsync(Account account, string? currencyCode = null, Contact? contact = null)
        {
            var username = _config["BusinessCentral:Username"]?.Trim();
            var password = _config["BusinessCentral:Password"]?.Trim();
            var activationApiUrl = _config["BusinessCentral:ActivationApiUrl"]?.Trim();

            if (string.IsNullOrEmpty(activationApiUrl))
            {
                return (false, null, "BusinessCentral:ActivationApiUrl is missing in appsettings.json.");
            }

            // 1. Setup NTLM/Windows Authentication (same as GET)
            string domain = "";
            string user = username ?? "";
            if (!string.IsNullOrEmpty(username) && username.Contains('\\'))
            {
                var authParts = username.Split('\\');
                domain = authParts[0];
                user = authParts[1];
            }

            var handler = new HttpClientHandler
            {
                Credentials = new System.Net.NetworkCredential(user, password, domain),
                PreAuthenticate = true
            };

            string? cleanCountry = account.Country?.Trim();
            bool isIndia = string.IsNullOrWhiteSpace(cleanCountry)
                        || string.Equals(cleanCountry, "India", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(cleanCountry, "IN", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(cleanCountry, "IND", StringComparison.OrdinalIgnoreCase);

            string? bcCountryCode = isIndia ? "IN" : cleanCountry;

            string? bcPaymentTerm = NullIfBlank(account.PaymentTerm);
            if (!string.IsNullOrEmpty(bcPaymentTerm) && bcPaymentTerm.EndsWith("Days", StringComparison.OrdinalIgnoreCase))
            {
                bcPaymentTerm = bcPaymentTerm.Replace(" ", "").ToUpperInvariant();
            }

            string? gstNo = NullIfBlank(account.GSTRegistrationNo)?.ToUpperInvariant();

            // Add these 2 lines here:
            string? primaryMobile = FormatMobile10(contact?.Mobile) ?? FormatMobile10(account.Phone);
            string? primaryEmail = NullIfBlank(contact?.Email) ?? NullIfBlank(account.Email);


            // 3. Build payload (null properties are omitted so BC lookup validations don't fail on empty strings)
            // 3. Build initial POST payload (omit GST fields here so Post_Code validation doesn't wipe State_Code before GST checks)
            var payload = new BCActivationCustomerPayload
            {
                Name = NullIfBlank(account.AccountName),
                Address = NullIfBlank(account.Address),
                Address_2 = NullIfBlank(account.Address2),
                Country_Region_Code = NullIfBlank(bcCountryCode),
                State_Code = NullIfBlank(account.StateCode)?.ToUpperInvariant(),
                Post_Code = NullIfBlank(account.Postcode),
                City = NullIfBlank(account.City),
                Salesperson_Code = NullIfBlank(account.SalespersonCode),
                Payment_Terms_Code = bcPaymentTerm,
                Currency_Code = isIndia ? null : NullIfBlank(currencyCode)?.ToUpperInvariant(),
                Freight_Terms = NullIfBlank(account.Structure),
                P_A_N_No = NullIfBlank(account.PanNo)?.ToUpperInvariant(),

                Area = isIndia ? null : NullIfBlank(account.Area),

                // Posting Groups & Export GST Type
                Gen_Bus_Posting_Group = isIndia ? "DOM" : "FOR",
                Customer_Posting_Group = isIndia ? "DOM-DEBTORS" : "FOR-DEBTORS",
                GST_Customer_Type = isIndia ? null : "Export",
                // Always send Customer Status as "New" on activation
                //  Customer_Status = "New",

                // Primary Contact
                Contact = NullIfBlank(contact?.PrimaryContact),
                Position1 = NullIfBlank(contact?.Position),
                Phone_No = FormatMobile10(account.Phone) ?? primaryMobile,
                Mobile_Phone_No = primaryMobile,
                Mobile_No_1 = primaryMobile,
                E_Mail = primaryEmail,

                // Secondary Contact
                Contact_2 = NullIfBlank(contact?.SecondaryContact),
                Position2 = NullIfBlank(contact?.Position2),
                Mobile_No_2 = FormatMobile10(contact?.Mobile2),
                Email_2 = NullIfBlank(contact?.Email2),

                // Third Contact
                Contact_3 = NullIfBlank(contact?.ThirdContact),
                Position3 = NullIfBlank(contact?.Position3),
                Mobile_NO_3 = FormatMobile10(contact?.Mobile3),
                Email_3 = NullIfBlank(contact?.Email3)
            };



            var jsonOptions = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            };

            var jsonPayload = JsonSerializer.Serialize(payload, jsonOptions);
            using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

            using var client = new HttpClient(handler);
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var response = await client.PostAsync(activationApiUrl, content);
            var responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                return (false, null, $"BC API Error ({(int)response.StatusCode} {response.StatusCode}): {responseBody} | Sent Payload: {jsonPayload}");
            }

            // 4. Read auto-generated BC Customer "No" and ETag from POST response
            string? createdBcNo = null;
            string? etag = null;
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.TryGetProperty("No", out var noProp))
                {
                    createdBcNo = noProp.GetString();
                }
                if (doc.RootElement.TryGetProperty("@odata.etag", out var etagProp))
                {
                    etag = etagProp.GetString();
                }
            }
            catch
            {
                // Response was 2xx even if body didn't contain "No"
            }

            // 5. PATCH State_Code + GST fields after Post_Code is already saved
            string? stateCodeToPatch = NullIfBlank(account.StateCode)?.ToUpperInvariant();
            if (isIndia && !string.IsNullOrWhiteSpace(createdBcNo))
            {
                var patchPayload = new
                {
                    State_Code = stateCodeToPatch,
                    GST_Registration_No = isIndia ? gstNo : null,
                    GST_Registration_Type = (isIndia && !string.IsNullOrEmpty(gstNo)) ? "GSTIN" : null,
                    GST_Customer_Type = isIndia ? (!string.IsNullOrEmpty(gstNo) ? "Registered" : "Unregistered") : null
                };

                var patchJson = JsonSerializer.Serialize(patchPayload, jsonOptions);
                var patchUrl = $"{activationApiUrl.TrimEnd('/')}('{Uri.EscapeDataString(createdBcNo)}')";

                using var patchRequest = new HttpRequestMessage(new HttpMethod("PATCH"), patchUrl)
                {
                    Content = new StringContent(patchJson, Encoding.UTF8, "application/json")
                };
                patchRequest.Headers.TryAddWithoutValidation("If-Match", "*");

                var patchResponse = await client.SendAsync(patchRequest);
                var patchResponseBody = await patchResponse.Content.ReadAsStringAsync();

                if (!patchResponse.IsSuccessStatusCode)
                {
                    return (false, createdBcNo, $"BC Customer {createdBcNo} created, but GST/State PATCH failed ({(int)patchResponse.StatusCode}): {patchResponseBody} | Patch Payload: {patchJson}");
                }
            }

            return (true, createdBcNo, null);
        }

        private static string? NullIfBlank(string? value) =>
             string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string? FormatMobile10(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            var digits = new string(value.Where(char.IsDigit).ToArray());
            if (string.IsNullOrEmpty(digits)) return null;

            return digits.Length > 10 ? digits.Substring(digits.Length - 10) : digits;
        }
        // Helper method to process each API URL so we don't duplicate code
        private async Task FetchAndProcessData(string requestUrl, string targetCompany, string username, string password, ApplicationDbContext context)
        {
            // Setup NTLM/Windows Authentication
            string domain = "";
            string user = username;

            if (!string.IsNullOrEmpty(username) && username.Contains('\\'))
            {
                var authParts = username.Split('\\');
                domain = authParts[0];
                user = authParts[1];
            }

            var handler = new HttpClientHandler
            {
                Credentials = new System.Net.NetworkCredential(user, password, domain),
                PreAuthenticate = true
            };

            using var client = new HttpClient(handler);
            var response = await client.GetAsync(requestUrl);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                throw new System.Exception($"API Failed for {targetCompany}! Status: {response.StatusCode}. URL: {requestUrl} | Details: {errorContent}");
            }

            var jsonString = await response.Content.ReadAsStringAsync();
            var bcData = JsonSerializer.Deserialize<BusinessCentralCustomerResponse>(jsonString);

            if (bcData?.value == null) return;

            // Lookup: BC SalespersonCode -> CRM User RecordId (resolves to Full Name in Index & Edit)
            var salespersonToUserId = await context.Users
                .Where(u => !string.IsNullOrEmpty(u.SalespersonCode) && !string.IsNullOrEmpty(u.RecordId))
                .GroupBy(u => u.SalespersonCode!.Trim().ToUpper())
                .ToDictionaryAsync(g => g.Key, g => g.First().RecordId!.Trim());

            // Map and Save to Database
            foreach (var bcCustomer in bcData.value)
            {
                var existingAccount = context.Account.FirstOrDefault(a => a.ERPCustomerCode == bcCustomer.No);

                // Resolve Salesperson Code -> User RecordId
                string? spCode = bcCustomer.Salesperson_Code?.Trim();
                string? mappedOwnerId = (!string.IsNullOrEmpty(spCode) &&
                    salespersonToUserId.TryGetValue(spCode.ToUpper(), out var userId))
                    ? userId
                    : null;

                // Map PostCode String to Database PostCodeId
                int? mappedPostcodeId = null;
                if (!string.IsNullOrEmpty(bcCustomer.Post_Code))
                {
                    var matchedPostcode = context.Postcodes.FirstOrDefault(p => p.ZipCode == bcCustomer.Post_Code);
                    if (matchedPostcode != null)
                    {
                        mappedPostcodeId = matchedPostcode.Id;
                    }
                }

                Account? targetAccount = null;

                if (existingAccount != null)
                {
                    // Update
                    existingAccount.AccountName = bcCustomer.Name;
                    existingAccount.Email = bcCustomer.E_Mail;
                    existingAccount.Phone = !string.IsNullOrEmpty(bcCustomer.Mobile_Phone_No) ? bcCustomer.Mobile_Phone_No : bcCustomer.Phone_No;
                    existingAccount.Country = bcCustomer.Country_Region_Code;
                    existingAccount.State = bcCustomer.State_Code;
                    existingAccount.City = bcCustomer.City;
                    existingAccount.PostCodeId = mappedPostcodeId;
                    existingAccount.CustomerRelationship = bcCustomer.Customer_Relationship;
                    existingAccount.Address = bcCustomer.Address;
                    existingAccount.Address2 = bcCustomer.Address_2;
                    existingAccount.SalespersonCode = spCode;
                    if (!string.IsNullOrEmpty(mappedOwnerId))
                    {
                        existingAccount.AccountOwner = mappedOwnerId;
                    }
                    existingAccount.Location = bcCustomer.Location_Code;
                    existingAccount.Postcode = bcCustomer.Post_Code;
                    existingAccount.CompanyName = targetCompany;

                    targetAccount = existingAccount;
                }
                else
                {
                    var newAccount = new Account
                    {
                        ERPCustomerCode = bcCustomer.No,
                        AccountName = bcCustomer.Name,
                        Email = bcCustomer.E_Mail,
                        Phone = !string.IsNullOrEmpty(bcCustomer.Mobile_Phone_No) ? bcCustomer.Mobile_Phone_No : bcCustomer.Phone_No,
                        Country = bcCustomer.Country_Region_Code,
                        State = bcCustomer.State_Code,
                        City = bcCustomer.City,
                        PostCodeId = mappedPostcodeId,
                        CustomerRelationship = bcCustomer.Customer_Relationship,
                        Address = bcCustomer.Address,
                        Address2 = bcCustomer.Address_2,
                        SalespersonCode = bcCustomer.Salesperson_Code,
                        Location = bcCustomer.Location_Code,
                        Postcode = bcCustomer.Post_Code,
                        BCAccountNo = bcCustomer.No,
                        AccountStatus = bcCustomer.Status,
                        CompanyName = targetCompany,
                        Status = bcCustomer.Customer_Status,
                        PanNo = bcCustomer.P_A_N_No,
                        GSTRegistrationNo = bcCustomer.GST_Registration_No,

                        Overdue_Amount = bcCustomer.Overdue_Amount,
                        Due_Amount = bcCustomer.Due_Amount,
                        AccountOwner = mappedOwnerId ?? "zcrm_876952000000348001",

                        // Financial / Due & Location fields from BC
                        Due = bcCustomer.Due,
                        Not_Due_Amount = bcCustomer.Not_Due_Amount,
                        Past_Due_Amount = bcCustomer.Past_Due_Amount,
                        Critical_Due_Amount = bcCustomer.Critical_Due_Amount,
                        Credit_Limit_LCY = bcCustomer.Credit_Limit_LCY,
                        Payment_Terms_Code = bcCustomer.Payment_Terms_Code,
                        Balance_LCY = bcCustomer.Balance_LCY,
                        Area = bcCustomer.Area,
                        Location_Code = bcCustomer.Location_Code
                    };
                    context.Account.Add(newAccount);
                    await context.SaveChangesAsync(); // Generates newAccount.AccountId immediately
                    targetAccount = newAccount;
                }

                // Save Contact data ONLY in the Contact table linked via AccountId
                bool hasBcContactData =
                    !string.IsNullOrWhiteSpace(bcCustomer.Contact) ||
                    !string.IsNullOrWhiteSpace(bcCustomer.Contact_2) ||
                    !string.IsNullOrWhiteSpace(bcCustomer.Contact_3) ||
                    !string.IsNullOrWhiteSpace(bcCustomer.Mobile_No_1) ||
                    !string.IsNullOrWhiteSpace(bcCustomer.Mobile_Phone_No) ||
                    !string.IsNullOrWhiteSpace(bcCustomer.E_Mail);

                if (hasBcContactData)
                {
                    var existingContact = await context.Contacts.FirstOrDefaultAsync(c =>
                        c.AccountId == targetAccount.AccountId ||
                        (!string.IsNullOrEmpty(bcCustomer.No) && c.CustomerErpCode == bcCustomer.No));

                    string primaryMobile = !string.IsNullOrWhiteSpace(bcCustomer.Mobile_No_1)
                        ? bcCustomer.Mobile_No_1
                        : (!string.IsNullOrWhiteSpace(bcCustomer.Mobile_Phone_No) ? bcCustomer.Mobile_Phone_No : bcCustomer.Phone_No);

                    string fallbackLastName = !string.IsNullOrWhiteSpace(bcCustomer.Contact)
                        ? bcCustomer.Contact
                        : (!string.IsNullOrWhiteSpace(bcCustomer.Name) ? bcCustomer.Name : "Contact");

                    if (existingContact != null)
                    {
                        existingContact.AccountId = targetAccount.AccountId;
                        existingContact.AccountNameId = targetAccount.AccountId.ToString();
                        existingContact.AccountName = targetAccount.AccountName;
                        existingContact.CustomerErpCode = bcCustomer.No;
                        existingContact.BCContactNo = bcCustomer.Primary_Contact_No;
                        existingContact.SalespersonCode = bcCustomer.Salesperson_Code;

                        existingContact.PrimaryContact = bcCustomer.Contact;
                        existingContact.ContactName = bcCustomer.Contact;
                        existingContact.LastName = string.IsNullOrWhiteSpace(existingContact.LastName) ? fallbackLastName : existingContact.LastName;
                        existingContact.Position = bcCustomer.Position1;
                        existingContact.Phone = bcCustomer.Phone_No;
                        existingContact.Mobile = primaryMobile;
                        existingContact.Email = bcCustomer.E_Mail;

                        existingContact.SecondaryContact = bcCustomer.Contact_2;
                        existingContact.Position2 = bcCustomer.Position2;
                        existingContact.Mobile2 = bcCustomer.Mobile_No_2;
                        existingContact.Email2 = bcCustomer.Email_2;

                        existingContact.ThirdContact = bcCustomer.Contact_3;
                        existingContact.Position3 = bcCustomer.Position3;
                        existingContact.Mobile3 = bcCustomer.Mobile_NO_3;
                        existingContact.Email3 = bcCustomer.Email_3;
                        existingContact.ModifiedTime = DateTime.UtcNow;
                    }
                    else
                    {
                        var newContact = new Contact
                        {
                            AccountId = targetAccount.AccountId,
                            AccountNameId = targetAccount.AccountId.ToString(),
                            AccountName = targetAccount.AccountName,
                            CustomerErpCode = bcCustomer.No,
                            BCContactNo = bcCustomer.Primary_Contact_No,
                            SalespersonCode = bcCustomer.Salesperson_Code,

                            PrimaryContact = bcCustomer.Contact,
                            ContactName = bcCustomer.Contact,
                            LastName = fallbackLastName,
                            Position = bcCustomer.Position1,
                            Phone = bcCustomer.Phone_No,
                            Mobile = primaryMobile,
                            Email = bcCustomer.E_Mail,

                            SecondaryContact = bcCustomer.Contact_2,
                            Position2 = bcCustomer.Position2,
                            Mobile2 = bcCustomer.Mobile_No_2,
                            Email2 = bcCustomer.Email_2,

                            ThirdContact = bcCustomer.Contact_3,
                            Position3 = bcCustomer.Position3,
                            Mobile3 = bcCustomer.Mobile_NO_3,
                            Email3 = bcCustomer.Email_3,

                            CreatedTime = DateTime.UtcNow,
                            ModifiedTime = DateTime.UtcNow
                        };
                        context.Contacts.Add(newContact);
                    }
                }
            }
        }
    }

    public class BusinessCentralCustomerResponse
    {
        public BCCustomer[] value { get; set; }
    }

    public class BCCustomer
    {
        // Core BC fields
        public string? No { get; set; }
        public string? Name { get; set; }
        public string? Address { get; set; }
        public string? Address_2 { get; set; }
        public string? Country_Region_Code { get; set; }
        public string? State_Code { get; set; }
        public string? City { get; set; }
        public string? Post_Code { get; set; }
        public string? E_Mail { get; set; }
        public string? Customer_Relationship { get; set; }
        public bool CRM { get; set; }
        public string? CRM_ID { get; set; }
        public string? Phone_No { get; set; }
        public string? Mobile_Phone_No { get; set; }
        public string? Salesperson_Code { get; set; }
        public string? Currency_Code { get; set; }
        public string? Location_Code { get; set; }
        public string? Status { get; set; }
        public string? Customer_Status { get; set; }

        // Financial / Due & Location fields from BC
        public bool? Due { get; set; }
        public decimal? Not_Due_Amount { get; set; }
        public decimal? Past_Due_Amount { get; set; }
        public decimal? Critical_Due_Amount { get; set; }
        public decimal? Credit_Limit_LCY { get; set; }
        public string? Payment_Terms_Code { get; set; }
        public decimal? Balance_LCY { get; set; }
        public string? Area { get; set; }

        public decimal? Due_Amount { get; set; }

        public decimal? Overdue_Amount { get; set; }




        // Leftover Account fields from BC JSON

        public string? Freight_Terms { get; set; }
        public string? P_A_N_No { get; set; }
        public string? GST_Registration_No { get; set; }
        public decimal? Balance { get; set; }
        public string? Home_Page { get; set; }
        public string? No_Branches_Outlets { get; set; }
        public string? Company_Registration_No_CIN { get; set; }
        public string? Yearly_Business_Expected { get; set; }
        public string? Years_in_Operation { get; set; }
        public string? Frequency_of_Order_Expected { get; set; }
        public string? Initial_Order_Value { get; set; }
        public string? Sales_Channel { get; set; }
        public string? Customer_Region { get; set; }
        public string? Service_Zone_Code { get; set; }
        public string? Reference_Origin { get; set; }
        public string? Company_Brief_Information { get; set; }

        // Exact Contact fields from BC JSON
        public string? Primary_Contact_No { get; set; }
        public string? Contact { get; set; }
        public string? Position1 { get; set; }
        public string? Mobile_No_1 { get; set; }

        public string? Contact_2 { get; set; }
        public string? Position2 { get; set; }
        public string? Mobile_No_2 { get; set; }
        public string? Email_2 { get; set; }

        public string? Contact_3 { get; set; }
        public string? Position3 { get; set; }
        public string? Mobile_NO_3 { get; set; }
        public string? Email_3 { get; set; }


    }

    public class BCActivationCustomerPayload
    {
        public string? Name { get; set; }
        public string? Freight_Terms { get; set; }
        public string? Name_2 { get; set; }
        public string? Address { get; set; }
        public string? Address_2 { get; set; }
        public string? Address_3 { get; set; }
        public string? Country_Region_Code { get; set; }

        public string? State_Code { get; set; }// 1st
        public string? Post_Code { get; set; }           // 2nd
        public string? City { get; set; }                // 3rd

        public string? Salesperson_Code { get; set; }
        public string? Payment_Terms_Code { get; set; }
        public string? Reference_Origin { get; set; }
        public decimal? Credit_Limit_LCY { get; set; }
        public string? Currency_Code { get; set; }
        public decimal? Minimum_Order_Value { get; set; }
        public decimal? Return_Limit_Percent { get; set; }
        public string? Structure { get; set; }
        public string? Return_Freight_Terms { get; set; }
        public string? Additional_Remarks { get; set; }
        public string? P_A_N_No { get; set; }
        public string? ARN_No { get; set; }
        public string? GST_Registration_No { get; set; }
        public string? GST_Registration_Type { get; set; }
        public string? GST_Customer_Type { get; set; }

        // --- Primary, Secondary & Third Contact Details ---
        public string? Primary_Contact { get; set; }
        public string? Position { get; set; }
        public string? Phone_No { get; set; }
        public string? Mobile_Phone_No { get; set; }
        public string? E_Mail { get; set; }

        public string? Secondary_Contact { get; set; }
        public string? Position_2 { get; set; }
        public string? Mobile_2 { get; set; }
        public string? Email_2 { get; set; }

        public string? Third_Contact { get; set; }
        public string? Position_3 { get; set; }
        public string? Mobile_3 { get; set; }
        public string? Email_3 { get; set; }

        public string? Area { get; set; }
        public string? Gen_Bus_Posting_Group { get; set; }
        public string? Customer_Posting_Group { get; set; }



        // --- Primary, Secondary & Third Contact Details (Exact BC JSON keys) ---
        public string? Contact { get; set; }
        public string? Position1 { get; set; }


        public string? Mobile_No_1 { get; set; }


        public string? Contact_2 { get; set; }
        public string? Position2 { get; set; }
        public string? Mobile_No_2 { get; set; }


        public string? Contact_3 { get; set; }
        public string? Position3 { get; set; }
        public string? Mobile_NO_3 { get; set; }

        public string? Customer_Status { get; set; }

    }
}
