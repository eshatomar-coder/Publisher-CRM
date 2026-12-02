using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Publisher_CRM.Services
{
    public class BusinessCentralBackgroundWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<BusinessCentralBackgroundWorker> _logger;

        public BusinessCentralBackgroundWorker(
            IServiceScopeFactory scopeFactory,
            ILogger<BusinessCentralBackgroundWorker> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Business Central Customer Sync Worker started.");

            // Runs every 2 hours
            using var timer = new PeriodicTimer(TimeSpan.FromHours(2));

            try
            {
                // Run immediately on startup, then every 2 hours
                do
                {
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var syncService = scope.ServiceProvider.GetRequiredService<IBusinessCentralSyncService>();

                        _logger.LogInformation("Starting Business Central Customer Sync at {time}", DateTimeOffset.Now);

                        await syncService.SyncAccountsFromApiAsync();

                        _logger.LogInformation("Completed Business Central Customer Sync at {time}", DateTimeOffset.Now);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogError(ex, "Business Central customer sync failed.");
                    }
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Business Central Customer Sync Worker is stopping.");
            }
        }
    }
}