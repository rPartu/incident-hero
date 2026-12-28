using System.Diagnostics.Metrics;

namespace PaymentsApi.PendingPayments;

// Exports how many payments are unfinished, so a voider that falls behind shows in Grafana.
// The gauge reports the counts from the voider's last run whenever OpenTelemetry collects it.
public sealed class UnfinishedEntriesGauge
{
    public const string MeterName = "PaymentsApi.PendingPayments";

    private long _pending;
    private long _voiding;

    public UnfinishedEntriesGauge(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        meter.CreateObservableGauge(
            "payments.unfinished_entries",
            () => new[]
            {
                new Measurement<long>(Interlocked.Read(ref _pending), new KeyValuePair<string, object?>("status", "pending")),
                new Measurement<long>(Interlocked.Read(ref _voiding), new KeyValuePair<string, object?>("status", "voiding")),
            },
            unit: "{entry}",
            description: "Ledger entries whose payment hasn't finished, by status.");
    }

    public void Record(long pending, long voiding)
    {
        Interlocked.Exchange(ref _pending, pending);
        Interlocked.Exchange(ref _voiding, voiding);
    }
}
