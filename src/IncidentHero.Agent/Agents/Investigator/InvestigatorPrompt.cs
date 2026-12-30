using IncidentHero.Agent.Agents.Analyst;
using IncidentHero.Agent.Analysis;
using IncidentHero.Agent.Incident;

namespace IncidentHero.Agent.Agents.Investigator;

// What the investigator is told. The instructions describe the lab, the window, how to query it and how to
// answer. The query examples are written against healthy traffic, not against any fault, and nothing
// here names a defect or a fix.
public static class InvestigatorPrompt
{
    // An example with a label filter: the model copies the examples, and puts a filter in the wrong place
    // when none shows one.
    public const string OneServiceQuery = """sum by (http_route, http_response_status_code) (rate(http_server_request_duration_seconds_count{service_name="payments-api"}[1m]))""";

    public static string Instructions(IncidentWindow window) => $$"""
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
        - Incident window: {{window}}. Queries cover this range unless you give start and end.
        - Baseline: {{window.Baseline}}, the same length just before it. To see whether a problem
          was already there, run the same query again with these two times as start and end.

        ## How to query
        Every service has the label service_name in logs and metrics, and resource.service.name in traces.
        - Metrics (query_prometheus, PromQL). Request rate by route and status, and p95 latency, per service:
          sum by (service_name, http_route, http_response_status_code) (rate(http_server_request_duration_seconds_count[1m]))
          histogram_quantile(0.95, sum by (le, service_name) (rate(http_server_request_duration_seconds_bucket[1m])))
          histogram_quantile returns nothing if le isn't in the sum by. The requests of one service:
          {{OneServiceQuery}}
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
        1. Start broad: request rates, status codes and latency for every service in the incident window.
           Judge the window on its own: requests that fail or take seconds, or errors that repeat, are a fault.
        2. Use the baseline to see when it started. If the baseline shows the same failures, the incident
           started before it. That doesn't make them normal: find the cause.
        3. Narrow down with logs (errors and warnings, what repeats) and traces (where the time goes, what fails).
        4. Before deciding, check the look-alikes: is the component that shows the most errors the cause,
           or is it reacting to something else?
        5. One point out of line with its neighbours is noise, not an incident. Look for a problem that lasts,
           or that shows in more than one signal.
        6. Stop when the evidence points at one component and one category. Only if requests succeed, at
           normal latency and without repeated errors, is nothing wrong: the category is no-fault and the
           component is none.

        ## Categories
        {{string.Join("\n", Categories.All.Select(c => $"- {c.Name}: {c.Meaning}"))}}

        ## Evidence
        Every query result starts with its call ID (Q1, Q2, ...). Each piece of evidence must cite the call
        it comes from, by the ID at the start of that result, and quote that result. {{AnalystPrompt.QuoteRule}}
        Every diagnosis needs evidence, no-fault too: quote the results that show the system is healthy, such
        as requests that succeed at the usual rate, or a search for errors that found none.
        """;

    public const string Task = "Investigate the incident in the window above with the query tools. When you have found the component and the category, or that nothing is wrong, summarise your findings and the evidence for them, citing call IDs.";

    // Sent when the queries are used up.
    public const string WriteFindings = "Your queries are used up. Write your findings now: the component and the category, or that nothing is wrong, and the evidence for them, citing call IDs.";
}
