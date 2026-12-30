# Revise the diagnosis answer after the run review

## Why
The first live runs showed three problems with the answer itself, apart from how well the model
investigates:
- **The confidence means nothing.** It was 90, 0, 95 and 0 across four runs, two of them wrong at 90
  and 95, and it was 0 on the healthy lab. Phase 2's eval runner will measure how often repeated runs
  agree, which says more about how sure the agent should be than a number the model makes up.
- **A healthy lab has to be blamed on something.** The answer must name a component and a fault
  category, so on a lab with nothing wrong the model made an incident out of one p95 point (80 ms
  between points of about 24 ms) and answered payments-api, `dependency-slow`.
- **Quotes are reworded.** All 3 quotes in the healthy-lab run were flagged, and 3 of 5 in the
  provider-timeouts run, though most of their numbers are real. The model joins a table's header to
  its values, merges two lines into one sentence, or cites the call next to the right one. A flagged
  quote can't be told apart from an invented one, so "no invented evidence" stops meaning anything.

## What changes
- **BREAKING (diagnosis JSON):** the `confidence` field is removed from the answer's schema, the saved
  `diagnosis.json`, the instructions and the answer request.
- **A "no fault" answer:** a new category, `no-fault`, for a lab where the telemetry shows nothing
  wrong, with the component `none`. It still needs evidence: the quotes that show the lab is healthy,
  such as an error rate of 0 or latency that matches the baseline. The instructions say to give it
  when nothing changed between the baseline and the window, and that a single unusual point is not an
  incident.
- **Exact quotes:** the answer request says what an exact quote is (an unbroken piece of the
  output, copied character for character, not a sentence about it), short, and from a query that returned a result.
- **The check itself changes,** after what the live runs showed. A figure only matches a whole figure
  (`0.9` isn't in `0.95`), closing brackets, quotes, commas and dots that the model adds after a copied
  piece are ignored, and evidence from a refused or failed query is always flagged. It is done now
  because the check decides what counts as invented, so changing it later would make runs hard to compare.

## Out of scope
- **Correcting flagged evidence.** The first version asked the model once more when quotes were flagged. It
  was built, tried and removed: see decision 4 of the design.
- **The eval runner,** and measuring agreement across runs: that is Phase 2.
- **Changing how the agent investigates:** its tools, its query advice and the tool argument names it
  gets wrong (`startTime` for the log tool). Phase 2 compares instruction versions on the whole golden
  set, not on one run.
- **Checking that a quote supports its observation:** Phase 2's LLM judge, which already scores the
  mechanism.
- **Raising accuracy.** A single run on the healthy lab is noted, not required to say `no-fault`.
- **Scenario answer keys:** none of the three scenarios is a healthy lab, so their keys don't change.

## Headline claim
It protects "names the correct root cause … with evidence from telemetry". Correct means exact
component, exact category and no invented evidence. A `no-fault` answer lets a healthy lab be scored
like any other case, so false alarms count against accuracy. Exact quotes make "no invented evidence"
mean what it says. Dropping the confidence removes a number that would look like a measurement in the
write-ups.

## Capabilities

### New Capabilities
None.

### Modified Capabilities
- `incident-agent/diagnosis`: the structured diagnosis loses its confidence and gains the `no-fault`
  category. What counts as an exact quote gets stricter about figures and calls without a result,
  and ignores what the model adds after a copied piece.

## Impact
- **Code:** `src/IncidentHero.Agent/Diagnosis/` (`Diagnosis`, `Category`, `Categories`,
  `DiagnosisRunner`, `CitationVerifier`), the prompts in `Agents/Prompts/`, `Runs/` and how `Program` prints the answer.
- **Tests:** `tests/IncidentHero.Agent.Tests/DiagnosisRunnerTests.cs`, which scripts the model's
  answers, gains cases for `no-fault`, and `CitationVerifierTests.cs` for the check.
- **Docs:** the README's description of the diagnosis, and the confidence in `openspec/config.yaml`'s
  project context.
- **No new packages**, and no change to the lab, the tools or the scenarios.

## Check
1. Start the lab and wait until it has run for more than twice the window.
2. Run `diagnose --window 5m` on the healthy lab with the configured model. `diagnosis.json` has no
   confidence. `run.json` shows the citation check. Whether the answer is `no-fault`, and how many
   quotes were flagged, are noted, not required.
3. Run the agent's tests: a scripted `no-fault` answer is saved, and one with a made-up quote is saved with
   the quote listed as invented.
