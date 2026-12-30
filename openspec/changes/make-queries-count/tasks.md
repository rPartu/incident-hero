# Tasks

## 1. Queries that work

- [ ] 1.1 Offer every time range as `start` and `end` (design decision 1): `GrafanaTools` gives `QueryTool` the
  server's two names where they differ, `QueryTool` replaces them in the schema, the call and the result, and
  `RecordedTool` offers that schema. Verify with tests in `QueryToolTests` and `RecordedToolTests`:
  - the offered schema has `start` and `end`, also where a description mentions them, and not the server's names;
  - the server gets its own names, for given times and for the defaults, and the recorded arguments have `start` and `end`;
  - a time given under the server's own name is used, and the default doesn't replace it;
  - the server's error lists `start` and `end` as the valid arguments;
  - a tool that already uses `start` and `end` is left as it is.
- [ ] 1.2 Update the instructions (decision 4): a full filtered metrics query in place of the sentence about where
  filters go, and `start` and `end` named in the baseline line. Verify: the prompt has no other name for the time
  range, and the filtered query is the one that 1.3 runs.
- [ ] 1.3 Extend `GrafanaLabTests` for the real MCP server. Verify, with Docker running:
  - every tool offered to the model that takes a time range takes `start` and `end`, and no schema has `startTime`,
    `endTime`, `startRfc3339` or `endRfc3339`;
  - the same `start` and `end` work on the metrics, log and trace search tools;
  - the instructions' filtered query returns payments-api's requests and no ledger-api route.

## 2. Findings and an answer on every run

- [ ] 2.1 Ask for the findings once the queries are used up (decision 2): the step in `InvestigatorAgent` between the
  function-calling loop and the model, and its text in `InvestigatorPrompt`. Verify with scripted models in
  `DiagnosisRunnerTests`:
  - after the last allowed query, the next request has no tools and ends with the request for findings, and what the
    model writes is in `Findings` and in the analyst's messages;
  - a model that stops with queries left is never asked;
  - several queries in one turn that pass the limit are refused and recorded, then the findings are asked for;
  - a model that asks for a query even then is refused, and asked again until the loop's limit.
- [ ] 2.2 Turn the analyst's thinking off (decision 3). Verify: a test shows that only the request for the structured
  answer has the reasoning effort `None`, and one that uses the real OllamaSharp client finds `"think":false` in the
  body it sends.

## 3. Verification

- [ ] 3.1 Before the live runs: build with no warnings, `dotnet format --verify-no-changes` is clean, and all four
  test projects pass. Read the README's "Diagnosing an incident" against the new behaviour and correct what
  no longer holds.
- [ ] 3.2 Run the proposal's Check on a machine with a GPU for the model, and record it in the change's `notes.md`:
  1. Three runs of `diagnose --window 5m` on a healthy lab that has been up for more than twice the window.
  2. Three on `provider-timeouts`, the first within 5 minutes of the trigger, so that its baseline is healthy.
  3. Required: every run has findings and an answer, and no query fails because of a time argument's name.
  4. Noted, next to the 18 earlier runs: failed and refused queries, answers, flagged quotes, and the size of the
     answer request. If the answers look worse without thinking, undo 2.2 and its requirement.
