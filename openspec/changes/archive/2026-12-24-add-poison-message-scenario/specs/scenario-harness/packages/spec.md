# Spec Delta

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

#### Scenario: Poison-message package
- **WHEN** the poison-message scenario is inspected
- **THEN** it has a defect patch, a trigger definition, a reference-fix patch and an answer key
- **AND** a regression test for it exists in the scenario regression tests
