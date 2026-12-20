# scenario-harness Specification

## Purpose
Plants a known fault in a throwaway copy of the lab and sets it off, so every diagnosis has a
known root cause to be scored against. Also keeps each fault's fix and regression test with it.
It also owns the stubbed payment provider that scenarios act on: a stand-in for a third party whose
behaviour a trigger can change while the lab runs.

## Requirements

### Requirement: A scenario is a complete fault package
Each scenario SHALL have a defect patch, a trigger, a reference fix, a regression test and a
runbook. A scenario missing any of them is not a scenario.

#### Scenario: Provider-timeouts package
- **WHEN** the provider-timeouts scenario is inspected
- **THEN** it has a defect patch, a trigger definition, a reference-fix patch and a runbook
- **AND** a regression test for it exists in the test suite

### Requirement: The main code has no planted defects
The code on the main branch SHALL contain no scenario defect. Defects exist only as patches, so
the lab started from the main checkout is healthy and every test passes.

#### Scenario: Lab from the main checkout
- **WHEN** the lab is started from the main checkout under baseline load
- **THEN** no scenario's symptoms appear
- **AND** every scenario's regression test passes

### Requirement: Applying a scenario plants its defect in a throwaway worktree
The harness SHALL apply a scenario by creating a git worktree from the current commit and applying
the scenario's defect patch there. The main checkout stays unchanged.

#### Scenario: Apply provider-timeouts
- **WHEN** the harness applies the provider-timeouts scenario
- **THEN** a worktree exists with the defect patch applied
- **AND** the main checkout has no changes

#### Scenario: A worktree already exists
- **WHEN** the harness applies a scenario while a scenario worktree already exists
- **THEN** it stops with a message saying to reset first
- **AND** the existing worktree is unchanged

#### Scenario: Defect patch does not apply
- **WHEN** the scenario's defect patch does not apply cleanly to the current commit
- **THEN** the harness stops with an error naming the scenario
- **AND** no worktree is left behind

### Requirement: Triggering a scenario sets off its fault in the running lab
The harness SHALL fire a scenario's trigger against the lab that is already running, and SHALL
fail with a clear message when the lab is not running.

#### Scenario: Trigger provider-timeouts
- **WHEN** the lab is running from the scenario worktree and the harness triggers provider-timeouts
- **THEN** the provider becomes slower than payments-api's time budget

#### Scenario: Lab not running
- **WHEN** the harness triggers a scenario and the lab is not running
- **THEN** it stops with a message saying the lab must be started first

### Requirement: Resetting removes the scenario worktree
The harness SHALL remove the scenario worktree on reset, discarding any change made in it.

#### Scenario: Reset after a scenario
- **WHEN** the harness resets after a scenario was applied and changed
- **THEN** the worktree no longer exists
- **AND** the main checkout is unchanged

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

### Requirement: Each scenario has a runbook
Each scenario SHALL have a runbook for a human on call, giving the symptoms, where to look in
Grafana, the root cause and the fix.

#### Scenario: Following the provider-timeouts runbook
- **WHEN** an engineer follows the runbook while the provider-timeouts fault is active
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
