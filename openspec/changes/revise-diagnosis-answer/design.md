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
A new value, `Category.NoFault` (`no-fault` in JSON), with one line in the list: "nothing in the window
differs from the baseline in a way that harms requests". The component's description adds `none`, for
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
points at one component and one category, or, when nothing changed between the baseline and the
window (rates, errors, latency), answer `no-fault`. A new step before it adds that one point out of line with
its neighbours is noise, not an incident: look for a change that lasts, or that shows in more than one
signal. Neither names a fault. The opening line, the task and the answer request also say that nothing
may be wrong: they used to tell the model to find a fault.

An answer with an empty evidence list fails too. Without that, a `no-fault` with nothing behind it
would pass as having no invented evidence. The first live run gave exactly that, so the schema now
asks for at least one piece (`minItems`), and the instructions say what shows a healthy system.

### 3. What an exact quote is, said where the model reads it
Since the move to Grafana's MCP server, a result is one line of compact JSON of up to 6,000 characters
(captured from a lab in group 2), so a quote can't be a whole line. The rule is: copy one short
unbroken piece of the output, character for character, only the part that shows the point and never more
than 200 characters; don't reword it, don't leave anything out of the middle, don't round or shorten a
number, and don't join separate pieces, but put each on its own line.

The first wording only said "at most 200 characters". In the second live run the model took whole
results and shortened them to fit, so the rule now asks for the short part and shows one. The example's
number (`"totalLinesScanned":1234`) is made up, so a model that copies the example is flagged.

`CitationVerifier` checks that, and gets stricter in one way: a line that starts or ends with a figure
must match a whole figure. It used to look for the text anywhere, so `0.9` was found in `0.95`,
`9.3` in `9.3e-05` and `5` in `-5`. A rounded number, or one cut off by the 200-character limit, is now flagged, and
the correction can fix it. A real figure used for the wrong thing still passes: that is for Phase 2's
judge. It is done now because the check decides what counts as invented, so changing it later would
make runs hard to compare.

Two more rules came from the last three live runs, for the same reason:
- **What the model adds after a copied piece is ignored:** closing brackets, quotes, commas and dots. It
  copied the right text and then finished the JSON, which was 7 of the 11 quotes still flagged. They are
  dropped one at a time until the piece matches. Dropping stops before it would empty a value, because
  `"data":[]` says that nothing was found, and the last word or figure must end where the model closed it.
  Anything changed in the middle is still flagged. What this can hide is that a list went on.
- **A refused or failed call can't be cited.** A run quoted "LIMIT: this run's 15 queries are used up" as
  evidence that there were no slow traces, and the text was there. The correction doesn't show these
  outputs either.

The rule is one constant, `Evidence.QuoteRule`, used in the four places the model is told how to
quote, so they can't drift apart: the `Quote` property's description in the schema, the instructions'
"Evidence" section, the answer request and the correction.

### 4. One correction, for the evidence only
When the first check flags anything, `DiagnosisRunner` asks the answering agent once more, with one
message built by `Instructions.Correction`:
- the evidence it gave;
- each flagged piece: its call ID, its quote and the reason. If another call's output has the quote,
  the check says which (`InventedEvidence.FoundIn`): two of the recorded runs only cited the wrong call;
- the full output of each call involved that has a result, once per call;
- the request: give the whole evidence list again, keep what was right, correct the rest from the
  outputs, and leave out a piece the outputs don't show.

**The message stands on its own; the conversation isn't sent again.** With the MCP tools an
investigation used over 200,000 tokens in across its turns, so its last turns probably came close to
25,000. Adding the outputs a second time could pass the 32,768 limit, and Ollama then drops the oldest
messages without saying so. Alone, the correction is a few thousand tokens, and the text to copy
is right in front of the model.

**The model doesn't think before this answer.** Its thinking counts towards the 4,096-token output
limit, and in the second live run the correction used all of it and had no text. The request sets
`ReasoningEffort.None`, which reaches Ollama as `"think": false`; the context length and the output
limit are still sent (checked on the request itself). Raising the limit instead would cost more time,
with no promise that the thinking ends. The investigation and the first answer still think.

The reply is read as a new record, `EvidenceCorrection(IReadOnlyList<Evidence> Evidence)`. Since the
schema the model fills in only has evidence, the component, the category and the mechanism can't
change: the saved diagnosis is the first answer with its `Evidence` replaced (a `with` expression).
`CitationVerifier` checks the corrected list the same way.

A correction that can't be read, or has no evidence, is not used: the first answer is saved as it
was, and the record says why. The same goes when the model server fails during it: the run already has
an answer, and grading uses its first check anyway. Ctrl+C still stops the run without a diagnosis.

Why the whole list and not just the flagged pieces: merging replacements back by position breaks as
soon as the model drops or adds one, and the second check covers every piece anyway.

### 5. Grading uses the first check
`RunResult.InventedEvidence` stays the first check's result, and `run.json` keeps it under
`inventedEvidence`, the name Phase 2 will read. The correction gets its own entry:

```json
"correction": {
  "firstEvidence": [ ... ],
  "stillInvented": [ ... ],
  "failure": "only there when the correction wasn't used",
  "tokens": { "input": 4200, "output": 640 }
}
```

`firstEvidence` is what the first check judged, since `diagnosis.json` now holds the corrected
list. Comparing the two shows what happened to a flagged piece: its quote fixed, swapped for another
line, or the piece left out. The counts alone don't tell these apart. There
is no `correction` when nothing was flagged. The console prints both counts: "Invented evidence: 3 on
the first check, 1 after the correction".

### 6. Tests
`DiagnosisRunnerTests` scripts the model's replies with `ScriptedChatClient`:
- a clean answer: no correction asked for (the script has no fourth reply, so an extra request would
  fail);
- a `no-fault` answer with `none`: saved; with another component: saved with `none`; `none` with a
  fault category: failed, answer kept;
- a reworded quote, then a correction with the real lines: diagnosis saved with the corrected
  evidence, `inventedEvidence` has it, `stillInvented` doesn't;
- an invented figure, then a real line in its place: still in `inventedEvidence`;
- a correction that isn't JSON, has no evidence, or fails with the model server: first answer saved,
  failure recorded.

They also check the correction's request, a single message: it has the flagged quote, the reason and the
cited output, but not the output of a refused call, and it turns the model's thinking off.
`CitationVerifierTests` covers the check's rules: whole figures, what the model adds at the end, and calls
without a result, some with quotes from the live runs. The existing tests lose their `confidence`.

### 7. Docs
- The README's "Diagnosing an incident" section: the `no-fault` answer, the correction, and that
  `inventedEvidence` is the first check, the one that counts.
- `openspec/config.yaml`'s context: the diagnosis is component, category, mechanism and evidence;
  "no invented evidence" is judged on the first check; agreement across runs stands in for confidence.

## Risks
- **The correction can turn an invented claim into a cited one.** The check only asks whether a quote
  appears in the output. That's why grading uses the first check (decision 5); the claim itself is
  left to Phase 2's judge.
- **A correction costs one more model call:** a few thousand tokens in and a few hundred out (tens of
  seconds at the 46 tokens a second measured on the 8 GB GPU), on runs that flagged anything, which so
  far is every recorded run.
- **A long correction could still fill the context,** if many different calls are cited wrongly: each
  output is up to 6,000 characters. The runs so far had at most 7 pieces of evidence.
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
  reads at the point it fills in the field. The correction asks for a second type,
  `EvidenceCorrection`, so its schema has no component or category to write.
- **Conversation state.** The answering agent is a `ChatClientAgent` with no stored thread: each
  `RunAsync` sends the messages it's given, and the model sees nothing else. That is why the answer has
  to be sent the whole investigation, and why the correction can leave it out.
- **Reading JSON.** `JsonSerializerDefaults.Web` reads property names case-insensitively and skips
  properties the type doesn't have, so a model that still writes a confidence doesn't fail the run.
  An enum value off the list does, because `JsonStringEnumConverter` throws.
