# Use Grafana's MCP server for the agent's queries

## Why
The agent had its own Grafana client, JSON readers and text formatters: 26 of its 51 files. They hid
the agent itself, in a repo meant to show how one is built. Grafana has an official MCP server with
query tools for Loki, Prometheus and Tempo, and using it was already planned for Phase 3.

## What changes
- The lab runs `grafana/mcp-grafana` in a container on port 8000, with read tools only.
- The agent connects to it and gets five of its tools: PromQL, metric names, LogQL, TraceQL search and
  one trace by ID. It still writes its own queries.
- A small wrapper keeps what the diagnosis depends on: an ID per call, the run record, the limit on
  calls and a cap on each result. It also fills in the incident window when the model gives no times.
- Removed: `Telemetry/`, `Tools/Formatting/`, the discovery step, and their tests and fixtures.
- The remaining files are sorted into `Agents/`, `Tools/`, `Diagnosis/`, `Runs/`, `Incident/` and
  `Configuration/`.

## Out of scope
- An MCP server of our own.
- Raising accuracy: that is measured in Phase 2.

## Check
1. Start the lab and wait until it has run for more than twice the window.
2. Run `diagnose --window 5m` with the configured model. It finishes with a diagnosis, and `run.json`
   shows calls to the MCP server's tools, none longer than the cap.
3. Do the same on provider-timeouts. Whether the diagnosis is right is noted, not required.
