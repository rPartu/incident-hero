using IncidentHero.Agent.Telemetry.Results;

namespace IncidentHero.Agent.Tools.Formatting;

// Writes one trace as a tree: each span under its parent, in the order they started.
//
//   load-generator client "POST" 14 ms
//     payments-api server "POST /payments" 12 ms
//       http.route=/payments
//
// Of many like spans in a row, such as retries, only the first and the last are written.
public sealed class TraceTreeFormatter
{
    private const int MaxLikeSpans = 3;
    private const int MessageLength = 300;

    // Attributes about the connection rather than the operation: local addresses and ports, sizes,
    // driver details. A search can still filter on them.
    private static readonly string[] HiddenAttributes =
        ["network.", "client.", "db.npgsql.", "messaging.message.", "url.scheme", "http.request.method"];

    private readonly OutputBuilder _output;
    private readonly ILookup<string, TraceSpan> _children;

    private TraceTreeFormatter(List<TraceSpan> spans, OutputBuilder output)
    {
        _output = output;
        _children = spans.OrderBy(span => span.Start).ToLookup(span => span.ParentId);
    }

    public static void Format(List<TraceSpan> spans, OutputBuilder output)
    {
        if (spans.Count == 0)
        {
            return;
        }
        var duration = spans.Max(span => span.End) - spans.Min(span => span.Start);
        output.Line($"   {spans.Count} spans, {ValueText.Milliseconds(duration.TotalMilliseconds)} from first start to last end");

        // A span whose parent isn't in the trace is written as a root too, so none is lost.
        var ids = spans.Select(span => span.Id).ToHashSet();
        var tree = new TraceTreeFormatter(spans, output);
        foreach (var root in spans.Where(span => !ids.Contains(span.ParentId)).OrderBy(span => span.Start))
        {
            tree.WriteSpan(root, depth: 0);
        }
    }

    private void WriteSpan(TraceSpan span, int depth)
    {
        _output.Row(FormatSpan(span, Indent(depth)));
        foreach (var likeSpans in GroupLikeSpans(_children[span.Id]))
        {
            WriteLikeSpans(likeSpans, depth + 1);
        }
    }

    private void WriteLikeSpans(List<TraceSpan> spans, int depth)
    {
        if (spans.Count <= MaxLikeSpans)
        {
            spans.ForEach(span => WriteSpan(span, depth));
            return;
        }
        WriteSpan(spans[0], depth);
        _output.Row($"{Indent(depth)}... {spans.Count - 2} more {spans[0].Service} \"{spans[0].Name}\" spans like this");
        WriteSpan(spans[^1], depth);
    }

    // Splits siblings into runs with the same service and name.
    private static List<List<TraceSpan>> GroupLikeSpans(IEnumerable<TraceSpan> siblings)
    {
        var groups = new List<List<TraceSpan>>();
        foreach (var span in siblings)
        {
            var previous = groups.LastOrDefault()?[0];
            if (previous?.Service == span.Service && previous.Name == span.Name)
            {
                groups[^1].Add(span);
            }
            else
            {
                groups.Add([span]);
            }
        }
        return groups;
    }

    private static string FormatSpan(TraceSpan span, string indent)
    {
        var duration = ValueText.Milliseconds((span.End - span.Start).TotalMilliseconds);
        var status = span.Status.Length > 0 ? $" status {span.Status}" : "";
        var message = span.StatusMessage.Length > 0 ? $": {ValueText.Short(span.StatusMessage, MessageLength)}" : "";
        var text = new List<string> { $"{indent}{span.Service} {span.Kind} \"{span.Name}\" {duration}{status}{message}" };

        var attributes = span.Attributes.Where(attribute => !IsHidden(attribute.Key)).ToList();
        if (attributes.Count > 0)
        {
            text.Add($"{indent}  {AttributeText.Join(attributes)}");
        }
        text.AddRange(span.Events.Select(e => $"{indent}  {FormatEvent(e)}"));
        return string.Join('\n', text);
    }

    private static string FormatEvent(SpanEvent spanEvent)
    {
        var attributes = spanEvent.Attributes.Where(attribute => attribute.Key != "exception.stacktrace").ToList();
        return attributes.Count == 0 ? $"event {spanEvent.Name}" : $"event {spanEvent.Name}: {AttributeText.Join(attributes)}";
    }

    private static bool IsHidden(string attribute) =>
        HiddenAttributes.Any(prefix => attribute.StartsWith(prefix, StringComparison.Ordinal));

    private static string Indent(int depth) => new(' ', 3 + depth * 2);
}
