using System.ComponentModel;
using System.Text.Json.Serialization;

namespace IncidentHero.Agent.Diagnosis;

// The agent's answer. Its JSON schema is what the model is asked to fill in, so the descriptions here
// are instructions to the model too.
public sealed record Diagnosis(
    [property: Description("The one component at fault: a lab service such as payments-api, or a dependency seen from a service, such as the payment provider, the database or the broker.")]
    string Component,
    [property: Description("The category of fault, from the list.")]
    Category Category,
    [property: Description("In one or two sentences, how the fault produces what the telemetry shows.")]
    string Mechanism,
    [property: Description("The observations the diagnosis rests on, each citing the query call it comes from.")]
    IReadOnlyList<Evidence> Evidence,
    [property: Description("How sure you are, from 0 to 1.")]
    double Confidence);

public sealed record Evidence(
    [property: Description("The ID of the query call, such as Q3.")]
    string CallId,
    [property: Description("Text or a number copied exactly from that call's output.")]
    string Quote,
    [property: Description("What it shows, in one sentence.")]
    string Observation);

// The fixed list of fault categories. Written so that none names a particular fault's mechanism.
[JsonConverter(typeof(JsonStringEnumConverter<Category>))]
public enum Category
{
    [JsonStringEnumMemberName("dependency-slow")] DependencySlow,
    [JsonStringEnumMemberName("dependency-failing")] DependencyFailing,
    [JsonStringEnumMemberName("resilience-misconfigured")] ResilienceMisconfigured,
    [JsonStringEnumMemberName("query-performance")] QueryPerformance,
    [JsonStringEnumMemberName("database-contention")] DatabaseContention,
    [JsonStringEnumMemberName("message-handling")] MessageHandling,
    [JsonStringEnumMemberName("consumer-throughput")] ConsumerThroughput,
    [JsonStringEnumMemberName("configuration-change")] ConfigurationChange,
    [JsonStringEnumMemberName("code-defect")] CodeDefect,
    [JsonStringEnumMemberName("resource-exhaustion")] ResourceExhaustion,
    [JsonStringEnumMemberName("traffic-change")] TrafficChange,
    [JsonStringEnumMemberName("data-problem")] DataProblem,
}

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
    ];
}
