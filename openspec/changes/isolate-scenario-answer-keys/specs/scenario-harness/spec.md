## ADDED Requirements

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

### Requirement: Each scenario has an answer key
Each scenario SHALL have an answer key for the people who run and grade it: the symptoms, where
to look in Grafana, the root cause, the fix, the look-alike causes it rules out, and how to run
and regenerate the scenario.

#### Scenario: Following the provider-timeouts answer key
- **WHEN** an engineer follows the answer key while the provider-timeouts fault is active
- **THEN** the symptoms it lists are visible in Grafana
- **AND** the root cause and fix it names match the defect and reference fix

## MODIFIED Requirements

### Requirement: A scenario is a complete fault package
Each scenario SHALL have a defect patch, a trigger, a reference fix, a regression test and an
answer key. A scenario missing any of them is not a scenario.

#### Scenario: Provider-timeouts package
- **WHEN** the provider-timeouts scenario is inspected
- **THEN** it has a defect patch, a trigger definition, a reference-fix patch and an answer key
- **AND** a regression test for it exists in the scenario regression tests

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

### Requirement: Resetting removes the scenario workspace
The harness SHALL remove the scenario workspace on reset, discarding any change made in it.

#### Scenario: Reset after a scenario
- **WHEN** the harness resets after a scenario was applied and changed
- **THEN** the workspace no longer exists
- **AND** the main checkout is unchanged

## REMOVED Requirements

### Requirement: Applying a scenario plants its defect in a throwaway worktree
**Reason**: A git worktree of the repo gives the agent the defect as a diff, the history that
describes it, and every answer-key file.
**Migration**: Replaced by "Applying a scenario plants its defect in a clean workspace". The
`apply` command and its arguments are unchanged; it prints the workspace's path instead of the
worktree's.

### Requirement: Each scenario has a runbook
**Reason**: A scenario's runbook names its root cause and fix, so it is part of the answer key and
must not be retrievable by the agent.
**Migration**: Replaced by "Each scenario has an answer key" (`scenarios/<name>/answer-key.md`),
and by agent-facing runbooks in `runbooks/` that name no scenario.

## RENAMED Requirements

- FROM: `### Requirement: Resetting removes the scenario worktree`
- TO: `### Requirement: Resetting removes the scenario workspace`
