namespace LoadGenerator;

// Set by the AppHost through the Load__ environment variables.
public sealed class LoadOptions
{
    public int PaymentsPerSecond { get; set; } = 20;

    // Payments are spread over this many accounts, so balances see repeat traffic.
    public int AccountCount { get; set; } = 50;
}
