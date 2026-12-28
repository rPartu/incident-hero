using System.Text;
using System.Text.Json;

namespace IncidentHero.Agent.Telemetry;

// Lists what the lab's telemetry holds, from the backends themselves, so the model writes queries
// with real names instead of guessed ones: services, log fields, metric names and trace attributes.
// Read at the start of each run; nothing here is written for a particular fault.
public static class Discovery
{
    public const int Cap = 3000;

    // Metrics every collector or exporter adds, and the .NET runtime's own, which every service has
    // and which rarely say anything about the lab's behaviour. They can still be queried by name.
    private static readonly string[] IgnoredMetricPrefixes =
        ["otelcol_", "promhttp_", "scrape_", "target_info", "up", "dotnet_", "aspnetcore_memory_pool_", "kestrel_", "dns_"];

    private static readonly HashSet<string> IgnoredLogFields =
    [
        "flags", "observed_timestamp", "severity_number", "service_instance_id", "telemetry_sdk_language",
        "telemetry_sdk_name", "telemetry_sdk_version", "span_id", "SpanId", "TraceId", "ParentId", "ConnectionId", "RequestId",
    ];

    public static async Task<string> DescribeAsync(GrafanaClient grafana, IncidentWindow window, CancellationToken ct)
    {
        var start = window.BaselineStart;
        var services = await grafana.LokiLabelValuesAsync("service_name", start, window.End, ct);
        if (services.Outcome != QueryOutcome.Ok)
        {
            // Without the first answer there is nothing to investigate, so stop here.
            throw new HttpRequestException(services.Outcome == QueryOutcome.Timeout ? "Loki took too long to answer." : services.Body);
        }
        var fields = await grafana.LokiDetectedFieldsAsync("{service_name=~\".+\"}", window.Start, window.End, ct);
        var metrics = await grafana.PrometheusMetricNamesAsync(ct);
        var tags = await grafana.TempoTagsAsync(ct);
        return Describe(services, fields, metrics, tags);
    }

    internal static string Describe(BackendResponse services, BackendResponse fields, BackendResponse metrics, BackendResponse tags)
    {
        var text = new StringBuilder();
        text.AppendLine($"Services (Loki label service_name): {List(services, json => Strings(json.GetProperty("data")))}");
        text.AppendLine($"Log fields (structured metadata; filter with | Field=\"value\", group with sum by (Field)): {List(fields, LogFields)}");
        text.AppendLine($"Metric names (Prometheus): {List(metrics, MetricNames)}");
        text.AppendLine($"Trace attributes (TraceQL): {List(tags, TraceAttributes)}");
        var result = text.ToString().TrimEnd();
        return result.Length <= Cap ? result : result[..(Cap - 4)] + " ...";
    }

    private static string List(BackendResponse response, Func<JsonElement, IEnumerable<string>> read)
    {
        if (response.Outcome != QueryOutcome.Ok)
        {
            return $"(couldn't list: {response.Outcome} {response.Body})";
        }
        using var json = JsonDocument.Parse(response.Body);
        return string.Join(", ", read(json.RootElement));
    }

    private static IEnumerable<string> Strings(JsonElement array) =>
        array.EnumerateArray().Select(item => item.GetString() ?? "").Where(item => item.Length > 0).Order(StringComparer.Ordinal).ToList();

    private static IEnumerable<string> LogFields(JsonElement json) =>
        json.GetProperty("fields").EnumerateArray()
            .Select(field => field.GetProperty("label").GetString() ?? "")
            .Where(name => name.Length > 0 && !IgnoredLogFields.Contains(name) && !name.StartsWith("_p", StringComparison.Ordinal))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

    // Histograms appear once, as name_bucket with (histogram), instead of as _bucket, _count and _sum.
    private static IEnumerable<string> MetricNames(JsonElement json)
    {
        var names = Strings(json.GetProperty("data"))
            .Where(name => !IgnoredMetricPrefixes.Any(prefix => name == prefix || name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();
        var histograms = names.Where(name => name.EndsWith("_bucket", StringComparison.Ordinal)).Select(name => name[..^"_bucket".Length]).ToHashSet();
        return names
            .Where(name => !histograms.Any(h => name == h + "_count" || name == h + "_sum"))
            .Select(name => name.EndsWith("_bucket", StringComparison.Ordinal) ? $"{name} (histogram)" : name)
            .ToList();
    }

    private static IEnumerable<string> TraceAttributes(JsonElement json) =>
        json.GetProperty("scopes").EnumerateArray()
            .Where(scope => scope.GetProperty("name").GetString() is "span" or "resource")
            .SelectMany(scope => scope.GetProperty("tags").EnumerateArray().Select(tag => $"{scope.GetProperty("name").GetString()}.{tag.GetString()}"))
            .Where(name => !name.StartsWith("resource.telemetry.", StringComparison.Ordinal))
            .ToList();
}
