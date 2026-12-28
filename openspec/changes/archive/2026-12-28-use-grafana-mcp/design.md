# Design

## Context
Measured on 2026-12-28 against the dev lab, with the payment provider slowed down (version 2.10.0):

| Result | Characters |
| --- | --- |
| Metrics, 4 series | 1,200 to 1,800 |
| Trace search, 5 traces | 2,200 |
| One trace | 3,800 to 9,000 |
| 10 log lines | 6,200 to 14,900, mostly stack traces |
| Errors and warnings counted by message | 2,300 |

## Decisions

### 1. The server runs in the lab
It is a container next to Grafana, so nothing has to be installed and the version is pinned. The port
is fixed because the agent runs outside the lab. `--disable-write` and `--enabled-tools` leave it only
read tools for the three backends. In tests, ports are random and the server refuses addresses other than
its own, so there it is started with `--allowed-hosts *`.

### 2. Five tools, not twenty
Every tool's description takes context. The five take about 9,000 characters.

### 3. One wrapper around each tool (`RecordedTool`)
The diagnosis must cite calls, and the citations are checked against what the model really saw. So the
wrapper gives each call its ID, records the arguments and the exact text, refuses calls past
`MaxToolCalls`, and cuts results at 6,000 characters. It knows nothing about MCP: `QueryTool` makes the call,
fills in the defaults and turns errors into text, so the model can fix its query.

### 4. Defaults for what the model leaves out
The server's defaults cover the last hour. `QueryTool` fills in the incident window, a step that gives
about 20 points per series, 10 log lines in the compact format, and 5 traces.

### 5. Loki does the folding
Our log formatter grouped lines by message. One LogQL query does the same: a count by `_OriginalFormat_`
and `exception_type`. The instructions tell the model to start with it, and to drop stack traces when it reads lines.
The server is also told to keep a log result under 5,000 bytes.

### 6. No discovery step
The names the agent needs first are in the instructions, and it can look up the rest with
`list_prometheus_metric_names`.

## Risks
- **A small model may cope worse with JSON than with our text.** The Check compares it with the runs
  recorded in `add-diagnosis-agent`. The old tools are one `git revert` away.
- **A cut result is broken JSON.** The model only reads it, and the text says that it was cut.

## Under the hood
MCP (Model Context Protocol) is a standard way for a program to offer tools to a model. The client asks
the server for its list of tools, each with a name, a description and a JSON schema of its arguments.
The C# client presents each one as an `AIFunction`, the same type a local method becomes, so the agent
framework can't tell the difference: the model asks for a call, the client sends it to the server over
HTTP, and the result goes back into the conversation.
