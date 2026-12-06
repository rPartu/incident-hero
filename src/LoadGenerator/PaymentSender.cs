using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace LoadGenerator;

public sealed class PaymentSender(HttpClient httpClient, IOptions<LoadOptions> options, ILogger<PaymentSender> logger)
{
    // Sends one payment with its own idempotency key, so it is new load and not a replay.
    // A failure is logged and dropped: the generator never retries.
    public async Task SendAsync(CancellationToken cancellationToken)
    {
        var accountId = $"acc-{Random.Shared.Next(options.Value.AccountCount)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/payments")
        {
            Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } },
            Content = JsonContent.Create(new { accountId, amountMinor = Random.Shared.Next(100, 5000), currency = "GBP" }),
        };

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Payment for {AccountId} failed with status {StatusCode}", accountId, (int)response.StatusCode);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Payment for {AccountId} could not be sent", accountId);
        }
    }
}
