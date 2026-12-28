# Tasks

## 1. Find out what the backends and the model really give us

- [x] 1.1 With the dev lab running under load, send through Grafana's proxy, by hand, the discovery calls from decision 10 (Loki labels, and detected fields if the API exists in this Loki version; Prometheus metric names; Tempo tags) and one LogQL log query, one LogQL metric query, one PromQL range query, one TraceQL search and one trace by ID. Save each response, shortened, as a test fixture in `tests/IncidentHero.Agent.Tests/Fixtures/` and note in the change's `notes.md` where the fields sit (stream labels, structured metadata, `parentSpanId`, `status`). Verify:
  - every call in decision 4 and decision 10 returns data from the dev lab, and any that doesn't is fixed in the design;
  - the discovery lists, after the filtering in decision 10, fit in 3,000 characters, or the notes say what to cut.
- [x] 1.2 Send a broken query of each kind (LogQL syntax error, an unknown PromQL function, a bad TraceQL attribute), an empty-result query and a deliberately slow one (a log query over 2 hours with no filter), and save the responses as fixtures. Record in the notes each backend's status code and error text. Verify:
  - each response maps to exactly one row of decision 5's table, and the table is corrected if not;
  - the notes give the time the slow query took, and the 30 s limit is kept or changed with a reason.
- [x] 1.3 (done with the live runs instead of a sample, and without `qwen3:8b`: see the notes) On the machine that will run the Check (needs Ollama and a GPU; can't be done in a cloud container), pull `qwen3.5:4b` and `qwen3:8b` (decision 3) and run a 20-line console sample with each: `OllamaApiClient` as `IChatClient` with `num_ctx` 32768, `ChatClientAgent` with one dummy tool, one tool call, then `RunAsync<T>` on a second agent with no tools, and one request to write a LogQL count by field for a given selector. Record the GPU and its memory, each model's memory use with that context (`ollama ps`), tokens per second, and whether the tool call, the structured answer and the query are right. Verify:
  - neither model spills to the CPU (`ollama ps` shows 100% GPU), or the context is cut until it doesn't and the notes say to what;
  - the better model, the Ollama version and the context length are recorded, and go into `appsettings.json`;
  - the two-call approach in decision 9 works, or the notes say what failed and the design is updated.

## 2. The project, its settings and the workspace exclusion

- [x] 2.1 Add `src/IncidentHero.Agent` (Exe, net11.0) to `IncidentHero.slnx`, `Microsoft.Agents.AI` and `OllamaSharp` to `Directory.Packages.props` (pinned, with a comment each), and the `Agent` settings from decision 3 to `appsettings.json` with an options class. `Program.cs` reads `diagnose [--window <n>m | --from <time> --to <time>]` (default 10 m, printed), reports failures as decision 15 says, and for now prints the incident and baseline windows and exits. Verify:
  - `dotnet build` and `dotnet format --verify-no-changes` pass;
  - with no lab running, `diagnose` exits 1 naming `http://localhost:3000`; with Ollama stopped, it exits 1 naming its endpoint; with a model name that isn't pulled, it exits 1 and asks whether the model is pulled;
  - an unknown command, a bad `--window`, or `--from` after `--to` prints usage and exits 1.
- [x] 2.2 Exclude `src/IncidentHero.Agent` in `Workspace.IncludedPaths` (decision 2), and add `src/IncidentHero.Agent` and `tests/IncidentHero.Agent.Tests` to the leak test's answer-key paths, with a test that fails when a workspace contains either. Add `tests/IncidentHero.Agent.Tests` (xUnit v3, referencing the agent project) to the solution. Verify:
  - `ScenarioHarness.Tests` passes;
  - a workspace built for each scenario has no agent folder, and its solution file lists no agent project;
  - temporarily removing the exclusion line makes the leak test fail, naming the file (then put it back);
  - `dotnet build` passes inside a workspace.

## 3. Running queries, and errors

- [x] 3.1 Write the Grafana client the three tools share: fixed datasource UIDs and API paths, the query as an encoded parameter only, GET only, time ranges (absolute or relative to the incident window's end, at most 2 hours), the 30 s timeout, and the result kinds from decision 5. Unit-test it with fake HTTP responses from the fixtures of 1.2. Verify:
  - the tests pass: each error kind gives its message, none throws, and a query containing a URL or `../` is only ever sent as the `query` parameter;
  - a range over 2 hours and a start after the end each give a range error without calling Grafana.
- [x] 3.2 Write `OutputBuilder` (decision 8): the call ID and query line, the 6,000-character cap and its "cut" line, and shared number and time formatting. Unit-test the cap and the IDs. Verify:
  - the tests pass, including: output over the cap is cut at a row boundary with the right count; call IDs run `Q1`, `Q2`, … in a run.

## 4. The three tools

- [x] 4.1 `query_metrics`: the range query with the step from decision 4, and series formatting from decision 7, shared with LogQL metric queries. Unit tests from fixtures: statistics and 12 spaced values, common labels printed once, sorting, the 20-series limit, `NaN`. Verify:
  - the tests pass;
  - against the dev lab, the p95-by-service query from `telemetry.http` prints one row per service, under the cap.
- [x] 4.2 `query_logs`: log queries with folding and the line limit (decision 6), and metric queries through 4.1's formatter. Unit tests from fixtures: identical lines folded with counts and first/last times, lines differing by an ID kept apart, the "limit reached" line, a metric query giving series. Verify:
  - the tests pass;
  - against the dev lab, a query for one service's lines and a `sum by (detected_level) (count_over_time(...))` both come back under the cap.
- [x] 4.3 `query_traces`: TraceQL search, and trace by ID as a tree (decision 8). Unit tests from fixtures: search listing ordered by duration, a tree built from `parentSpanId`, resource attributes left out, more than 3 like siblings collapsed. Verify:
  - the tests pass;
  - a trace ID from a dev lab log line prints a tree that matches what Grafana shows for it.
- [x] 4.4 Add the lab test class from decision 16: each tool gets data back from an Aspire test lab. Verify:
  - the lab tests pass, and `dotnet test` passes for the whole solution.

## 5. The agent, its answer and its record

- [x] 5.1 Write the discovery step (decision 10), the instructions with the query-language guide and examples (decision 9), the category list (decision 11), `Diagnosis`, `Evidence` and the `Category` enum, and the two-call run, with `MaxToolCalls` set on the function-invoking client. Verify:
  - `diagnose` against the dev lab with the configured model completes and prints a diagnosis (on the machine from 1.3);
  - the instructions and the query examples name no scenario, and no defect or fix from any answer key (search them for each answer key's root-cause terms).
- [x] 5.2 `RunRecorder`, the citation check (decision 12), and writing `artifacts/runs/<timestamp>/`, including the failed-format path. Agent-loop tests with a scripted fake `IChatClient` (decision 16): one tool call, then a diagnosis with a correct quote, a quote not in the cited output, and a citation of a call that doesn't exist; and an answer with an unknown category. Verify:
  - the tests pass: exactly the two bad citations are listed as invented, each with its reason; the unknown category gives a failed run with the raw answer saved and no `diagnosis.json`;
  - `run.json` holds every call's query and exact output, the count of rejected queries per tool, both agents' models, both calls' token counts and the duration.

## 6. Docs

- [x] 6.1 README: Phase 1 row "In progress"; Ollama as a prerequisite for the agent only; a "Diagnosing" section (pull the model, run `diagnose`, where the results go); and the agent test project in the test table. `openspec/config.yaml`: "Microsoft Agent Framework (pinned stable release)", and the replay line from decision 13. Verify:
  - every command in the new README section runs as written;
  - `dotnet test` passes for all four test projects, and CI is green on the branch.

## 7. Check

- [x] 7.1 Run the proposal's Check on the machine from 1.3, with provider-timeouts: apply, start the lab from the workspace, wait 20 minutes so that the baseline is healthy traffic, trigger, wait 5 minutes, `diagnose --window 10m`, then `reset`. Record in `notes.md` the diagnosis, the number of tool calls and how many were rejected queries, tokens, duration, the largest tool output in characters, and whether the component and category match decision 11's intent. Verify:
  - the run saved `diagnosis.json` and `run.json`, with a category from the list;
  - `inventedEvidence` is empty, or the notes list what was invented;
  - no tool output in `run.json` is over 6,000 characters;
  - after `reset`, the workspace is gone and the normal lab starts.
