# Design

## Context
See the proposal for the failures this fixes. What shapes the approach, checked against the pinned
versions of the MCP server and the libraries:

- **The model already gets the right argument names.** The MCP server publishes a JSON schema for each
  tool, and OllamaSharp sends the same names on to Ollama. The schemas just don't agree with each other:

  | Tool | Time range | Calls with a wrong name, in 18 runs |
  | --- | --- | --- |
  | `query_prometheus` | `startTime`, `endTime` | 0 of 97 with a time range |
  | `query_loki_logs` | `startRfc3339`, `endRfc3339` | 35 of 141 |
  | `search_tempo_traces` | `start`, `end` | 2 of 15 |
  | `list_prometheus_metric_names` | `startRfc3339`, `endRfc3339` | 0 |
  | `get_tempo_trace` | `start`, `end` | 0 |

  17 of the 37 came straight after an error that listed the valid names.
- **A turn without tools isn't enough to get findings.** On its last allowed turn, the function-calling
  loop already leaves the tools out. In a test with a scripted model that asks for a query anyway, the run
  ended with no text, which is how the runs without findings look.
- Two layers wrap each tool. `QueryTool`, which decision 1 renames to `GrafanaTool`, is about the server: it
  fills in default arguments and reads the result. `RecordedTool`, renamed to
  `InvestigatorTool`, is about the run: it numbers, limits and records the calls, and is what the model sees.

## Goals / Non-Goals

**Goals:**
- Remove the cause of the wrong names, rather than repair each call after it.
- Give each class one job before adding to it.

**Non-Goals:**
- Accepting any spelling of an argument. A name that isn't offered is still an error the model sees.
- Making the model stop earlier by itself.

## Decisions

### 1. A tidy-up first, in its own commits
It changes no behaviour except the missing tool's message, so the live runs before and after stay comparable.
- **Printing the result** moves from `Program` to `Runs/ConsoleReport.cs`, next to `RunWriter`: one shows the
  run, the other saves it. A `Diagnosis` that writes itself to the console was considered. It would tie the
  domain to one way of showing it.
- **The rules of a diagnosis** move from `DiagnosisRunner` to `Diagnosis.Check()`: it needs evidence, `no-fault` means the
  component `none`, and a fault needs a component. It returns the checked diagnosis with the component it
  replaced, or the reason it failed. It doesn't return a `RunResult`, which also holds tokens and duration. The runner still
  handles an answer that can't be read, because that comes from the agent framework.
- **Three classes get names that say what they are:** `GrafanaTools` becomes `GrafanaMcp`, since it holds the
  connection too. `QueryTool` becomes `GrafanaTool`, one of the server's tools. `RecordedTool` becomes
  `InvestigatorTool`, that tool as given to the investigator: numbered, limited and recorded. It works like middleware,
  but it stays a tool, because it also decides what schema the model sees.
- **The tools the agent gets** become `NeededTools`, each with its default arguments. Today they are the
  keys of a method called `DefaultArguments`. A tool the server doesn't offer stops the run with its name.
- **`GrafanaTool` calls the server with the MCP client's own `CallAsync`,** which always returns the same result type.
  The general `InvokeAsync` returns text for some results and JSON for others, and `Read` has to tell them apart.
  The tests then use a small in-memory MCP server in place of a plain function, so they go through the real client.

The default arguments stay. The model left out the start time in up to 45 of 97 metrics queries and 56 of 141
log queries. The server would then reject a metrics range query, and a log query would cover the last hour instead of the incident.

### 2. `GrafanaTool` renames the time range, in the schema and in the call
`GrafanaTool` finds the server's names in the tool's own schema: the arguments that start with `start` and `end`.
In all 20 of the server's tools, those are only ever the time range. It then does three things:
- **Schema:** it replaces the server's two names with `start` and `end` in the schema's text. That covers
  the properties and the descriptions that mention them. `InvestigatorTool` offers this schema.
- **Call:** it changes `start` and `end` back just before calling the server. The defaults and the
  recorded arguments use `start` and `end`.
- **Result:** it replaces the server's two names in the text that comes back too. The server's errors list
  the valid arguments, and a cut log result advises to "narrow the time range with startRfc3339".

If the model uses the server's own name for a tool anyway, it counts as `start` or `end`. Otherwise the
default would be sent under the same name, and the query could silently run over the wrong range.

Alternatives:
- **Say the names in the instructions.** This is the simplest, with no code. But the model already reads them in
  the schema and in the error, and repeats the mistake, so a third place is unlikely to be enough.
- **Accept every known name on every tool.** Less code, since the schema stays as it is. The model would still
  see three spellings, and the record would show arguments the tool doesn't have.
- **List each tool's two names in our code.** The schema already has them, and a list would break when the server changes one.
- **Make the model keep to the schema.** Ollama's documentation shows no way to force it for tool calls. The server checks the
  names, but only once the query is spent.
- **Our own tools instead of the server's.** `use-grafana-mcp` removed those to have less code to keep.

### 3. When the queries are used up, the next request asks for findings
`InvestigatorAgent` adds one step between the function-calling loop and the model. While there are queries
left, it passes the request on. Once `RunRecorder` holds `MaxToolCalls` calls, it leaves the tools out and
adds a last user message: the queries are used up, write your findings and the evidence for them, citing
call IDs. The text goes in `InvestigatorPrompt`, next to the task.

If the model asks for a query even so, the loop refuses and records it as today, and the next request
asks for the findings again. `MaximumIterationsPerRequest` still bounds that.

Alternatives:
- **A second call from `DiagnosisRunner` when there are no findings.** The run would first spend its
  last turns on refused queries, and the runner would have to add up two sets of messages and tokens.
- **Stop the loop with `Terminate`.** It ends the loop but doesn't ask for anything, so the second call would be
  needed as well.
- **Tell the model how many queries it has left.** It may help it plan, but it doesn't guarantee findings.

### 4. The analyst keeps thinking
Its one lost run had most likely spent the whole output limit on thinking, so the first version of this change turned
thinking off, with `ChatOptions.Reasoning`. The three live runs with it all quoted wrongly: 6 of 6 quotes, most
joined with "...", which the instructions forbid. In the last two runs before it, with the same instructions
for quoting, 2 of 8 were wrong. So it was taken out again. The next runs, with
thinking, didn't settle it: 3 of 8 were wrong, among them every quote of the two healthy ones. `notes.md` has the runs.

Alternatives:
- **A higher output limit.** The run that failed would have thought for longer, with no guarantee of an answer.
- **Ask again when there is no answer.** One run in 18 is too few to add code for. Phase 2 will show how often it happens.

### 5. The filtered query replaces a sentence
The instructions show `rate(http_server_request_duration_seconds_count{service_name="payments-api"}[1m])` inside a full
`sum by`, and lose the sentence about where filters go. All 19 failures put the filter after a finished
query, 17 of them after the prompt's own example, so the model copies the example and adds to its end. An example to copy fits that better
than a rule. The baseline line names `start` and `end`.

## Under the hood
- **MCP tools and schemas.** On connecting, the client asks the server for its tools. Each comes with a name, a
  description and a JSON schema of its arguments. Microsoft.Extensions.AI wraps it as an `AIFunction`.
- **How a model "calls" a tool.** Ollama writes the schemas into the prompt as text. The model writes a call as
  text too, and Ollama parses it back into a name and arguments. Nothing forces the arguments to match the
  schema, so a small model can mix up two tools that look alike. The server is the first to check them.
- **The function-calling loop.** `UseFunctionInvocation` wraps the model's client. It sends a request, runs the
  calls in the reply, adds their results to the conversation and sends it again, until a reply has no calls.
  Steps added after it in the builder sit between the loop and the model, so they see every request.
- **Thinking.** The model writes its reasoning first, in a separate part of the reply. It counts towards the
  same output limit as the answer. It can be turned off, but then the model
  followed the instructions for quoting less well (decision 4).

## Risks / Trade-offs
- [A run still ends without an answer, when the analyst's whole limit goes on thinking] → it is reported as
  today, and the findings are in the run record.
- [The findings are still empty, for example when a turn's whole limit goes on thinking] → the run goes on as
  today, with the query results only. The live check looks for it.
- [A later version of the MCP server names its time range differently] → the names come from the schema, the version
  is pinned, and a test against the real lab checks that the tools offer `start` and `end` and no other name.
- [The tidy-up changes something by accident] → it lands before the rest, with the tests of the diagnosis and the
  run record passing unchanged.
- [The replaced text also occurs in telemetry] → only the tool's own two names are replaced, and none of the
  lab's services logs them. Quotes are checked against the text the model got, so they still match.
- [More working queries make a longer conversation] → the largest answer request so far was about 27,000 of
  32,768 tokens. The live check notes the size.
