using Microsoft.EntityFrameworkCore;
using Publisher_CRM.Data;
using Publisher_CRM.Models;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using static Azure.Core.HttpHeader;

namespace Publisher_CRM.Services
{
    public class BcSalespersonSyncService
    {
        private readonly ApplicationDbContext _context;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IConfiguration _config;

        public BcSalespersonSyncService(
            ApplicationDbContext context,
            IHttpClientFactory httpClientFactory,
            IConfiguration config)
        {
            _context = context;
            _httpClientFactory = httpClientFactory;
            _config = config;
        }

        public async Task<(int Inserted, int Updated)> SyncAsync(CancellationToken ct = default)
        {
            var url = (_config["BusinessCentral:ApiUrl"] ?? _config["BusinessCentral:SalespersonApiUrl"])?.Trim();
            var username = _config["BusinessCentral:Username"]?.Trim();
            var password = _config["BusinessCentral:Password"];

            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var validUri))
            {
                throw new InvalidOperationException($"Invalid BusinessCentral ApiUrl in appsettings.json: '{url ?? "NULL"}'");
            }

            var client = _httpClientFactory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, validUri);

            if (!string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(password))
            {
                var basicToken = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{username}:{password}"));
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basicToken);
            }

            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(ct);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            // Supports both OData { "value": [...] } and raw JSON arrays [...]
            var salespersons = json.TrimStart().StartsWith("[")
                ? JsonSerializer.Deserialize<List<BcSalespersonDto>>(json, options) ?? new()
                : JsonSerializer.Deserialize<BcSalespersonResponse>(json, options)?.Value ?? new();

            int inserted = 0, updated = 0;

            foreach (var item in salespersons)
            {
                var code = item.Code?.Trim();
                if (string.IsNullOrWhiteSpace(code)) continue;

                var fullName = item.Name2?.Trim();
                var email = item.Email?.Trim();
                var phone = item.PhoneNo?.Trim();

                // Split Name_2 into FirstName & LastName so they aren't NULL in DB/Login
                string? firstName = null;
                string? lastName = null;
                if (!string.IsNullOrWhiteSpace(fullName))
                {
                    var parts = fullName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    firstName = parts[0];
                    lastName = parts.Length > 1 ? parts[1] : "";
                }

                var existingUser = _context.Users.Local
                    .FirstOrDefault(u => string.Equals(u.SalespersonCode, code, StringComparison.OrdinalIgnoreCase))
                    ?? await _context.Users.FirstOrDefaultAsync(u => u.SalespersonCode == code, ct);

                if (existingUser != null)
                {
                    if (!string.IsNullOrWhiteSpace(fullName))
                    {
                        existingUser.FullName = fullName;
                        existingUser.FirstName = firstName;
                        existingUser.LastName = lastName;
                    }

                    if (!string.IsNullOrWhiteSpace(email))
                        existingUser.Email = email;

                    if (!string.IsNullOrWhiteSpace(phone))
                        existingUser.Phone = phone;

                    // Do NOT touch existingUser.Role (not sent by BC)
                    existingUser.ModifiedTime = DateTime.Now;
                    existingUser.ModifiedById = "BC_SYNC";
                    updated++;
                }
                else
                {
                    _context.Users.Add(new Users
                    {
                        RecordId = Guid.NewGuid().ToString(),
                        Zuid = Guid.NewGuid().ToString(),
                        SalespersonCode = code,
                        FullName = fullName,
                        FirstName = firstName,
                        LastName = lastName,
                        Email = email,
                        Phone = phone,
                        Profile = "Sales",
                        SalesCallAssign = "",
                        UserStatus = "Active",
                        AddedTime = DateTime.Now,
                        AddedById = "BC_SYNC"
                    });
                    inserted++;
                }
            }

            await _context.SaveChangesAsync(ct);
            return (inserted, updated);
        }
    }

    public class BcSalespersonBackgroundWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<BcSalespersonBackgroundWorker> _logger;

        public BcSalespersonBackgroundWorker(
            IServiceScopeFactory scopeFactory,
            ILogger<BcSalespersonBackgroundWorker> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromDays(2));

            try
            {
                // Run once when the app starts, then every 2 days
                do
                {
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var syncService = scope.ServiceProvider.GetRequiredService<BcSalespersonSyncService>();
                        var result = await syncService.SyncAsync(stoppingToken);
                        _logger.LogInformation("BC Sync complete: {Inserted} inserted, {Updated} updated.",
                            result.Inserted, result.Updated);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogError(ex, "Business Central salesperson sync failed.");
                    }
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException)
            {
                // Graceful shutdown
            }
        }
    }
}