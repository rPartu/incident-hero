using Microsoft.Extensions.Options;

namespace LoadGenerator;

// Fixed request rate (open model): every tick starts a payment without waiting for the previous one,
// so a slow system shows up as higher latency, not as a lower send rate.
public sealed class LoadGeneratorService(PaymentSender sender, IOptions<LoadOptions> options, ILogger<LoadGeneratorService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var rate = options.Value.PaymentsPerSecond;
        logger.LogInformation(
            "Sending {PaymentsPerSecond} payments per second across {AccountCount} accounts",
            rate, options.Value.AccountCount);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0 / rate));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            _ = sender.SendAsync(stoppingToken);
        }
    }
}
