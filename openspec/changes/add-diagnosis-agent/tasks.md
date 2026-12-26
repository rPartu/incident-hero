# Tasks

## 1. Find out what the telemetry and the model really give us

- [ ] 1.1 With the dev lab running under load, query Loki for a few lines from each service and record in the change's `notes.md`: the structured-metadata names for the message template (`{OriginalFormat}` or what Loki made of it), the exception fields and the log fields (`EntryId`, `Redelivered`, `DeliveryTag`); whether `sum by (<template field>) (count_over_time(...))` works; and how long that query takes over 10 minutes of baseline load. Decide between the two template approaches in decision 5 and record the choice. Verify:
  - each of the seven Signal queries in decision 6 returns series from the dev lab, and any that return none are fixed in the design;
  - one Tempo `/api/search` and one `/api/traces/<id>` response are saved in the notes (shortened), showing where `parentSpanId`, `kind`, `status` and the attributes sit.
- [ ] 1.2 Apply `poison-message`, start the lab from the workspace, trigger it and wait 5 minutes. Run the logs, metrics and traces queries by hand and record in the notes how long each takes, how many distinct templates and trace shapes there are, and how long the summaries would be. Then `reset`. Verify:
  - each count query finishes in under 10 s at 190,000 lines a minute, or the notes say which query to change and how;
  - the notes give an estimated size for each summary, under the 6,000-character cap, or say what to cut.
- [ ] 1.3 On the machine that will run the Check (needs Ollama and a GPU; can't be done in a cloud container), pull the candidate model and run a 20-line console sample: `OllamaApiClient` as `IChatClient`, `ChatClientAgent` with one dummy tool, one tool call, then `RunAsync<T>` with `ChatToolMode.None`. Record the model, its size, the GPU, tokens per second, and whether the tool call and the structured answer both work. Verify:
  - the model's name and the Ollama version are recorded, and the model goes into `appsettings.json`;
  - the two-call approach in decision 9 works, or the notes say what failed and the design is updated.

## 2. The project, its settings and the workspace exclusion

- [ ] 2.1 Add `src/IncidentHero.Agent` (Exe, net11.0) to `IncidentHero.slnx`, `Microsoft.Agents.AI` and `OllamaSharp` to `Directory.Packages.props` (pinned, with a comment each), and the `Agent` settings from decision 3 to `appsettings.json` with an options class. `Program.cs` reads `diagnose [--window <n>m]` (default 10 m, printed), runs the checks from decision 13, and for now prints the window and exits. Verify:
  - `dotnet build` and `dotnet format --verify-no-changes` pass;
  - with no lab running, `diagnose` exits 1 naming `http://localhost:3000`; with Ollama stopped, it exits 1 naming its endpoint; with a model name that isn't pulled, it prints the `ollama pull` command;
  - an unknown command or a bad `--window` prints usage and exits 1.
- [ ] 2.2 Exclude `src/IncidentHero.Agent` in `Workspace.IncludedPaths` (decision 2), and add `src/IncidentHero.Agent` and `tests/IncidentHero.Agent.Tests` to the leak test's answer-key paths, with a test that fails when a workspace contains either. Add `tests/IncidentHero.Agent.Tests` (xUnit v3, referencing the agent project) to the solution, with one placeholder test. Verify:
  - `ScenarioHarness.Tests` passes;
  - a workspace built for each scenario has no agent folder, and its solution file lists no agent project;
  - temporarily removing the exclusion line makes the leak test fail, naming the file (then put it back);
  - `dotnet build` passes inside a workspace.

## 3. Telemetry source and the shared summary rules

- [ ] 3.1 Write `ITelemetrySource` and its records (decision 4) and `GrafanaTelemetrySource`, with a typed `HttpClient` on the Grafana base address, using the queries from 1.1. Add a lab test class to `IncidentHero.Agent.Tests` (Aspire testing host, as in the integration tests) that posts a payment and checks each method returns its data. Verify:
  - the lab test passes;
  - a Loki, Prometheus or Tempo error (bad query, 5xx) reaches the caller as an exception naming the backend and the status, not as empty data.
- [ ] 3.2 Write `SummaryBuilder` (decision 8): windows fixed per run, baseline comparison, the change threshold, sorting, the "N unchanged rows hidden" line, row IDs from a hash of the row key with collision extension, the 6,000-character cap and its "N dropped" line, and the trend words from decision 6. Unit-test each against the telemetry-tools spec's scenarios. Verify:
  - the tests pass, including: the same input twice gives byte-identical output; the same row in two calls has the same ID; output over the cap is cut with the right count.

## 4. The three tools

- [ ] 4.1 Metrics tool: the catalogue from decision 6 as `Signal` values, the summary, and its `AIFunction` with `[Description]`s on the method and its `service` filter. Unit tests from fakes: a route whose rate rises only in 404s, a queue with 1 unacked and 0 ready, a swinging in-flight count, unchanged rows hidden. Verify:
  - the tests pass;
  - against the dev lab under steady load, the tool reports nothing changed (or only noise it hides), and its output is under the cap.
- [ ] 4.2 Logs tool: counts by service and level, templates (the approach chosen in 1.1), per-template details and field values (decision 5), filters `service`, `minLevel` and `contains`. Unit tests from fakes: one template with one distinct field value, an exception's type and message, a template new in the incident, filters. Verify:
  - the tests pass;
  - against the dev lab, one call takes under 10 s and its output is under the cap.
- [ ] 4.3 Traces tool, search mode: the default sample and the filters, shape building with collapsed repeats, self-time, p50/p95, slow `db.query.text`, example IDs (decision 7). Unit tests from fake traces: three sequential failing client calls collapse to `×3` with the exception type; consumer-rooted traces form their own shape; a slow database span shows its query text cut to 300 characters. Verify:
  - the tests pass;
  - against the dev lab, the default call takes under 15 s and its output is under the cap.
- [ ] 4.4 Traces tool, single-trace mode: given `traceId`, the tree with the attribute allowlist and repeats collapsed past 3. Unit tests from a fake trace. Verify:
  - the tests pass;
  - a trace ID from a dev lab log line prints a tree that matches what Grafana shows for it.

## 5. The agent, its answer and its record

- [ ] 5.1 Write the instructions and the category list (decisions 9 and 10), `Diagnosis`, `Evidence` and the `Category` enum, and the two-call run on one `AgentSession`, with `MaxToolCalls` set on the function-invoking client. Verify:
  - `diagnose` against the dev lab with the configured model completes and prints a diagnosis (on the machine from 1.3);
  - the instructions name no scenario, and no defect or fix from any answer key (search them for each answer key's root-cause terms).
- [ ] 5.2 `RunRecorder`, the invented-evidence check, and writing `artifacts/runs/<timestamp>/` (decision 11), including the failed-format path. Agent-loop tests with a scripted fake `IChatClient` (decision 14): one tool call, then a diagnosis citing one real and one made-up ID; and an answer with an unknown category. Verify:
  - the tests pass: the made-up ID, and only it, is listed as invented; the unknown category gives a failed run with the raw answer saved and no `diagnosis.json`;
  - `run.json` holds every tool call's exact output, the model, both calls' token counts and the duration.

## 6. Docs

- [ ] 6.1 README: Phase 1 row "In progress"; Ollama as a prerequisite for the agent only; a "Diagnosing" section (pull the model, run `diagnose`, where the results go); and the agent test project in the test table. `openspec/config.yaml`: "Microsoft Agent Framework (pinned stable release)". Verify:
  - every command in the new README section runs as written;
  - `dotnet test` passes for all four test projects, and CI is green on the branch.

## 7. Check

- [ ] 7.1 Run the proposal's Check on the machine from 1.3, with provider-timeouts: apply, start the lab from the workspace, trigger, wait 5 minutes, `diagnose --window 10m`, then `reset`. Record in `notes.md` the diagnosis, the number of tool calls, tokens, duration, the largest tool output in characters, and whether the component and category match decision 10's intent. Verify:
  - the run saved `diagnosis.json` and `run.json`, with a category from the list;
  - `inventedEvidence` is empty, or the notes list what was invented;
  - no tool output in `run.json` is over 6,000 characters;
  - after `reset`, the workspace is gone and the normal lab starts.
