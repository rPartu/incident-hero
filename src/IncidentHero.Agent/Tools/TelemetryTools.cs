using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Telemetry;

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
        RunAsync("query_logs", "logs", logql, start, end, async range =>
        {
            var response = await grafana.QueryLogsAsync(logql, range.Start, range.End, range.Step, LogFormatter.LineLimit, ct);
            return (response, (json, output) =>
            {
                var data = json.GetProperty("data");
                if (data.GetProperty("resultType").GetString() == "streams")
                {
                    LogFormatter.Format(data.GetProperty("result"), output);
                }
                else
                {
                    SeriesFormatter.Format(data.GetProperty("result"), output);
                }
            }, (Func<JsonElement, bool>)(json => json.GetProperty("data").GetProperty("result").GetArrayLength() == 0));
        });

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
        RunAsync("query_metrics", "metrics", promql, start, end, async range =>
        {
            var response = await grafana.QueryMetricsAsync(promql, range.Start, range.End, range.Step, ct);
            return (response, (json, output) => SeriesFormatter.Format(json.GetProperty("data").GetProperty("result"), output),
                (Func<JsonElement, bool>)(json => json.GetProperty("data").GetProperty("result").GetArrayLength() == 0));
        });

    [Description("""
        Search Tempo, the lab's traces, with TraceQL, or open one trace by its ID. A search looks like
        {resource.service.name="payments-api" && span.http.route="/payments" && duration > 1s}
        or {status = error}. It returns at most 20 traces, longest first, with the spans that matched.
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
        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var id = traceId.Trim();
            return RunAsync("query_traces", "trace", $"traceId={id}", null, null, async _ =>
            {
                var response = await grafana.GetTraceAsync(id, ct);
                return (response, (json, output) => TraceFormatter.FormatTrace(json, output), (Func<JsonElement, bool>)(_ => false));
            }, usesRange: false);
        }
        return RunAsync("query_traces", "traces", traceql ?? "", start, end, async range =>
        {
            var response = await grafana.SearchTracesAsync(traceql ?? "", range.Start, range.End, TraceFormatter.SearchLimit, TraceFormatter.SpansPerTrace, ct);
            return (response, (json, output) => TraceFormatter.FormatSearch(json.GetProperty("traces"), output),
                (Func<JsonElement, bool>)(json => json.GetProperty("traces").GetArrayLength() == 0));
        });
    }

    private async Task<string> RunAsync(
        string tool, string kind, string query, string? start, string? end,
        Func<QueryRange, Task<(BackendResponse Response, Action<JsonElement, OutputBuilder> Format, Func<JsonElement, bool> IsEmpty)>> run,
        bool usesRange = true)
    {
        var id = recorder.NextCallId();
        var stopwatch = Stopwatch.StartNew();
        string? rangeError = null;
        var range = usesRange ? QueryRange.Resolve(start, end, window, out rangeError) : new QueryRange(window.Start, window.End);
        var header = $"{id} {kind}  {query}";

        (string Outcome, string Text) result;
        if (CallNumber(id) > maxCalls)
        {
            result = ("limit", $"{header}\nLIMIT: this run's {maxCalls} queries are used up. Answer with what you have found.");
        }
        else if (range is null)
        {
            result = ("range-error", $"{header}\nRANGE ERROR: {rangeError}");
        }
        else
        {
            var (response, format, isEmpty) = await run(range);
            result = Describe(header, usesRange ? range : null, response, format, isEmpty);
        }

        recorder.Add(new ToolCall(id, tool, query, usesRange ? range?.ToString() : null, result.Outcome, result.Text, stopwatch.ElapsedMilliseconds));
        return result.Text;
    }

    // Turns a backend response into the text the model sees. Kept separate so tests can feed it saved
    // responses.
    internal static (string Outcome, string Text) Describe(
        string header, QueryRange? range, BackendResponse response, Action<JsonElement, OutputBuilder> format, Func<JsonElement, bool> isEmpty)
    {
        var rangeText = range is null ? "" : $"   range {range} UTC";
        switch (response.Outcome)
        {
            case QueryOutcome.Rejected:
                return ("query-error", $"{header}\nQUERY ERROR from {response.Backend}: {response.Body}\nThe query was not run. Correct it and try again.");
            case QueryOutcome.Timeout:
                return ("timeout", $"{header}\nTIMEOUT after {GrafanaClient.QueryTimeout.TotalSeconds:0} s: narrow the selector or the time range.");
            case QueryOutcome.BackendError:
                return ("backend-error", $"{header}\nBACKEND ERROR: {response.Body}");
            case QueryOutcome.NotFound:
                return ("no-data", $"{header}\nNo data: Tempo has no trace with that ID.");
        }

        using var json = JsonDocument.Parse(response.Body);
        if (isEmpty(json.RootElement))
        {
            return ("no-data", $"{header}\nNo data: the query is valid but matched nothing" + (range is null ? "." : $" between {QueryRange.Time(range.Start)} and {QueryRange.Time(range.End)} UTC."));
        }
        var output = new OutputBuilder().Line(header);
        if (rangeText.Length > 0)
        {
            output.Line(rangeText);
        }
        format(json.RootElement, output);
        return ("ok", output.ToString());
    }

    private static int CallNumber(string id) => int.Parse(id.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture);
}
