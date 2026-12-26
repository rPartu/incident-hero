# Add the diagnosis agent

## Why
Phase 0 is done: the lab runs, and three planted faults can be switched on, each with a known
root cause. Nothing investigates them yet. Phase 1 adds the agent itself: a Microsoft Agent
Framework (MAF) agent on a local Ollama model that reads the lab's logs, metrics and traces and
answers with a structured diagnosis, the component at fault and the category of fault, each piece
of evidence cited.

The tools are where most of the work goes. Raw telemetry is far too large for a small local model:
the poison-message loop alone writes about 190,000 log lines a minute. So each tool returns a short
summary, worked out in plain C#, of what changed compared with just before the incident. The model
gets facts it can reason over and cite, never a dump. Later phases build on the same summaries:
the eval replays recorded telemetry through them, and fix proposals rely on what they point to.

## What Changes
- **A new console app, `src/IncidentHero.Agent`**, in the existing solution, run from this repo
  like the scenario harness:

  ```bash
  dotnet run --project src/IncidentHero.Agent -- diagnose --window 10m
  ```

  It is **not** a resource in the AppHost. For a scenario, the AppHost runs from the workspace, so
  an AppHost resource would start inside the lab with the defect, restart with it, and be copied
  with it: it would be part of the system it diagnoses. A separate repo would lose the shared
  package versions, gates and harness paths for no gain, and the hosted options (MAF hosting,
  DevUI) are still preview and not needed for a CLI.
- **The workspace leaves the agent out.** The harness copies all of `src/` into the workspace,
  apart from itself. The agent's folder is excluded the same way, and the leak test checks it, so
  the agent's own prompt, category list and tools are never in the code it investigates.
- **The agent:** MAF's `ChatClientAgent` over an `IChatClient` from OllamaSharp, with instructions
  and three function tools. The model name and Ollama's address live in `appsettings.json`.
  Ollama runs on the host, outside the lab, so it can use the GPU.
- **Three telemetry tools**, each a summary, not the raw data:
  - **Logs:** counts by service and level, then the top message templates. Each template comes
    with its count against the baseline, when it was first seen, its top exception type and
    message, the top values of its structured fields, and an example trace ID. Filters: service,
    minimum level, text it contains.
  - **Metrics:** a fixed catalogue instead of free PromQL, which small models get wrong. It covers
    HTTP server rate, p95 latency and status code by route (4xx counted apart from 5xx), HTTP
    client calls by destination, database operation time, operations in flight and connections,
    resilience events by pipeline, and queue ready and unacked counts. Each row gets a short trend
    (min, max, last, and whether it rose, fell, held steady or swung).
  - **Traces:** traces grouped by shape (the root span and the operations under it), each shape
    with its count, its p95 and the operation that takes the time, including the query text of a
    slow database span. Given a trace ID, it returns that one trace as a compact tree with a short
    list of attributes.
- **Rules all three tools follow:**
  - Every summary compares the incident window with the same length of time just before it, and
    shows only what changed, saying how many unchanged rows it left out.
  - Facts only. A tool never interprets ("the timeout is too long") or suggests a cause; that is
    the model's job, and it keeps answer-key wording out of the tools.
  - Every row carries an ID the diagnosis can cite (such as `L3`, `M7`, `T2`, or a trace ID).
  - Each call's output has a hard size cap, and says when it was cut.
  - The summaries are computed in C# from data fetched through an `ITelemetrySource` interface.
    This change adds the live implementation, which queries Loki, Prometheus and Tempo through
    Grafana's datasource proxy, as `telemetry.http` does. Phase 2's snapshot replay is a second
    implementation of the same interface, so replayed runs get identical summaries.
- **A structured diagnosis:** component, category (from a fixed list of about 12, written in the
  design), mechanism, the evidence IDs it rests on, and confidence. The CLI prints it and saves it
  as JSON together with a run record: the model, every tool call and its output, tokens and
  duration. Saved outside the workspace. Evidence IDs that no tool returned are flagged in the
  run record, which is how "no invented evidence" gets checked.
- **The agent's own telemetry stays out of the lab's Grafana**, so its calls never appear in the
  data it reads.
- **`openspec/config.yaml`'s stack line is brought up to date.** MAF reached 1.0 in April 2026, and
  the core `Microsoft.Agents.AI` package is stable (1.29.0 today), so "pinned prerelease" becomes
  a pinned stable version. `Microsoft.Extensions.AI.Ollama` was abandoned at a preview, which is
  why the Ollama client is OllamaSharp.

## Capabilities

### New Capabilities
- `incident-agent/diagnosis`: the diagnosis CLI, where it runs, its model settings, the
  structured diagnosis, cited evidence and the run record.
- `incident-agent/telemetry-tools`: the three telemetry tools and what their summaries hold.
  Split from the start, because together the two would pass the ten requirements at which the
  repo splits a spec.

### Modified Capabilities
- `scenario-harness/answer-key-isolation`: the workspace also leaves out the agent's project, and
  the leak test checks it.

## Impact
- New `src/IncidentHero.Agent` project, added to `IncidentHero.slnx`.
- New packages in `Directory.Packages.props`: `Microsoft.Agents.AI` and `OllamaSharp`, each
  pinned. The agent's HTTP client and hosting reuse packages already there.
- `src/ScenarioHarness/Workspace.cs`: one more excluded path. `tests/ScenarioHarness.Tests`: the
  leak test checks it.
- New tests for the summaries, run on fixed telemetry samples with no lab and no model, so they
  run in CI. One integration test checks the live `ITelemetrySource` against the lab. Nothing in
  CI needs Ollama.
- README: Phase 1 status, Ollama as a prerequisite for the agent, and how to run a diagnosis.
- `openspec/config.yaml`: the MAF line.
- No change to the lab's services.

## Check
1. Start Ollama with the configured model.
2. Run `apply provider-timeouts`, start the lab from the workspace, wait for steady load, and run
   `trigger provider-timeouts`. Wait about 5 minutes.
3. Run `dotnet run --project src/IncidentHero.Agent -- diagnose --window 10m` from this repo.
   It prints a diagnosis with a component, a category from the list and cited evidence, and saves
   it with its run record. Every cited ID appears in the recorded tool output, and no tool output
   in the record is larger than the cap.
4. Whether the diagnosis is right is noted, not required: one run of one model isn't a result.
   Repeated runs and accuracy are Phase 2.
5. Run `reset`.

## Headline
Starts the headline's number: this is the first thing that can name a root cause at all. Two
choices made here protect it later: the evidence is citable, so invented evidence can be detected,
and the summaries come from one interface, so live and replayed runs are scored on the same input.

## Out of scope
- Reading or searching code. Telemetry is enough for the component and category of all three
  scenarios. A mechanism that only the code shows, such as poison-message's nack, is left to the
  mechanism score and later phases.
- Proposing or applying a fix, PR.md, and the throwaway worktree.
- Recording and replaying telemetry snapshots, `alert.json`, the eval runner and repeated runs
  (Phase 2).
- The golden test set: a separate Phase 1 change once the diagnosis format is settled.
- Runbook retrieval, lesson memory, serving the tools over MCP (Phase 3).
- Sub-agents, approval steps and checkpoints (Phase 4).
- Choosing the model. The design names a starting model that supports tool calling; comparing
  models is Phase 2.
