using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Publisher_CRM.Data;
using Publisher_CRM.Models;
using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Publisher_CRM.Services
{
    public interface IBusinessCentralSyncService
    {
        Task SyncAccountsFromApiAsync();
        Task<(bool Success, string? BcCustomerNo, string? ErrorMessage)> PushAccountForActivationAsync(Account account, string? currencyCode = null);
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

        public async Task<(bool Success, string? BcCustomerNo, string? ErrorMessage)> PushAccountForActivationAsync(Account account, string? currencyCode = null)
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

            // 2. Normalize Country, Payment Terms, and GST
            bool isIndia = string.Equals(account.Country, "India", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(account.Country, "IN", StringComparison.OrdinalIgnoreCase);

            string? bcCountryCode = isIndia ? "IN" : account.Country?.Trim();

            string? bcPaymentTerm = NullIfBlank(account.PaymentTerm);
            if (!string.IsNullOrEmpty(bcPaymentTerm) && bcPaymentTerm.EndsWith("Days", StringComparison.OrdinalIgnoreCase))
            {
                bcPaymentTerm = bcPaymentTerm.Replace(" ", "").ToUpperInvariant();
            }

            string? gstNo = NullIfBlank(account.GSTRegistrationNo)?.ToUpperInvariant();

            // 3. Build payload (null properties are omitted so BC lookup validations don't fail on empty strings)
            var payload = new BCActivationCustomerPayload
            {
                Name = NullIfBlank(account.AccountName),
                Address = NullIfBlank(account.Address),
                Address_2 = NullIfBlank(account.Address2),
                Country_Region_Code = NullIfBlank(bcCountryCode),
                State_Code = isIndia ? NullIfBlank(account.StateCode)?.ToUpperInvariant() : null,
                Post_Code = NullIfBlank(account.Postcode),
                City = NullIfBlank(account.City),
                Salesperson_Code = NullIfBlank(account.SalespersonCode),
                Payment_Terms_Code = bcPaymentTerm,
                Currency_Code = isIndia ? null : NullIfBlank(currencyCode)?.ToUpperInvariant(),
                Structure = NullIfBlank(account.Structure),
                P_A_N_No = NullIfBlank(account.PanNo)?.ToUpperInvariant(),
                GST_Registration_No = gstNo,
                GST_Registration_Type = !string.IsNullOrEmpty(gstNo) ? "GSTIN" : null,
                GST_Customer_Type = !string.IsNullOrEmpty(gstNo) ? "Registered" : "Unregistered"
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
                return (false, null, $"BC API Error ({(int)response.StatusCode} {response.StatusCode}): {responseBody}");
            }

            // 4. Read auto-generated BC Customer "No" from response
            string? createdBcNo = null;
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.TryGetProperty("No", out var noProp))
                {
                    createdBcNo = noProp.GetString();
                }
            }
            catch
            {
                // Response was 2xx even if body didn't contain "No"
            }

            return (true, createdBcNo, null);
        }

        private static string? NullIfBlank(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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

            // Map and Save to Database
            foreach (var bcCustomer in bcData.value)
            {
                var existingAccount = context.Account.FirstOrDefault(a => a.ERPCustomerCode == bcCustomer.No);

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
                    existingAccount.SalespersonCode = bcCustomer.Salesperson_Code;
                    existingAccount.Location = bcCustomer.Location_Code;
                    existingAccount.Postcode = bcCustomer.Post_Code;
                    existingAccount.CompanyName = targetCompany;
                }
                else
                {
                    // Insert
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
                        AccountOwner = "zcrm_876952000000348001"
                    };
                    context.Account.Add(newAccount);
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
        // These property names MUST exactly match the JSON keys from your BC API
        public string No { get; set; }
        public string Name { get; set; }
        public string Address { get; set; }
        public string Address_2 { get; set; }
        public string Country_Region_Code { get; set; }
        public string State_Code { get; set; }
        public string City { get; set; }
        public string Post_Code { get; set; }
        public string E_Mail { get; set; }
        public string Customer_Relationship { get; set; }
        public bool CRM { get; set; }
        public string CRM_ID { get; set; }
        public string Phone_No { get; set; }
        public string Mobile_Phone_No { get; set; }
        public string Salesperson_Code { get; set; }
        public string Currency_Code { get; set; }
        public string Location_Code { get; set; }
        public string Status { get; set; }
    }

    public class BCActivationCustomerPayload
    {
        public string? Name { get; set; }
        public string? Name_2 { get; set; }
        public string? Address { get; set; }
        public string? Address_2 { get; set; }
        public string? Address_3 { get; set; }
        public string? State_Code { get; set; }
        public string? Post_Code { get; set; }
        public string? City { get; set; }
        public string? Country_Region_Code { get; set; }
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
    }
}