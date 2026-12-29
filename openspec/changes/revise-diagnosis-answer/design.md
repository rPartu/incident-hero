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

After the answer is read, `DiagnosisRunner` checks that the two go together: `no-fault` with `none`,
and every other category with a real component. Any other pairing fails the run like an answer off
the list, with the answer kept in `raw-answer.txt`. A run that says "payments-api, no-fault" can't be
graded either way.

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
would pass as having no invented evidence.

### 3. What an exact quote is, said where the model reads it
Three places say how to quote, and all three change:
- The `Quote` property's description, which the model sees in the schema: "One or more whole lines
  copied from that call's output, character for character. Several lines go on separate lines."
- The instructions' "Evidence" section, with the two mistakes the runs made: don't join a table's
  header to its values (quote the header line and the value line), don't turn two lines into one
  sentence, and don't join fragments with "..." (quote each whole line). Quote from the call whose result shows the text, by the ID at the start of that result.
- The answer request, which no longer asks for a confidence.

### 4. One correction, for the evidence only
When the first check flags anything, `DiagnosisRunner` asks the answering agent once more. It continues
the same conversation (the first answer stays in it) with a message built by `Instructions.Correction`:
- each flagged piece of evidence: its call ID, its quote and the reason;
- the full output of each call cited by a flagged quote, once per call, so the model has the text in
  front of it rather than 10,000 tokens back;
- for a call that doesn't exist, the IDs of the calls that do, with their tool;
- the request: give the whole evidence list again, quoting each line exactly, and drop any piece of
  evidence whose text isn't in any call's output.

The reply is read as a new record, `EvidenceCorrection(IReadOnlyList<Evidence> Evidence)`. Since the
schema the model fills in only has evidence, the component, the category and the mechanism can't
change: the saved diagnosis is the first answer with its `Evidence` replaced (a `with` expression).
The corrected list is checked by the same `CitationVerifier`, which now takes a list of evidence
instead of a diagnosis.

A correction that can't be read, or has no evidence, is not used: the first answer is saved as it
was, and the record says why.

Why the whole list and not just the flagged pieces: merging replacements back by position breaks as
soon as the model drops or adds one, and the second check covers every piece anyway.

Why a cap on the outputs isn't needed: each output is at most about 6,100 characters (the tool's cap),
so even five flagged calls add about 8,000 tokens to an answer of about 14,000, inside 32,768.

### 5. Grading uses the first check
`RunResult.InventedEvidence` stays the first check's result, and `run.json` keeps it under
`inventedEvidence`, the name Phase 2 will read. The correction gets its own entry:

```json
"correction": {
  "firstEvidence": [ ... ],
  "stillInvented": [ ... ],
  "failure": null,
  "tokens": { "input": 15210, "output": 640 }
}
```

`firstEvidence` is what the first check judged, since `diagnosis.json` now holds the corrected
list. A piece flagged first and not after was reworded; one flagged both times was not fixed. There
is no `correction` when nothing was flagged. The console prints both counts: "Invented evidence: 3 on
the first check, 1 after the correction".

### 6. Tests
`DiagnosisRunnerTests` scripts the model's replies with `ScriptedChatClient`. Each spec scenario is
one test:
- a clean answer: no correction asked for (the script has no fourth reply, so an extra request would
  fail);
- a `no-fault` answer with `none`: saved; `none` with a fault category: failed, answer kept;
- a reworded quote, then a correction with the real lines: diagnosis saved with the corrected
  evidence, `inventedEvidence` has it, `stillInvented` doesn't;
- an invented figure, then a real line in its place: still in `inventedEvidence`;
- a correction that isn't JSON: first answer saved, failure recorded.

The correction test also checks the request: the flagged quote, the reason and the cited output are in
its last message. The existing tests lose their `confidence`.

### 7. Docs
- The README's "Diagnosing an incident" section: the `no-fault` answer, the correction, and that
  `inventedEvidence` is the first check, the one that counts.
- `openspec/config.yaml`'s context: the diagnosis is component, category, mechanism and evidence;
  "no invented evidence" is judged on the first check; agreement across runs stands in for confidence.

## Risks
- **The correction can turn an invented claim into a cited one.** The check only asks whether a quote
  appears in the output. That's why grading uses the first check (decision 5); the claim itself is
  left to Phase 2's judge.
- **A correction costs one more model call:** about 15,000 tokens in and a few hundred out (tens of
  seconds at the 46 tokens a second measured on the 8 GB GPU), on runs that flagged anything, which so
  far is every recorded run.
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
  `RunAsync` sends the messages it's given, and the model sees nothing else. The correction works by
  sending the first request's messages again, plus the first answer and the correction message.
- **Reading JSON.** `JsonSerializerDefaults.Web` reads property names case-insensitively and skips
  properties the type doesn't have, so a model that still writes a confidence doesn't fail the run.
  An enum value off the list does, because `JsonStringEnumConverter` throws.
