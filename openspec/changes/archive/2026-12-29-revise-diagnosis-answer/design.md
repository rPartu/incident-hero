# Design

## Context
The answer is asked for in a second call to the model. The answering agent gets everything the
investigation saw, has no tools, and fills in the `Diagnosis` record's JSON schema. Then
`CitationVerifier` checks each quote line by line against the output of the call it cites. What the
live runs gave (notes of `add-diagnosis-agent` and `use-grafana-mcp`):

| Run | Answer | Confidence | Quotes flagged | How they were flagged |
| --- | --- | --- | --- | --- |
| provider-timeouts, 1st | payments-api, wrong category | 95 | 1 of 3 | right text, cited to the wrong call |
| provider-timeouts, 2nd | payments-api, wrong category | 0 | 3 of 5 | header joined to its values, two lines merged into one sentence |
| provider-timeouts, MCP | payments-api, wrong category | 90 | 1 of 1 | two real fragments joined by "..." |
| provider-timeouts, MCP 2nd | payments-api, wrong category | 0 | 3 of 3 | reworded |
| healthy lab | payments-api, `dependency-slow` | 0 | 3 of 3 | reworded, and claims no query showed |

The answering agent's input was about 10,000 to 14,000 tokens, in a 32,768-token context.

## Decisions

### 1. The confidence goes, with nothing in its place
`Confidence` is removed from the record, and so from the schema the model fills in, the saved
`diagnosis.json`, the instructions and the answer request. Phase 2 runs each case at least three
times, and how often the runs agree is a measured confidence. A field kept "for later" would still be
filled in by the model on every run and read as if it meant something.

### 2. `no-fault` is a category, and `none` a component
A new value, `Category.NoFault` (`no-fault` in JSON), with one line in the list: the system is
healthy, so requests succeed, at normal latency, without repeated errors. The component's description adds `none`, for
when nothing is at fault.

After the answer is read, `DiagnosisRunner` checks that the two go together:
- **A fault category with `none`** fails the run like an answer off the list, with the answer kept in
  `raw-answer.txt`. It says that something is wrong but not where, so it can't be graded.
- **`no-fault` with a component** is saved with `none`, and `run.json` keeps the component the model named
  as `replacedComponent`. The first design failed this too, until the third live run said that
  settlement-worker had no issues and named it. This can't make a wrong answer right: on a healthy lab
  `no-fault` is the answer, and on a faulty one it is wrong whatever the component.

The simpler options don't work as well:
- **A nullable component and category, or a `faultFound` flag.** The answer would then have two
  shapes, and grading would need a special case. With a category and a component that are always
  set, an answer key for a healthy lab is just `none` and `no-fault`, compared like any other.
- **`none` alone, without a category.** The category list is what the model reads when it decides,
  so the option has to be there.

The instructions get two lines. Under "How to investigate", the last step becomes: stop when the evidence
points at one component and one category, or, only when requests succeed at normal latency without repeated
errors, answer `no-fault`. The first steps judge the window on its own and use the baseline only to
see when a problem started, and the answer request repeats it, because an investigation that runs out of
queries may leave no findings. The first wording compared the window only with the baseline, and a run that
started its baseline after the fault answered `no-fault` with most payments failing. A new step before it adds that one point out of line with
its neighbours is noise, not an incident: look for a problem that lasts, or that shows in more than one
signal. Neither names a fault. The opening line, the task and the answer request also say that nothing
may be wrong: they used to tell the model to find a fault.

An answer with an empty evidence list fails too. Without that, a `no-fault` with nothing behind it
would pass as having no invented evidence. The first live run gave exactly that, so the schema now
asks for at least one piece (`minItems`), and the instructions say what shows a healthy system.

### 3. What an exact quote is, said where the model reads it
Since the move to Grafana's MCP server, a result is one line of compact JSON of up to 6,000 characters
(captured from a lab in group 2), so a quote can't be a whole line. The rule is: copy one short unbroken
piece of the output, character for character: one field and its value, not a whole object, and never
more than 200 characters; don't reword it, don't leave anything out of the middle, don't add brackets or
quotes to close it, don't round or shorten a number, and don't join separate pieces, but put each on its
own line; and never cite a call that answered ERROR or LIMIT.

The first wording only said "at most 200 characters". In the second live run the model took whole
results and shortened them to fit, so the rule now asks for the short part and shows one. The example's
number (`"totalLinesScanned":1234`) is made up, so a model that copies the example is flagged.

`CitationVerifier` checks that, and gets stricter in one way: a line that starts or ends with a figure
must match a whole figure. It used to look for the text anywhere, so `0.9` was found in `0.95`, `9.3` in
`9.3e-05` and `5` in `-5`. A rounded number, or one cut off by the 200-character limit, is now flagged.
A real figure used for the wrong thing still passes: that is for Phase 2's judge. It is done now because
the check decides what counts as invented, so changing it later would make runs hard to compare.

One more rule came from the last three live runs: a refused or failed call can't be cited. A run quoted
"LIMIT: this run's 15 queries are used up" as evidence that there were no slow traces, and the text was
there.

What the model adds after a copied piece, such as `]}`, gets the quote flagged. A version that ignored it was
removed: it was about 30 lines, and made a difference to 4 of the 24 recorded quotes, all of them whole
objects or shortened lists, which the rule now tells the model not to quote.

The rule is one constant, `AnalystPrompt.QuoteRule`, used in the three places the model is told how to
quote, so they can't drift apart: the `Quote` property's description in the schema, the instructions'
"Evidence" section and the answer request.

### 4. No correction of flagged evidence
The first version showed the model its flagged quotes and the outputs they cited, and asked once more
for the evidence. It was built and tried in the live runs, then removed:
- **It couldn't raise the score.** It only changed the evidence, never the component or the category, and
  grading had to use the first check: the check can't tell whether a quote supports its claim, so a
  correction could swap an invented quote for any real line.
- **It fixed little.** In the last three runs, with the final check, 9 of 13 quotes were flagged before it
  and 6 after. Two of the three it fixed were in the run whose answer was wrong.
- **It cost** about 90 lines, one more model call on nearly every run, and a second list of evidence in the
  run record.

The quoting rule targets the same mistakes instead (decision 3). Phase 2 can compare wordings over many
runs. If that isn't enough, the correction is in this branch's history, up to commit ff38699.

### 5. Tests
`DiagnosisRunnerTests` scripts the model's replies with `ScriptedChatClient`:
- a `no-fault` answer with `none`: saved; with another component: saved with `none`; `none` with a
  fault category: failed, answer kept;
- a made-up quote: diagnosis saved, with the quote under `inventedEvidence`.

`CitationVerifierTests` covers the check's rules: whole figures, changed quotes, and calls
without a result, some with quotes from the live runs. The existing tests lose their `confidence`.

### 6. Docs
- The README's "Diagnosing an incident" section: the `no-fault` answer, and what
  `inventedEvidence` lists.
- `openspec/config.yaml`'s context: the diagnosis is component, category, mechanism and evidence;
  agreement across runs stands in for confidence.

## Risks
- **`no-fault` may become the easy answer** on a real fault with weak signals. Phase 2 runs the faulty
  scenarios and the healthy lab side by side, so false alarms and missed faults are both counted.
- **Old run records have a confidence.** Nothing reads them yet, and JSON reading ignores the extra
  field.

## Under the hood
- **Structured output.** `RunAsync<Diagnosis>` asks Microsoft.Extensions.AI for a JSON schema of the
  record: property names in camelCase, types, the `[Description]` texts, the `[RegularExpression]`
  pattern, the `[MaxLength]`, and an enum as its list of allowed strings. The schema is sent as
  Ollama's `format`, and Ollama constrains decoding to it: at every token, it only lets the model
  write what can still end as valid JSON for that schema. So removing a property removes it from the
  output, adding an enum value makes it writable, and a `[Description]` is an instruction the model
  reads at the point it fills in the field.
- **Conversation state.** The answering agent is a `ChatClientAgent` with no stored thread: each
  `RunAsync` sends the messages it's given, and the model sees nothing else. That is why the answer has
  to be sent the whole investigation.
- **Reading JSON.** `JsonSerializerDefaults.Web` reads property names case-insensitively and skips
  properties the type doesn't have, so a model that still writes a confidence doesn't fail the run.
  An enum value off the list does, because `JsonStringEnumConverter` throws.
