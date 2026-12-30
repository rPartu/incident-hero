# Make the agent's queries count

## Why
A run may make 15 queries, and all 18 live runs so far used every one. Much of that is wasted, so the
agent decides with less than it could have seen:
- **78 of the 270 queries failed (29%).** The largest cause, 37 of them, is the name of the time range: the
  metrics tool calls it `startTime`, the log tool `startRfc3339` and the trace search `start`. The model
  gets the right names in each tool's schema, and still uses one tool's names on another, often again
  right after reading the error. The next
  largest, 19, is a PromQL label filter written after the closing bracket instead of inside the metric.
- **9 of the 18 investigations ended with no findings, or one sentence.** The model keeps asking for queries
  after the limit (81 refused calls) until the run is cut off. The analyst then works from raw query
  results only.
- **One run gave no answer.** The analyst used its whole output limit of 4,096 tokens without writing any
  JSON, most likely on thinking. The run was lost, although the findings named the right component.

## What changes
- **A tidy-up first, of the classes this change touches.** `Program` and `DiagnosisRunner` do more than one job,
  and the two tool classes' names don't say that they belong to Grafana's MCP server. It changes
  one behaviour: when the server no longer offers a tool the agent needs, the agent says which one instead of crashing.
- **One pair of names for the time range.** Every tool that takes a time range calls it `start` and `end`,
  whatever Grafana's MCP server calls it. The instructions use those names too.
- **A filtered metrics query in the instructions,** written out in full, in place of the sentence that
  explains where label filters go.
- **The investigation always ends with findings.** Once the queries are used up, the agent is asked to
  write its findings and can't ask for more queries.
- **The analyst answers without thinking,** so its output limit goes to the answer. The investigator still
  thinks.

## Out of scope
- **A higher query limit or a longer context.** First see what 15 working queries give. The largest
  answer request so far was about 27,000 of the 32,768 tokens, so more queries would need more context.
- **Correcting a failed query in code,** or not counting it towards the limit. The model still sees the error and
  fixes the query itself.
- **Better quotes, and a latency query required before `no-fault`.** Phase 2 measures both first.
- **Offering the model all 20 of the server's tools.** Their descriptions take about 28,000 characters on every
  turn, against 8,700 for the five it gets, and more similar tools are easier to mix up.
- **Different investigation steps, categories or models.**

## Headline claim
It moves "names the correct root cause in X% of runs". More of each run's queries return something, the
analyst gets findings to work from, and fewer runs are lost without an answer. It doesn't promise a
higher score: Phase 2 measures that.

## Capabilities

### New Capabilities
None.

### Modified Capabilities
- `incident-agent/telemetry-tools`: every tool takes its time range under the same two names, and the
  instructions show a filtered metrics query. A tool that the server doesn't offer is reported by name.
- `incident-agent/diagnosis`: an investigation that uses up its queries still ends with written findings,
  and the analyst answers without thinking.

## Impact
- **Code:** `src/IncidentHero.Agent/Agents/`: the investigator's tools, prompt and agent, and the analyst's
  settings. The tidy-up also touches `Program.cs`, `Runs/` and `Analysis/`.
- **Run records:** `run.json` keeps its format. Its recorded time arguments are named `start` and `end`.
- **Tests:** `tests/IncidentHero.Agent.Tests`: the names each tool offers, a scripted model that keeps
  asking for queries, and what is sent to the model server for the analyst.
- **No new packages**, and no change to the lab, the MCP server or the scenarios.

## Check
1. The agent's tests pass, including those that run its tools against a real lab.
2. Run `diagnose --window 5m` three times on a healthy lab and three times on `provider-timeouts`, with the configured
   model. Every run has findings and an answer, and no query fails because of a time argument's name.
3. Compare with the 18 runs above and note the share of failed queries, the answers and the flagged quotes.
   They are noted, not required: six runs are too few to prove a change in accuracy. If the answers look
   worse without thinking, that part is dropped.
