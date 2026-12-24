# Spec Delta

## ADDED Requirements

### Requirement: A trigger can seed the lab's database
A scenario's trigger SHALL be able to run SQL against the running lab's ledger database without
the person running it supplying a password, and with no change to any service's code or
configuration.

#### Scenario: Trigger missing-index
- **WHEN** the lab is running from the scenario workspace and the harness triggers missing-index
- **THEN** the ledger holds a few million more entries than before
- **AND** no lab service restarts

#### Scenario: Database not running
- **WHEN** the harness triggers missing-index and the lab's Postgres container is not running
- **THEN** it stops with a message saying the lab must be started first
- **AND** no SQL is run

#### Scenario: SQL fails
- **WHEN** the trigger's SQL fails in the database
- **THEN** the harness stops with an error that includes the database's message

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

## MODIFIED Requirements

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
