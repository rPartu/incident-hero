# Add the diagnosis agent

## Why
Phase 0 is done: the lab runs, and three planted faults can be switched on, each with a known
root cause. Nothing investigates them yet. Phase 1 adds the agent itself: a Microsoft Agent
Framework (MAF) agent on a local Ollama model that reads the lab's logs, metrics and traces and
answers with a structured diagnosis, the component at fault and the category of fault, each piece
of evidence cited.

The agent writes its own queries: LogQL for Loki, PromQL for Prometheus and TraceQL for Tempo,
the same languages the runbooks use. An earlier draft gave it fixed summaries instead, but those
only answer the questions someone planned in advance, which limits the agent to faults already
imagined.

What the tools still do is keep each answer small enough for a small local model to read. The
poison-message loop alone writes about 190,000 log lines a minute, so a query result is compacted
and capped before the model sees it, and the agent is pointed at counting queries for volume.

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
- **Three query tools**, one per backend, each taking a query the agent writes and an optional
  time range (the incident window by default):
  - **`query_logs`** runs LogQL. A log query returns at most 100 lines, newest first, with
    identical messages folded into one line with a count, and says when more lines matched. A
    metric query (`count_over_time`, `sum by`) returns series, as `query_metrics` does.
  - **`query_metrics`** runs PromQL over the range and returns each series as its labels, its
    minimum, maximum, mean and last value, and about 12 evenly spaced values, at most 20 series.
  - **`query_traces`** runs a TraceQL search and returns up to 20 matching traces (root service
    and operation, duration, the matched spans). Given a trace ID, it returns that trace as a
    compact tree of its spans with their attributes.
- **Rules all three tools follow:**
  - A query the backend rejects comes back to the model as a tool result holding the backend's
    own error message and the query, so the model can correct it. A valid query that matched
    nothing says so in different words, so the two are never confused.
  - Each call's output has a hard size cap, and says when it was cut.
  - The tools only read. The agent supplies a query, never a URL, so it can reach the three
    backends' query APIs through Grafana and nothing else in Grafana.
  - Every call gets an ID (`Q1`, `Q2`, …) that the diagnosis cites.
  - The same data and the same query give the same output.
- **What the agent knows about the telemetry.** At the start of a run the agent lists what exists,
  from the backends themselves: Loki's labels and log fields, Prometheus's metric names and Tempo's
  attributes. It puts that list in the instructions, with a short guide to the three query
  languages. Nothing in it is written for a particular fault.
- **A structured diagnosis:** component, category (from a fixed list of about 12, written in the
  design), mechanism, its evidence, and confidence. Each piece of evidence cites the query call
  it comes from and quotes the value or text it relies on. The CLI prints the diagnosis and saves
  it as JSON together with a run record: the model, every query with its output, query errors,
  tokens and duration. Saved outside the workspace. Evidence whose call doesn't exist, or whose
  quote isn't in that call's output, is flagged in the run record, which is how "no invented
  evidence" gets checked.
- **The agent's own telemetry stays out of the lab's Grafana**, so its calls never appear in the
  data it reads.
- **`openspec/config.yaml`'s replay line changes.** It says replay goes "through the same
  ITelemetrySource interface used live". With agent-written queries there is no such interface,
  so Phase 2 replays by restoring a recording of the telemetry backends' data and pointing the
  same tools at it. The line is reworded to say that; how to record is Phase 2's to work out.
- **`openspec/config.yaml`'s stack line is brought up to date.** MAF reached 1.0 in April 2026, and
  the core `Microsoft.Agents.AI` package is stable (1.29.0 today), so "pinned prerelease" becomes
  a pinned stable version. `Microsoft.Extensions.AI.Ollama` was abandoned at a preview, which is
  why the Ollama client is OllamaSharp.

## Capabilities

### New Capabilities
- `incident-agent/diagnosis`: the diagnosis CLI, where it runs, its model settings, the
  structured diagnosis, cited evidence and the run record.
- `incident-agent/telemetry-tools`: the three query tools, how they shape and cap results, and
  how they report query errors.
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
- New tests for the result formatting, on fixed backend responses, with no lab and no model, so
  they run in CI. One lab test sends a real query of each kind, and a broken one, through Grafana.
  Nothing in CI needs Ollama.
- README: Phase 1 status, Ollama as a prerequisite for the agent, and how to run a diagnosis.
- `openspec/config.yaml`: the MAF line and the replay line.
- No change to the lab's services.

## Check
1. Start Ollama with the configured model.
2. Run `apply provider-timeouts`, start the lab from the workspace, wait for steady load, and run
   `trigger provider-timeouts`. Wait about 5 minutes.
3. Run `dotnet run --project src/IncidentHero.Agent -- diagnose --window 10m` from this repo.
   It prints a diagnosis with a component, a category from the list and cited evidence, and saves
   it with its run record. Every cited call exists and holds the quoted value, and no tool output
   in the record is larger than the cap. The record shows how many of the agent's queries the
   backends rejected.
4. Whether the diagnosis is right is noted, not required: one run of one model isn't a result.
   Repeated runs and accuracy are Phase 2.
5. Run `reset`.

## Headline
Starts the headline's number: this is the first thing that can name a root cause at all. The
evidence is cited by call and quoted, so invented evidence can be detected. Letting the agent write
its queries makes the number mean more, since the agent isn't steered by tools built around known
faults, and the share of rejected queries becomes something Phase 2 can measure per model.

## Out of scope
- Reading or searching code. Telemetry is enough for the component and category of all three
  scenarios. A mechanism that only the code shows, such as poison-message's nack, is left to the
  mechanism score and later phases.
- Proposing or applying a fix, PR.md, and the throwaway worktree.
- Recording and replaying telemetry, `alert.json`, the eval runner and repeated runs
  (Phase 2).
- The golden test set: a separate Phase 1 change once the diagnosis format is settled.
- Runbook retrieval, lesson memory, and moving to MCP (Phase 3). The move to
  MCP also removes whatever it makes unnecessary: the Grafana client, the classes that read the
  backends' JSON, and the formatters.
- Sub-agents, approval steps and checkpoints (Phase 4).
- Choosing the model. The design names a starting model that supports tool calling; comparing
  models is Phase 2.
