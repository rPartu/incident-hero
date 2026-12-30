# Tasks

## 1. Tidy-up

- [x] 1.1 Move the printing of a result from `Program` to `Runs/ConsoleReport.cs` (design decision 1). Verify: a test
  reads what it writes for a diagnosis, for one with a replaced component and invented evidence, and for a run
  without a diagnosis, and it is what `Program` prints today.
- [x] 1.2 Move the rules of a diagnosis from `DiagnosisRunner` to `Diagnosis.Check()` (decision 1). Verify: the tests in
  `DiagnosisRunnerTests` pass unchanged.
- [x] 1.3 Rename `GrafanaTools` to `GrafanaMcp`, `QueryTool` to `GrafanaTool` and `RecordedTool` to `InvestigatorTool`, list the tools the agent gets
  in `NeededTools`, and call the server with the MCP client's `CallAsync` (decision 1). The tests get an in-memory MCP
  server in `Support/`. Verify: the agent's tests pass, those against a real lab included, no old name is left in
  `src/`, `tests/` or the README, and `Read` no longer tells result types apart.
- [x] 1.4 Stop with the tool's name and the server's address when the server doesn't offer a tool the agent needs.
  Verify: a test connects to an in-memory server without `query_loki_logs` and finds that name in the message.

## 2. Queries that work

- [x] 2.1 Offer every time range as `start` and `end` (decision 2): `GrafanaTool` finds the server's two names in the
  tool's schema and replaces them in the schema, the call and the result, and `InvestigatorTool` offers that schema.
  Verify with tests in `GrafanaToolTests` and `InvestigatorToolTests`:
  - the offered schema has `start` and `end`, also where a description mentions them, and not the server's names;
  - the server gets its own names, for given times and for the defaults, and the recorded arguments have `start` and `end`;
  - a time given under the server's own name is used, and the default doesn't replace it;
  - the server's error lists `start` and `end` as the valid arguments;
  - a tool that already uses `start` and `end`, and one without a time range, are left as they are.
- [x] 2.2 Update the instructions (decision 5): a full filtered metrics query in place of the sentence about where
  filters go, and `start` and `end` named in the baseline line. Verify: the prompt has no other name for the time
  range, and the filtered query is the one that 2.3 runs.
- [x] 2.3 Extend `GrafanaLabTests` for the real MCP server. Verify, with Docker running:
  - every tool offered to the model that takes a time range takes `start` and `end`, and no schema has `startTime`,
    `endTime`, `startRfc3339` or `endRfc3339`;
  - the same `start` and `end` work on the metrics, log and trace search tools;
  - the instructions' filtered query returns payments-api's requests and no ledger-api route.

## 3. Findings and an answer on every run

- [x] 3.1 Ask for the findings once the queries are used up (decision 3): the step in `InvestigatorAgent` between the
  function-calling loop and the model, and its text in `InvestigatorPrompt`. Verify with scripted models in
  `DiagnosisRunnerTests`:
  - after the last allowed query, the next request has no tools and ends with the request for findings, and what the
    model writes is in `Findings` and in the analyst's messages;
  - a model that stops with queries left is never asked;
  - several queries in one turn that pass the limit are refused and recorded, then the findings are asked for;
  - a model that asks for a query even then is refused, and asked again until the loop's limit.
- [x] 3.2 (Undone after the first live runs, see `notes.md`.) Turn the analyst's thinking off (decision 4). Verify: a test shows that only the request for the structured
  answer has the reasoning effort `None`, and one that uses the real OllamaSharp client finds `"think":false` in the
  body it sends.

## 4. Verification

- [x] 4.1 Before the live runs: build with no warnings, `dotnet format --verify-no-changes` is clean, and all four
  test projects pass. Read the README's "Diagnosing an incident" against the new behaviour and correct what
  no longer holds.
- [x] 4.2 Run the proposal's Check on a machine with a GPU for the model, and record it in the change's `notes.md`:
  1. Three runs of `diagnose --window 5m` on a healthy lab that has been up for more than twice the window.
  2. Three on `provider-timeouts`, the first within 5 minutes of the trigger, so that its baseline is healthy.
  3. Required: every run has findings and an answer, and no query fails because of a time argument's name.
  4. Noted, next to the 18 earlier runs: failed and refused queries, answers, flagged quotes, and the size of the
     answer request. If the answers look worse without thinking, undo 3.2 and its requirement.
