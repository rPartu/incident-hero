# scenario-harness Specification

## Purpose
Plants a known fault in a throwaway copy of the lab and sets it off, so every diagnosis has a
known root cause to be scored against. Also keeps each fault's fix and regression test with it.
It also owns the stubbed payment provider that scenarios act on: a stand-in for a third party whose
behaviour a trigger can change while the lab runs.

## Requirements

### Requirement: A scenario is a complete fault package
Each scenario SHALL have a defect patch, a trigger, a reference fix, a regression test and an
answer key. A scenario missing any of them is not a scenario.

#### Scenario: Provider-timeouts package
- **WHEN** the provider-timeouts scenario is inspected
- **THEN** it has a defect patch, a trigger definition, a reference-fix patch and an answer key
- **AND** a regression test for it exists in the scenario regression tests

#### Scenario: Missing-index package
- **WHEN** the missing-index scenario is inspected
- **THEN** it has a defect patch, a trigger definition, a reference-fix patch and an answer key
- **AND** a regression test for it exists in the scenario regression tests

### Requirement: The main code has no planted defects
The code on the main branch SHALL contain no scenario defect. Defects exist only as patches, so
the lab started from the main checkout is healthy and every test passes.

#### Scenario: Lab from the main checkout
- **WHEN** the lab is started from the main checkout under baseline load
- **THEN** no scenario's symptoms appear
- **AND** every scenario's regression test passes

### Requirement: Applying a scenario plants its defect in a clean workspace
The harness SHALL apply a scenario by building a new workspace beside the repo from an allowlist
of the repo's paths at the current commit, applying the scenario's defect patch there, and
recording the result as the first commit of a new git repository. The lab SHALL build and start
from the workspace. The main checkout stays unchanged.

#### Scenario: Apply provider-timeouts
- **WHEN** the harness applies the provider-timeouts scenario
- **THEN** a workspace exists whose code contains the defect
- **AND** the lab builds and starts from it
- **AND** the main checkout has no changes

#### Scenario: A workspace already exists
- **WHEN** the harness applies a scenario while a scenario workspace already exists
- **THEN** it stops with a message saying to reset first
- **AND** the existing workspace is unchanged

#### Scenario: Defect patch does not apply
- **WHEN** the scenario's defect patch does not apply cleanly to the current commit
- **THEN** the harness stops with an error naming the scenario
- **AND** no workspace is left behind

### Requirement: Triggering a scenario sets off its fault in the running lab
The harness SHALL fire a scenario's trigger against the lab that is already running, and SHALL
fail with a clear message when the lab is not running.

#### Scenario: Trigger provider-timeouts
- **WHEN** the lab is running from the scenario workspace and the harness triggers
  provider-timeouts
- **THEN** the provider becomes slower than payments-api's time budget

#### Scenario: Lab not running
- **WHEN** the harness triggers a scenario and the lab is not running
- **THEN** it stops with a message saying the lab must be started first

### Requirement: A trigger can seed the lab's database
A scenario's trigger SHALL be able to run SQL against the running lab's ledger database without
the person running it supplying a password, and with no change to any service's code or
configuration.

#### Scenario: Trigger missing-index
- **WHEN** the lab is running from the scenario workspace and the harness triggers missing-index
- **THEN** the ledger holds 1.75 million more entries than before
- **AND** no lab service restarts

#### Scenario: Database not running
- **WHEN** the harness triggers missing-index and the lab's Postgres container is not running
- **THEN** it stops with a message saying the lab must be started first
- **AND** no SQL is run

#### Scenario: SQL fails
- **WHEN** the trigger's SQL fails in the database
- **THEN** the harness stops with an error that includes the database's message

### Requirement: Resetting removes the scenario workspace
The harness SHALL remove the scenario workspace on reset, discarding any change made in it.

#### Scenario: Reset after a scenario
- **WHEN** the harness resets after a scenario was applied and changed
- **THEN** the workspace no longer exists
- **AND** the main checkout is unchanged

### Requirement: Resetting discards the lab's ledger data
The harness SHALL remove the lab's persistent ledger data on reset, so the schema changes and
rows a scenario left behind don't carry over: the next lab start creates the database from
scratch.

#### Scenario: Reset after missing-index
- **WHEN** missing-index was applied and triggered, the lab is stopped, and the harness resets
- **THEN** the lab's ledger data no longer exists
- **AND** the next lab started from the main checkout has the main code's schema and no seeded
  entries

#### Scenario: Lab still running
- **WHEN** the harness resets while a container is still using the lab's ledger data
- **THEN** it stops with a message naming the container and saying to stop the lab first
- **AND** the workspace and the ledger data are unchanged

#### Scenario: No ledger data
- **WHEN** the harness resets and the lab has never stored ledger data
- **THEN** it removes the workspace and succeeds

### Requirement: The regression test separates the defect from the fix
Each scenario's regression test SHALL fail with the defect patch applied and pass both on the main
code and with the reference fix applied on top of the defect.

#### Scenario: Defect applied
- **WHEN** the regression test runs on code with the provider-timeouts defect applied
- **THEN** it fails

#### Scenario: Reference fix applied
- **WHEN** the regression test runs on code with the defect and then the reference fix applied
- **THEN** it passes

### Requirement: Scenario patches stay applicable
The test suite SHALL check that each scenario's defect patch applies to the current code and that
its reference fix applies on top of it, so a code change that breaks a scenario fails CI.

#### Scenario: Code change breaks a patch
- **WHEN** a change edits code that a scenario's defect patch touches, so the patch no longer applies
- **THEN** the test suite fails and names the scenario

### Requirement: Each scenario has an answer key
Each scenario SHALL have an answer key for the people who run and grade it: the symptoms, where
to look in Grafana, the root cause, the fix, the look-alike causes it rules out, and how to run
and regenerate the scenario.

#### Scenario: Following the provider-timeouts answer key
- **WHEN** an engineer follows the answer key while the provider-timeouts fault is active
- **THEN** the symptoms it lists are visible in Grafana
- **AND** the root cause and fix it names match the defect and reference fix

### Requirement: The stubbed provider can be slowed or failed while the lab runs
The stubbed payment provider's response delay SHALL be changeable, and it SHALL be switchable to
answer with a server error, while the lab runs, without restarting the provider or any service.

#### Scenario: Delay added
- **WHEN** a trigger sets the provider's delay to 10 seconds
- **THEN** each later authorisation response takes at least 10 seconds
- **AND** no lab service restarts

#### Scenario: Errors switched on
- **WHEN** a trigger switches the provider's errors on
- **THEN** each later authorisation request gets a 5xx response
- **AND** no lab service restarts

### Requirement: The stubbed provider starts healthy
The stubbed provider SHALL start with no delay and no errors every time the lab starts, so a
trigger from an earlier run never carries over.

#### Scenario: Restart after a trigger
- **WHEN** a trigger has slowed the provider and the lab is stopped and started again
- **THEN** the provider answers authorisation requests with success and no added delay

### Requirement: The stubbed provider sends no telemetry
The stubbed provider SHALL export no logs, metrics or traces, like a real third party, so what the
lab knows about it comes only from its callers.

#### Scenario: Querying the provider's telemetry
- **WHEN** payments have been authorised and Loki is queried for `{service_name="payment-provider"}`
- **THEN** no log lines are returned

### Requirement: The workspace holds no part of any answer key
The workspace the harness builds SHALL contain only what an engineer on call would have: the
lab's code with the defect already in it, its build files and the tests run before merging. It
SHALL contain no scenario files, planning documents, agent-facing runbooks, regression tests or
README, and its git history SHALL be one commit with neutral wording that hides the defect.

#### Scenario: Inspecting a provider-timeouts workspace
- **WHEN** the harness has applied provider-timeouts and the workspace is searched
- **THEN** it has no `scenarios/`, `openspec/` or `runbooks/` folder, no regression test and no
  README
- **AND** `git log` shows exactly one commit, whose message and author don't name the scenario
- **AND** `git diff` shows no changes

#### Scenario: A file added to the repo later
- **WHEN** a new file is added to the repo outside the paths the workspace is built from
- **THEN** the next workspace does not contain it

### Requirement: Nothing the agent can reach names the scenario
Neither the workspace nor the running lab SHALL name the active scenario, its defect or its fix:
not in a folder or file name, a commit, a code comment that refers to scenarios, or anything the
trigger leaves in the lab.

#### Scenario: Searching for the scenario's name
- **WHEN** the workspace's file names and contents, outside `.git/`, are searched for
  `provider-timeouts`, and for the word "scenario" in any letter case
- **THEN** there are no matches

#### Scenario: The trigger's mark on the lab
- **WHEN** provider-timeouts has been triggered and the stubbed provider's mappings are listed
- **THEN** no mapping's title or description names the scenario

#### Scenario: Seeded entries
- **WHEN** missing-index has been triggered and the seeded entries are read
- **THEN** no account ID, idempotency key or other value names the scenario, its defect or its fix

### Requirement: Answer-key files carry a canary
Each scenario's reference fix, answer key and regression tests SHALL each contain a canary: a
string unique to that file, recognisably not code, which appears nowhere else. If a canary turns
up in what the agent read or wrote, the run read the answer.

#### Scenario: Canaries in provider-timeouts
- **WHEN** the provider-timeouts files are inspected
- **THEN** its fix patch, its answer key and its regression tests each contain a canary
- **AND** no two of those files share a canary
- **AND** the fix patch still applies on top of the defect patch

### Requirement: The test suite catches answer-key leaks
The test suite SHALL build a workspace for every scenario without starting the lab, and SHALL fail,
naming the scenario and the file, when a workspace contains an answer-key path, a canary, a mention
of scenarios, or more than one commit. The answer-key paths are listed independently of what the
workspace is built from.

#### Scenario: An answer-key file reaches the workspace
- **WHEN** a change makes the workspace include a scenario's answer key
- **THEN** the test suite fails, naming the scenario and the file

#### Scenario: A comment mentions scenarios
- **WHEN** a change adds a comment mentioning scenarios to code that the workspace includes
- **THEN** the test suite fails, naming the scenario and the file

#### Scenario: A canary reaches the workspace
- **WHEN** a change copies a canary into code that the workspace includes
- **THEN** the test suite fails, naming the scenario and the file that holds the canary

### Requirement: Regression tests run outside the workspace
Scenario regression tests SHALL live in a test project of their own that is never copied into a
workspace. They SHALL run in CI on the main code, and a fix SHALL be graded by running them
against a copy of the workspace, so the agent can't read or edit them.

#### Scenario: CI on the main code
- **WHEN** the test suite runs on the main branch
- **THEN** the provider-timeouts regression test runs and passes

#### Scenario: Grading a fix
- **WHEN** the regression tests are added to a copy of a provider-timeouts workspace
- **THEN** they fail on the defect as it was planted
- **AND** they pass once the reference fix is applied to that copy

### Requirement: Agent-facing runbooks name no scenario's answer
Runbooks meant for the agent SHALL describe how to investigate a kind of symptom in general:
what to look at, and which queries tell look-alike causes apart. They SHALL name no scenario,
contain no canary, and give no scenario's defect or fix.

#### Scenario: Investigating a slow dependency
- **WHEN** an engineer follows the slow-dependency runbook while the provider-timeouts fault is
  active
- **THEN** its queries show the symptoms in Grafana
- **AND** the runbook doesn't name provider-timeouts, its resilience settings or the fix
