# Design

## Context
- The seven specs in `openspec/specs/` hold 46 requirements: payments 7, ledger 6, settlement 2,
  load-generation 2, telemetry 7, quality-gates 3, scenario-harness 19.
- The config's spec rules: one spec per project named after it, cross-cutting behaviour under
  `infrastructure/<area>`, and a split into `<project>/<area>` once a spec passes about 10
  requirements.
- The projects are `src/PaymentsApi`, `src/LedgerApi`, `src/SettlementWorker`,
  `src/LoadGenerator` and `src/ScenarioHarness`. Their kebab-case names are what the specs, the
  README and the telemetry `service_name` already use for the services.
- Nothing outside `openspec/` refers to a spec path. `WorkspaceLeakTests` lists `openspec` only as
  a folder the workspace must not contain.
- OpenSpec 2.4 supports nested capability paths such as `scenario-harness/commands`. When an
  archive removes every requirement from a spec, it refuses unless the change sets
  `retire_capabilities: true` in `.openspec.yaml`. With that flag it deletes the spec file.

## Goals / Non-Goals

**Goals:**
- Every spec lives where the config's rules say.
- No requirement's text changes, so the change can be reviewed as a pure move.
- Each `scenario-harness` area is a subject a reader would look for, small enough to read at once.

**Non-Goals:**
- Improving any requirement's wording.
- Reorganising requirements inside a spec beyond keeping their current order.

## Decisions

### 1. A move is a REMOVED in the old capability and an ADDED in the new one
OpenSpec has no delta for moving a requirement between capabilities. `RENAMED` renames a
requirement inside one spec only. So each moved requirement is listed under REMOVED in its old
spec, with a Reason naming where it went, and copied whole under ADDED in its new one. The
change sets `retire_capabilities: true`, so the archive deletes the emptied files.

- *Alternative, moving the files by hand with `git mv` and no deltas:* rejected. It skips the
  workflow every other spec change follows, and `openspec validate` would reject a change with no
  deltas unless it set `skip_specs`, which would then hide that capabilities changed.

### 2. The deltas are generated from the main specs, not retyped
A small throwaway script reads each main spec, cuts it into requirement blocks and writes the
deltas, so the ADDED text is a byte-for-byte copy. The same kind of script checks after archiving
that the 46 blocks are unchanged. Neither script is committed: the change is one-off.

### 3. scenario-harness splits by what a reader is looking for
Four areas, each answering one question:
- **packages**: what does a scenario consist of, and what keeps it working against current
  code? Holds the package, the healthy main code, the regression test's two-sided contract, patch
  applicability and the answer key's existence.
- **commands**: what do `apply`, `trigger` and `reset` do? One requirement per command
  behaviour, including seeding the database and wiping ledger data.
- **payment-provider**: how does the stub behave? It is the only part of the harness that runs
  inside the lab.
- **answer-key-isolation**: how is the answer kept out of the agent's reach? Holds everything
  isolate-scenario-answer-keys added apart from the answer key itself.

Where a requirement could go in two areas, it goes where its failure would be noticed:
- *Each scenario has an answer key* is about what the package holds, so it goes in packages,
  while its canary goes in isolation.
- *Regression tests run outside the workspace* exists to keep the test unreadable to the agent,
  so it goes in isolation, not packages.

- *Alternative, splitting by scenario (provider-timeouts, missing-index):* rejected. Most
  requirements are about every scenario, and per-scenario specs would repeat them.
- *Alternative, three areas, with the stub inside commands:* rejected. The stub is a running lab
  resource with its own contract (healthy start, no telemetry), not a harness command.

### 4. Names follow the projects
`payments-api`, `ledger-api`, `settlement-worker` and `load-generator` are the kebab-case project
names already used across the repo. `telemetry` and `quality-gates` go under `infrastructure/`
because their requirements apply to every service and to CI. `scenario-harness` is already its
project's name, so only its areas are new.

## Under the hood
- **Capability path.** OpenSpec finds a capability by its folder under `openspec/specs/`, relative
  path and all, so `scenario-harness/commands` is `openspec/specs/scenario-harness/commands/spec.md`.
  A delta targets the capability with the same path under the change's `specs/` folder.
- **Archiving.** `openspec archive` rebuilds each target spec from its deltas. ADDED appends
  blocks, REMOVED drops them by header and MODIFIED replaces a block whole. It validates every
  rebuilt spec before writing anything. Without `retire_capabilities`, a spec left with no
  requirements fails that check and nothing is written. With it, the file is deleted.
- **New capability Purpose.** A delta for a new capability starts with `## Purpose`. The archive
  copies it into the spec it creates. Without it, the new spec gets a `TBD` placeholder.
- **Strict validation.** `openspec validate --strict` turns warnings into errors: a scenario without
  WHEN and THEN, a requirement description over 500 characters, or a Purpose under 50 characters.
  The moved requirements already pass it on main.

## Risks / Trade-offs
- [A delta drifts from main if a spec changes before archiving] → Regenerate the deltas from the
  main specs just before archiving and rerun the comparison.
- [Links or notes elsewhere use old names] → Only archived changes do, and they stay as history.
- [The REMOVED half doubles the delta's size] → It is generated, and the review is of the area
  tables in the proposal, not the copied text.
