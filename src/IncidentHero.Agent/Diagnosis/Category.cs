using System.Text.Json.Serialization;

namespace IncidentHero.Agent.Diagnosis;

// The fixed list of fault categories, and no-fault for a healthy lab. Written so that none names a
// particular fault's mechanism.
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
    [JsonStringEnumMemberName("no-fault")] NoFault,
}
