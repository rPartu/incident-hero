using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IncidentHero.Agent.Telemetry;

public enum Backend { Loki, Prometheus, Tempo }

public enum QueryOutcome
{
    Ok,
    // The backend refused the query: a syntax error, an unknown function. Body holds its message.
    Rejected,
    // Only for a trace ID that Tempo doesn't have.
    NotFound,
    Timeout,
    // Grafana or the backend failed for a reason that isn't the query. Body says what happened.
    BackendError,
}

public sealed record BackendResponse(Backend Backend, QueryOutcome Outcome, string Body);

// Sends read-only queries to Loki, Prometheus and Tempo through Grafana's datasource proxy
// (/api/datasources/proxy/uid/<uid>/<path>), as telemetry.http does. The datasource UIDs and API
// paths are fixed here: text from the model only ever becomes a query parameter, so it can't reach
// any other Grafana API. Every request is a GET.
public sealed partial class GrafanaClient(HttpClient http)
{
    public static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(30);

    public Uri? BaseAddress => http.BaseAddress;

    public Task<BackendResponse> QueryLogsAsync(string logQl, DateTimeOffset start, DateTimeOffset end, TimeSpan step, int limit, CancellationToken ct) =>
        GetAsync(Backend.Loki, "loki/loki/api/v1/query_range", ct,
            ("query", logQl), ("start", Rfc3339(start)), ("end", Rfc3339(end)), ("step", Seconds(step)),
            ("limit", limit.ToString(CultureInfo.InvariantCulture)), ("direction", "backward"));

    public Task<BackendResponse> QueryMetricsAsync(string promQl, DateTimeOffset start, DateTimeOffset end, TimeSpan step, CancellationToken ct) =>
        GetAsync(Backend.Prometheus, "prometheus/api/v1/query_range", ct,
            ("query", promQl), ("start", Unix(start)), ("end", Unix(end)), ("step", Seconds(step)));

    public Task<BackendResponse> SearchTracesAsync(string traceQl, DateTimeOffset start, DateTimeOffset end, int limit, int spansPerSpanSet, CancellationToken ct) =>
        GetAsync(Backend.Tempo, "tempo/api/search", ct,
            ("q", traceQl), ("start", Unix(start)), ("end", Unix(end)),
            ("limit", limit.ToString(CultureInfo.InvariantCulture)), ("spss", spansPerSpanSet.ToString(CultureInfo.InvariantCulture)));

    // A trace ID goes into the path, so it must be hex and nothing else.
    public async Task<BackendResponse> GetTraceAsync(string traceId, CancellationToken ct)
    {
        if (!TraceIdPattern().IsMatch(traceId))
        {
            return new(Backend.Tempo, QueryOutcome.Rejected, $"'{traceId}' is not a trace ID: a trace ID is up to 32 hexadecimal characters.");
        }
        return await GetAsync(Backend.Tempo, $"tempo/api/traces/{traceId.ToLowerInvariant()}", ct);
    }

    // Discovery calls, made once at the start of a run (see Discovery.cs).
    public Task<BackendResponse> LokiLabelValuesAsync(string label, DateTimeOffset start, DateTimeOffset end, CancellationToken ct) =>
        GetAsync(Backend.Loki, $"loki/loki/api/v1/label/{label}/values", ct, ("start", Rfc3339(start)), ("end", Rfc3339(end)));

    public Task<BackendResponse> LokiDetectedFieldsAsync(string logQl, DateTimeOffset start, DateTimeOffset end, CancellationToken ct) =>
        GetAsync(Backend.Loki, "loki/loki/api/v1/detected_fields", ct, ("query", logQl), ("start", Rfc3339(start)), ("end", Rfc3339(end)));

    public Task<BackendResponse> PrometheusMetricNamesAsync(CancellationToken ct) =>
        GetAsync(Backend.Prometheus, "prometheus/api/v1/label/__name__/values", ct);

    public Task<BackendResponse> TempoTagsAsync(CancellationToken ct) =>
        GetAsync(Backend.Tempo, "tempo/api/v2/search/tags", ct);

    private async Task<BackendResponse> GetAsync(Backend backend, string path, CancellationToken ct, params (string Name, string Value)[] parameters)
    {
        var query = string.Join('&', parameters.Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value)}"));
        var url = $"/api/datasources/proxy/uid/{path}{(query.Length > 0 ? "?" + query : "")}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(QueryTimeout);
        try
        {
            using var response = await http.GetAsync(url, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            var status = (int)response.StatusCode;
            return status switch
            {
                >= 200 and < 300 when IsPrometheusError(body, out var message) => new(backend, QueryOutcome.Rejected, message),
                >= 200 and < 300 => new(backend, QueryOutcome.Ok, body),
                404 when backend == Backend.Tempo => new(backend, QueryOutcome.NotFound, ""),
                400 or 422 => new(backend, QueryOutcome.Rejected, IsPrometheusError(body, out var message) ? message : body.Trim()),
                _ => new(backend, QueryOutcome.BackendError, $"{backend} answered {status}: {Shorten(body)}"),
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(backend, QueryOutcome.Timeout, "");
        }
        catch (HttpRequestException ex)
        {
            return new(backend, QueryOutcome.BackendError, $"couldn't reach Grafana at {http.BaseAddress}: {ex.Message}");
        }
    }

    // Prometheus reports a bad query as {"status":"error","error":"..."}.
    private static bool IsPrometheusError(string body, out string message)
    {
        message = "";
        if (!body.StartsWith('{'))
        {
            return false;
        }
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.TryGetProperty("status", out var status) && status.GetString() == "error"
                && json.RootElement.TryGetProperty("error", out var error))
            {
                message = error.GetString() ?? "";
                return true;
            }
        }
        catch (JsonException)
        {
        }
        return false;
    }

    private static string Shorten(string text) => text.Length <= 200 ? text.Trim() : text[..200].Trim() + "...";

    private static string Rfc3339(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    private static string Unix(DateTimeOffset time) => time.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    private static string Seconds(TimeSpan span) => $"{(int)span.TotalSeconds}s";

    [GeneratedRegex("^[0-9a-fA-F]{1,32}$")]
    private static partial Regex TraceIdPattern();
}
