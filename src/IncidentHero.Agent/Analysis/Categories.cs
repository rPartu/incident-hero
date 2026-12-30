namespace IncidentHero.Agent.Analysis;

public static class Categories
{
    // One line each, in the instructions.
    public static readonly IReadOnlyList<(string Name, string Meaning)> All =
    [
        ("dependency-slow", "something a service calls is slow, and the caller copes as designed"),
        ("dependency-failing", "something a service calls returns errors or is unreachable"),
        ("resilience-misconfigured", "timeouts, retries or circuit breakers set so that they make a problem worse"),
        ("query-performance", "a database query is slow because of how it runs (its plan, an index, a scan)"),
        ("database-contention", "locks, the connection pool or database capacity limit throughput"),
        ("message-handling", "how a consumer acknowledges, retries or sets aside messages"),
        ("consumer-throughput", "a consumer can't keep up with its queue"),
        ("configuration-change", "a setting or feature flag changed what a service does"),
        ("code-defect", "application logic is wrong (an exception, a wrong result)"),
        ("resource-exhaustion", "CPU, memory, threads or disk run out"),
        ("traffic-change", "more, or different, incoming traffic than before"),
        ("data-problem", "the data itself is wrong, duplicated or unexpected"),
        ("no-fault", "the system is healthy: requests succeed, at normal latency, without repeated errors. Errors that the baseline shows too are still a fault. The component is none"),
    ];
}
