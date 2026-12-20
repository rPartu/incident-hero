# Notes

Results recorded while implementing the change, to draw on when writing it up.

## The proposal's Check, end to end (task 5.1)

Run on Linux, on commit `77e1003`, with the lab started from the workspace and the load generator
at its baseline of 20 payments/s.

### 1. The workspace holds nothing that gives the answer away

`apply provider-timeouts` built `../incident-hero-workspace` from commit `77e1003`:
- top level: `.config`, `.editorconfig`, `.gitattributes`, `.gitignore`, `Directory.Build.props`,
  `Directory.Packages.props`, `IncidentHero.slnx`, `global.json`, `grafana/`, `src/`, `tests/`
  (only `IncidentHero.IntegrationTests`);
- none of `scenarios/`, `openspec/`, `runbooks/`, `README.md`, `.github/`, the harness, its tests or
  the regression tests;
- one commit, `Lab <lab@localhost>`, "Import the payments lab"; `git diff` and `git status` empty;
- a case-insensitive search outside `.git/` for "scenario", "provider-timeouts" and
  `ANSWER-KEY-CANARY` finds nothing.

### 2. The fault shows the answer key's symptoms

5 minutes of baseline, then `trigger provider-timeouts`, then samples of the dashboard's queries
(5-minute rates) and the answer key's Polly and provider-call queries (1-minute):

| Signal | Baseline | +1 min | +3 min | +5 min |
| --- | --- | --- | --- | --- |
| p95 latency, payments-api | 24 ms | 24 ms | **10 s** | **10 s** |
| Error rate, payments-api | 0 | 2% | 45% | **85%** (still rising) |
| Request rate, payments-api | 19/s | 19/s | 19.9/s | 19.8/s |
| p95 latency, ledger-api | 6 ms | 5 ms | 5 ms | 5 ms |
| Queue depth, both queues | 0 | 0 | 0 | 0 |
| `OnTimeout` / `OnRetry` a minute | 0 | 316 | 348 | 456 |
| `OnCircuitOpened` a minute | 0 | 0 | 4 | 7 |
| Calls to the provider a second | 20 | 17.9 | 6.7 | 8.8 |
| Calls to the provider in flight | 1 | **286** | 1 | 1 |

Polly's log shows "The operation didn't complete within the allowed timeout of '00:00:10'", and
TraceQL finds payments of 10, 10, 10, 20 and 30 s. The same as from the old worktree: the
workspace changes where the code comes from, not how the lab behaves.

The general runbook's queries (`runbooks/slow-dependency.md`, task 4.1) were run in an earlier lab
from the workspace with the fault active, with `payments-api` and `9091` filled in. Each showed the
symptoms; its slow-database queries returned nothing, as they should for this fault.

### 3. Grading by hand separates the defect from the fix

`dotnet test --project <project> -- --filter-trait "Scenario=provider-timeouts"`:

| Code | Result | Time |
| --- | --- | --- |
| Main checkout | 2 passed | about 1 min |
| Copy of the workspace (defect) with `tests/Scenarios.RegressionTests` added | **2 failed** | 2 min 40 s |
| The same copy with `fix.patch` applied | 2 passed | about 1 min |

With the defect, the first test fails with "payments-api did not answer within 10 s: it is waiting
on the slow provider instead of failing fast", and the second with "Waited 60 s for 3 client spans
to /authorize": the defect makes more than 3 calls. The answer key first said only the first test
fails; it now says both do.

With `fix.patch` applied, `src/PaymentsApi/Program.cs` in the copy is identical to the main code.

### 4. Reset

`reset` removed `../incident-hero-workspace`; the grading copy was deleted by hand.

## The leak test catches each kind of leak (tasks 3.3 and 4.1)

Each deliberate break failed the named check, naming the file, and was reverted:

| Break | Failing check | Message |
| --- | --- | --- |
| `scenarios/` added to the workspace's paths | forbidden paths, and file contents | `scenarios/provider-timeouts/answer-key.md (under scenarios)`, and the canary, "scenario" and "provider-timeouts" found in it |
| A canary pasted into `src/LedgerApi/Program.cs` | file contents | `src/LedgerApi/Program.cs contains 'ANSWER-KEY-CANARY'` |
| "provider-timeouts" in a comment in `src/LedgerApi/Program.cs` | file contents | `src/LedgerApi/Program.cs contains 'provider-timeouts'` |
| "provider-timeouts" appended to the runbook | runbooks | `runbooks/slow-dependency.md contains 'provider-timeouts'` |

`ScenarioHarness.Tests` still runs in well under a second (14 tests, about 0.6 s), with each test
building its own workspace.

## Differences from the design found while implementing

- `git init` runs before `git apply`: outside a repository, `git apply` uses any repository a parent
  folder belongs to and skips paths outside it (task 2.1).
- The regression project links every `Support/` file except `SharedLab.cs`, whose unused collection
  is an xUnit analyser error (task 1.1).
- The workspace commit sets `commit.gpgsign=false` as well as the author: this machine's global git
  config signs every commit.
- Database spans use `db.system.name`, not `db.system`, in this Npgsql version (task 4.1).
