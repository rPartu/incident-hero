# Tasks

## 1. The answer's shape

- [x] 1.1 Remove the confidence (design decision 1): from `Diagnosis`, `Instructions.AnswerRequest`, the
  existing tests' answers, and the diagnosis description in `openspec/config.yaml`, which says instead that
  agreement across runs measures how sure the agent is. Verify: the agent's tests pass, one of them checks
  that a saved `diagnosis.json` has no confidence, and a search of `src/`, `tests/`, the README and
  `openspec/config.yaml` finds no field or request for one.
- [x] 1.2 Add the `no-fault` answer (decision 2): the category and its line in the list, `none` in the
  component's description, the check in `DiagnosisRunner` that the two go together, the two additions to
  "How to investigate", and a sentence in the README's "Diagnosing an incident". Verify: tests show that
  `no-fault` with `none` gives a diagnosis, and that `no-fault` with `payments-api`, and
  `query-performance` with `none`, both fail with the raw answer kept (2.6 changes the first of these).

## 2. Exact quotes

- [x] 2.1 Say what an exact quote is in the `Quote` description, the instructions' "Evidence" section and
  the answer request (decision 3). Verify: the agent's tests pass, and they all use one text for the rule, which says what `CitationVerifier` checks.
- [x] 2.2 Add the correction to `DiagnosisRunner` (decision 4): `EvidenceCorrection`,
  `Instructions.Correction`, and `CitationVerifier` taking a list of evidence. `RunResult` keeps the first
  check in `InventedEvidence` and gains the correction. Verify, with scripted answers:
  - a clean answer asks for no correction;
  - a reworded quote is corrected, and the diagnosis keeps its component, category and mechanism;
  - an invented figure swapped for a real line is still in `InventedEvidence`;
  - a correction that isn't JSON, has no evidence, or fails with the model server, leaves
    the first answer in place with the reason;
  - the request holds the flagged quote, the reason and the cited output once per call, and the
    right call when only the ID was wrong.
- [x] 2.3 Write the correction to `run.json` and print both counts. Update the README on the
  correction and on `inventedEvidence` being the first check, and `openspec/config.yaml` on grading by it.
  Verify: a test reads a saved run back and finds `inventedEvidence` and `correction` with its
  fields, and finds no `correction` when nothing was flagged.
- [x] 2.4 Make a quoted figure match only a whole figure (decision 3). Verify: tests with parts of
  numbers (`0.9` in `0.95`, `13` in `13.5021`, `9.3` in `9.3E-05`) are flagged, and whole ones pass.
- [x] 2.5 After the second live run: turn off the model's thinking for the correction (decision 4), and
  ask for short quotes with nothing left out (decision 3). Verify: a test shows that only the
  correction's request turns thinking off, and that it keeps the answerer's model and context length.

- [x] 2.6 After the third live run: save a `no-fault` answer that names a component with `none`, and keep the
  named one in `run.json` (decision 2). Verify: a test reads both files back, with the evidence still
  checked and corrected, and a fault category with `none` still fails.
- [x] 2.7 After the last live runs: ignore what the model adds after a copied piece, and flag evidence from
  refused or failed calls (decision 3). Verify: tests with quotes from the runs, `"data":[]` against a
  result with data still flagged, and the recorded runs checked again with the new code.
- [x] 2.8 Remove the correction (2.2, 2.3 and 2.5) after weighing it against the live runs (decision 4), with
  its spec requirement, tests and docs. The quoting rule asks for one field and its value, and rules out calls
  that answered ERROR or LIMIT. Verify: nothing in `src/`, `tests/`, the README or the main spec mentions
  a correction, and all four test projects pass.
- [x] 2.9 Flag what the model adds after a copied piece again (part of 2.7), and tell the model not to add it
  instead (decision 3). Verify: the code, its spec scenario and its tests are gone, and all four test projects
  pass.
- [x] 2.10 After the runs on `provider-timeouts`: define `no-fault` as a healthy system, not one that matches
  its baseline, in the category list, the instructions and the answer request (decision 2).
- [x] 2.11 After two more runs there: judge the window on its own first, and use the baseline only to see when a
  problem started, in the instructions and the answer request (decision 2).

## 3. Verification

- [x] 3.1 Run the proposal's Check and record it in the change's `notes.md`:
  1. Build with no warnings, `dotnet format --verify-no-changes` is clean, and all four test projects pass.
  2. On Roger's machine, which has the GPU for the model: start the lab, wait for more than twice the
     window, and run `diagnose --window 5m`. `diagnosis.json` has no confidence, and `run.json` shows the
     first check, and the correction if anything was flagged.
  3. Note, without requiring any result: whether the answer is `no-fault`, how many quotes were flagged
     before and after the correction, and the time and tokens the correction took.
