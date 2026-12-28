# scenario-harness/answer-key-isolation Specification

## Purpose

Keeps every scenario's answer out of the agent's reach, so a diagnosis has to be worked out from
telemetry and code rather than read: what the workspace holds, canaries, the leak test and where
regression tests and runbooks live.

## Requirements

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

### Requirement: The workspace holds none of the agent
The workspace SHALL contain none of the incident agent's project: its instructions, category list,
tools or settings. The leak test SHALL fail, naming the scenario and the file, when any file of the
agent's project reaches a workspace.

#### Scenario: Inspecting a workspace
- **WHEN** the harness has applied any scenario and the workspace is searched
- **THEN** it has no folder or file of the agent's project, and its solution file lists no agent project

#### Scenario: The agent's project reaches the workspace
- **WHEN** a change makes the workspace include the agent's project
- **THEN** the test suite fails, naming the scenario and the file
