using System.Text.Json;
using IncidentHero.Agent.Telemetry;
using IncidentHero.Agent.Tools.Formatting;

namespace IncidentHero.Agent.Tools;

// What a tool call gives back: the text the model reads, and the outcome kept in the run record.
// Every text starts with the heading, which holds the call's ID.
public sealed record ToolResult(string Outcome, string Text)
{
    public static ToolResult LimitReached(string heading, int maxCalls) =>
        new("limit", $"{heading}\nLIMIT: this run's {maxCalls} queries are used up. Answer with what you have found.");

    public static ToolResult RangeError(string heading, string error) =>
        new("range-error", $"{heading}\nRANGE ERROR: {error}");

    // Range is null for a query that has none, such as opening a trace by its ID.
    public static ToolResult FromResponse(
        string heading, QueryRange? range, BackendResponse response, Action<JsonElement, OutputBuilder> format) =>
        response.Outcome switch
        {
            QueryOutcome.Ok => FromAnswer(heading, range, response.Body, format),
            QueryOutcome.Rejected => new("query-error", $"{heading}\nQUERY ERROR from {response.Backend}: {response.Body}\nThe query was not run. Correct it and try again."),
            QueryOutcome.NotFound => new("no-data", $"{heading}\nNo data: Tempo has no trace with that ID."),
            QueryOutcome.Timeout => new("timeout", $"{heading}\nTIMEOUT after {GrafanaClient.QueryTimeout.TotalSeconds:0} s: narrow the selector or the time range."),
            _ => new("backend-error", $"{heading}\nBACKEND ERROR: {response.Body}"),
        };

    private static ToolResult FromAnswer(string heading, QueryRange? range, string body, Action<JsonElement, OutputBuilder> format)
    {
        using var json = JsonDocument.Parse(body);
        var output = new OutputBuilder(range is null ? heading : $"{heading}\n   range {range} UTC");
        format(json.RootElement, output);

        if (output.IsEmpty)
        {
            var where = range is null ? "" : $" between {ValueText.Time(range.Start)} and {ValueText.Time(range.End)} UTC";
            return new("no-data", $"{heading}\nNo data: the query is valid but matched nothing{where}. A name that doesn't exist also gives no data: check the names against the lists in your instructions.");
        }
        return new("ok", output.ToString());
    }
}
