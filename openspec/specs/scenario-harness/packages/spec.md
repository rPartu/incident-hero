# scenario-harness/packages Specification

## Purpose

Defines what a scenario is: a planted fault packaged with its trigger, reference fix, regression
test and answer key, and the checks that keep every package usable against the current code.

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

#### Scenario: Poison-message package
- **WHEN** the poison-message scenario is inspected
- **THEN** it has a defect patch, a trigger definition, a reference-fix patch and an answer key
- **AND** a regression test for it exists in the scenario regression tests

### Requirement: The main code has no planted defects
The code on the main branch SHALL contain no scenario defect. Defects exist only as patches, so
the lab started from the main checkout is healthy and every test passes.

#### Scenario: Lab from the main checkout
- **WHEN** the lab is started from the main checkout under baseline load
- **THEN** no scenario's symptoms appear
- **AND** every scenario's regression test passes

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
