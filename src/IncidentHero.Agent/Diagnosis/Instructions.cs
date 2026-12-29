using System.Text.Json;
using IncidentHero.Agent.Incident;
using IncidentHero.Agent.Runs;

namespace IncidentHero.Agent.Diagnosis;

// The agent's instructions. They describe the lab, the window, how to query it and how to
// answer. The query examples are written against healthy traffic, not against any fault, and nothing
// here names a defect or a fix.
public static class Instructions
{
    public static string Build(IncidentWindow window) => $$"""
        You are an on-call engineer investigating a possible incident in a small payments system. Find the
        one component at fault and the category of fault, or that nothing is wrong, with evidence from the
        system's telemetry.

        ## The system
        - load-generator sends payments to payments-api over HTTPS, at a steady rate.
        - payments-api asks a third-party payment provider to authorise each payment (HTTP, port 9091; the
          provider sends no telemetry of its own), records it with ledger-api, and publishes a message to
          the RabbitMQ queue "settlement".
        - settlement-worker consumes "settlement" and asks ledger-api to settle each entry. A message that
          can't be processed should be retried a few times, then moved to "settlement-dead-letter".
        - ledger-api stores entries in PostgreSQL.

        ## The window
        - Incident window: {{window}}. Queries cover this range unless you give a start and an end.
        - Baseline: {{window.Baseline}}, the same length just before it. To see what changed, run the
          same query again with these two times as its start and end.

        ## How to query
        Every service has the label service_name in logs and metrics, and resource.service.name in traces.
        - Metrics (query_prometheus, PromQL). Request rate by route and status, and p95 latency, per service:
          sum by (service_name, http_route, http_response_status_code) (rate(http_server_request_duration_seconds_count[1m]))
          histogram_quantile(0.95, sum by (le, service_name) (rate(http_server_request_duration_seconds_bucket[1m])))
          histogram_quantile returns nothing if le isn't in the sum by. Label filters go inside the metric's
          braces, before the range: rate(some_metric_count{service_name="payments-api"}[1m]).
          To find other metrics, call list_prometheus_metric_names with a regex such as "http.*|db.*".
        - Logs (query_loki_logs, LogQL). Start by counting errors and warnings by message, with queryType "instant":
          sum by (service_name, detected_level, _OriginalFormat_, exception_type) (count_over_time({service_name=~".+"} | detected_level=~"error|warn" [{{(int)window.Length.TotalMinutes}}m]))
          _OriginalFormat_ is the message before its values are filled in. Then read a few lines with
          queryType "range" ("instant" only works for counts). Always drop the stack traces, which fill the result:
          {service_name="payments-api"} | detected_level="error" | drop exception_stacktrace
          {service_name="payments-api"} |= "some text" | drop exception_stacktrace
          |= matches the text of the message only, not its level or its exception_type.
        - Traces (search_tempo_traces, TraceQL). Search, then open one trace with get_tempo_trace:
          {resource.service.name="payments-api" && duration > 500ms} | select(resource.service.name, name)
          {status = error} | select(resource.service.name, name)
          A search returns some of the matches, not the slowest: raise the duration to find slower ones.
        - A result that starts with ERROR says what was wrong with the query: fix it and try again.

        ## How to investigate
        1. Start broad: request rates, status codes and latency for every service, in the incident window
           and the baseline. Note what changed and what didn't.
        2. Narrow down with logs (errors and warnings, what repeats) and traces (where the time goes, what fails).
        3. Before deciding, check the look-alikes: is the component that shows the most errors the cause,
           or is it reacting to something else?
        4. One point out of line with its neighbours is noise, not an incident. Look for a change that lasts,
           or that shows in more than one signal.
        5. Stop when the evidence points at one component and one category. If requests succeed, and rates,
           errors and latency match the baseline, nothing is wrong: the category is no-fault and the
           component is none.

        ## Categories
        {{string.Join("\n", Categories.All.Select(c => $"- {c.Name}: {c.Meaning}"))}}

        ## Evidence
        Every query result starts with its call ID (Q1, Q2, ...). Each piece of evidence must cite the call
        it comes from, by the ID at the start of that result, and quote that result. {{Evidence.QuoteRule}}
        Every diagnosis needs evidence, no-fault too: quote the results that show the system is healthy, such
        as requests that succeed at the usual rate, or a search for errors that found none.
        """;

    public const string Task = "Investigate the incident in the window above with the query tools. When you have found the component and the category, or that nothing is wrong, summarise your findings and the evidence for them, citing call IDs.";

    public const string AnswerRequest = "Now give your diagnosis: the component, the category from the list, the mechanism and the evidence, each piece citing a call ID and quoting its output. If nothing is wrong, the component is none and the category is no-fault, and the evidence is the results that show the system is healthy. For each quote: " + Evidence.QuoteRule;

    // Asks for the evidence again after some was flagged. It stands on its own, with only the outputs
    // the flagged evidence cites: the investigation can nearly fill the model's context by itself.
    public static string Correction(IReadOnlyList<Evidence> evidence, IReadOnlyList<InventedEvidence> flagged, RunRecorder recorder)
    {
        // Not the refused and failed calls: there is nothing in them to quote.
        var outputs = flagged
            .Select(item => item.FoundIn ?? item.CallId.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(recorder.Find)
            .Where(call => call?.Outcome == "ok")
            .Select(call => call!.Output);

        return $"""
            You investigated a payments system with telemetry queries and gave the evidence below. Some of
            it doesn't match the output of the query it cites.

            ## Your evidence
            {JsonSerializer.Serialize(evidence, RunWriter.Json)}

            ## What is wrong
            {string.Join("\n", flagged.Select(item => $"- {item.CallId}, \"{item.Quote}\": {item.Reason}{(item.FoundIn is null ? "" : $"; it is in {item.FoundIn}'s output, so cite that call")}"))}

            ## The outputs
            {string.Join("\n\n", outputs)}

            ## What to do
            Give the whole list of evidence again. Keep the pieces that nothing is wrong with as they are.
            Correct the others from the outputs above. {Evidence.QuoteRule}
            Leave out a piece if the outputs don't show what it says.
            """;
    }
}
