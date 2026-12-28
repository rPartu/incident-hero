namespace PaymentsApi.PendingPayments;

public sealed class PendingPaymentVoiderOptions
{
    // How often the voider looks for payments that never finished.
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(10);

    // How long an entry may stay pending before it is voided. Longer than the slowest payment can
    // take (about 3 s at the provider plus 30 s for each of the two ledger calls), so a payment that
    // is still going through is never cancelled.
    public TimeSpan PendingCutoff { get; set; } = TimeSpan.FromSeconds(90);
}
