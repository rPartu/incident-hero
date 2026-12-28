using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Telemetry;
using IncidentHero.Agent.Telemetry.Results;
using IncidentHero.Agent.Tools.Formatting;

namespace IncidentHero.Agent.Tools;

// The agent's three tools. Each runs the query the model wrote, unchanged, and returns a compact,
// capped text result that starts with the call's ID. Anything the model caused (a bad query, a range
// too long, a query that took too long) comes back as text it can act on, never as an exception:
// the framework would turn an exception into a generic "the function failed".
public sealed class TelemetryTools(GrafanaClient grafana, IncidentWindow window, RunRecorder recorder, int maxCalls)
{
    [Description("""
        Run a LogQL query against Loki, the lab's logs. A query starts with a stream selector in braces,
        such as {service_name="payments-api"}, then optional filters: |= "text", | detected_level="warn",
        | SomeField="value". Counting is a metric query: sum by (detected_level) (count_over_time({service_name="payments-api"}[1m])).
        A log query returns at most 500 lines, folded by message; use a metric query to count beyond that.
        start and end are optional: ISO times, or offsets from the end of the incident window such as -20m.
        Leave both out for the incident window.
        """)]
    public Task<string> QueryLogs(
        [Description("The LogQL query.")] string logql,
        [Description("Optional start: an ISO time or an offset such as -20m.")] string? start = null,
        [Description("Optional end: an ISO time or an offset such as -10m.")] string? end = null,
        CancellationToken ct = default) =>
        QueryRangeAsync("query_logs", "logs", logql, start, end, FormatLogs,
            range => grafana.QueryLogsAsync(logql, range.Start, range.End, range.Step, LogFormatter.LineLimit, ct));

    [Description("""
        Run a PromQL query against Prometheus, the lab's metrics, over a time range. For example
        sum by (service_name, http_route, http_response_status_code) (rate(http_server_request_duration_seconds_count[1m]))
        or histogram_quantile(0.95, sum by (le, service_name) (rate(http_server_request_duration_seconds_bucket[1m]))).
        Each series comes back as its labels, min, max, mean, last and 12 spaced values; at most 20 series.
        start and end are optional: ISO times, or offsets from the end of the incident window such as -20m.
        Leave both out for the incident window.
        """)]
    public Task<string> QueryMetrics(
        [Description("The PromQL query.")] string promql,
        [Description("Optional start: an ISO time or an offset such as -20m.")] string? start = null,
        [Description("Optional end: an ISO time or an offset such as -10m.")] string? end = null,
        CancellationToken ct = default) =>
        QueryRangeAsync("query_metrics", "metrics", promql, start, end, FormatMetrics,
            range => grafana.QueryMetricsAsync(promql, range.Start, range.End, range.Step, ct));

    [Description("""
        Search Tempo, the lab's traces, with TraceQL, or open one trace by its ID. A search looks like
        {resource.service.name="payments-api" && span.http.route="/payments" && duration > 1s}
        or {status = error}. It returns at most 20 traces, with the spans that matched. When more match,
        they aren't the longest ones: raise the duration to find those.
        Give traceId instead of traceql to get that whole trace as a tree of its spans.
        start and end are optional for a search: ISO times, or offsets from the end of the incident window.
        """)]
    public Task<string> QueryTraces(
        [Description("The TraceQL search. Leave empty when giving traceId.")] string? traceql = null,
        [Description("A trace ID, from a log line or an earlier search, to open that trace.")] string? traceId = null,
        [Description("Optional start: an ISO time or an offset such as -20m.")] string? start = null,
        [Description("Optional end: an ISO time or an offset such as -10m.")] string? end = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(traceId))
        {
            var query = traceql ?? "";
            return QueryRangeAsync("query_traces", "traces", query, start, end, FormatTraceSearch,
                range => grafana.SearchTracesAsync(query, range.Start, range.End, TraceSearchFormatter.TraceLimit, TraceSearchFormatter.SpansPerTrace, ct));
        }
        var id = traceId.Trim();
        return RecordAsync("query_traces", "trace", $"traceId={id}", range: null, async heading =>
            ToolResult.FromResponse(heading, range: null, await grafana.GetTraceAsync(id, ct), FormatTrace));
    }

    // Runs a query over a time range, once the range the model gave is known to be usable.
    private Task<string> QueryRangeAsync(
        string tool, string kind, string query, string? start, string? end,
        Action<JsonElement, OutputBuilder> format, Func<QueryRange, Task<BackendResponse>> send)
    {
        var range = QueryRangeParser.Parse(start, end, window, out var error);
        return RecordAsync(tool, kind, query, range, async heading => range is null
            ? ToolResult.RangeError(heading, error!)
            : ToolResult.FromResponse(heading, range, await send(range), format));
    }

    // Gives the call its ID, runs it unless the run has used up its calls, and records the result.
    private async Task<string> RecordAsync(string tool, string kind, string query, QueryRange? range, Func<string, Task<ToolResult>> run)
    {
        var stopwatch = Stopwatch.StartNew();
        var number = recorder.NextCallNumber();
        var id = $"Q{number}";
        var heading = $"{id} {kind}  {query}";

        var result = number > maxCalls ? ToolResult.LimitReached(heading, maxCalls) : await run(heading);

        recorder.Add(new ToolCall(id, tool, query, range?.ToString(), result.Outcome, result.Text, stopwatch.ElapsedMilliseconds));
        return result.Text;
    }

    // LogQL has two kinds of query: one returns log lines, the other counts them into series.
    private static void FormatLogs(JsonElement response, OutputBuilder output)
    {
        var data = response.GetProperty("data");
        if (data.GetProperty("resultType").GetString() == "streams")
        {
            LogFormatter.Format(LogLine.ReadAll(data.GetProperty("result")), output);
        }
        else
        {
            FormatMetrics(response, output);
        }
    }

    private static void FormatMetrics(JsonElement response, OutputBuilder output) =>
        SeriesFormatter.Format(MetricSeries.ReadAll(response.GetProperty("data").GetProperty("result")), output);

    private static void FormatTraceSearch(JsonElement response, OutputBuilder output) =>
        TraceSearchFormatter.Format(FoundTrace.ReadAll(response.GetProperty("traces")), output);

    private static void FormatTrace(JsonElement response, OutputBuilder output) =>
        TraceTreeFormatter.Format(TraceSpan.ReadAll(response), output);
}
