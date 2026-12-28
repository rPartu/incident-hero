# Tasks

- [x] 1. Run `grafana/mcp-grafana` in the lab, pinned, with read tools only. Verify: the agent's client lists its tools.
- [x] 2. Connect the agent to it (`GrafanaTools`) and wrap each tool (`QueryTool`, `RecordedTool`). Verify: unit tests for the ID, the record, the defaults, errors, the limit and the cap.
- [x] 3. Rewrite the query part of the instructions for the MCP tools. Verify: every example query was run against the lab.
- [x] 4. Remove the Grafana client, the JSON readers, the formatters, discovery and their tests. Sort the rest into folders. Verify: build, format and tests pass.
- [x] 5. Update the README. Verify: its ports, folders and commands match the code.
- [ ] 6. Run the proposal's Check on Roger's machine and record both runs here in `notes.md`.
