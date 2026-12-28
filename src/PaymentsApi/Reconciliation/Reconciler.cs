using Microsoft.Extensions.Options;
using PaymentsApi.Clients;
using Polly;

namespace PaymentsApi.Reconciliation;

// Undoes payments that stopped partway: an entry still pending after the cut-off belongs to a
// payment whose client got an error, so it is voided at the provider and in the ledger. The entry
// is claimed first (Pending -> Voiding), which stops a late retry from completing it; it is only
// marked Voided once the provider has confirmed the void, so a failed void is tried again next run.
public sealed class Reconciler(
    IServiceScopeFactory scopes,
    IHttpClientFactory httpClients,
    IOptions<ReconciliationOptions> options,
    ReconciliationMetrics metrics,
    ILogger<Reconciler> logger) : BackgroundService
{
    // The ledger client the reconciler polls with, registered in Program.cs without request logging.
    public const string LedgerHttpClientName = "reconciler-ledger";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException)
            {
                // ledger-api couldn't list the entries; the next tick tries again.
                logger.LogError(ex, "Reconciliation run failed");
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        // Fresh HTTP clients each run, so their handlers rotate as they would per request.
        using var scope = scopes.CreateScope();
        var ledger = new LedgerClient(httpClients.CreateClient(LedgerHttpClientName));
        var provider = scope.ServiceProvider.GetRequiredService<ProviderClient>();

        var pending = await ledger.ListAsync("Pending", TimeSpan.Zero, cancellationToken);
        var voiding = (await ledger.ListAsync("Voiding", TimeSpan.Zero, cancellationToken)).ToList();
        metrics.Record(pending.Count, voiding.Count);

        foreach (var entry in await ledger.ListAsync("Pending", options.Value.PendingCutoff, cancellationToken))
        {
            if (await TryAsync(entry, "Claim", () => ledger.MoveAsync(entry.EntryId, "Voiding", cancellationToken)))
            {
                voiding.Add(entry);
            }
            else
            {
                logger.LogInformation("Entry {EntryId} moved on before it could be voided", entry.EntryId);
            }
        }

        foreach (var entry in voiding)
        {
            var voided = await TryAsync(entry, "Void", async () =>
            {
                await provider.VoidAsync(entry.IdempotencyKey, cancellationToken);
                return await ledger.MoveAsync(entry.EntryId, "Voided", cancellationToken);
            });
            if (voided)
            {
                logger.LogWarning(
                    "Entry {EntryId} voided: payment with idempotency key {IdempotencyKey} never finished",
                    entry.EntryId, entry.IdempotencyKey);
            }
        }
    }

    // Runs one step for one entry, so a failure leaves that entry for the next run without stopping
    // this run's other entries.
    private async Task<bool> TryAsync(ListedEntry entry, string step, Func<Task<bool>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException)
        {
            logger.LogError(
                ex, "{Step} failed for entry {EntryId} with idempotency key {IdempotencyKey}; retrying next run",
                step, entry.EntryId, entry.IdempotencyKey);
            return false;
        }
    }
}
