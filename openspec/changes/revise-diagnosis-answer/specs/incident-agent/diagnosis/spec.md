## ADDED Requirements

### Requirement: A lab with nothing wrong can be diagnosed as such
The fixed list of categories SHALL include `no-fault`, for telemetry that shows nothing wrong in the
incident window compared with the baseline. A `no-fault` diagnosis SHALL name the component `none`,
and SHALL rest on evidence like any other: the quotes that show the lab is healthy. The agent's
instructions SHALL say when to give it, and that a single unusual data point is not an incident.

#### Scenario: A healthy lab
- **WHEN** the model answers `no-fault`, with the component `none` and evidence from the run's calls
- **THEN** the diagnosis is saved like any other, and graded against an answer key of `none` and `no-fault`

#### Scenario: A fault category without a component
- **WHEN** the model answers a category other than `no-fault` with the component `none`, or `no-fault` with a component other than `none`
- **THEN** the run is recorded as failed with the model's answer kept, and no diagnosis is saved

### Requirement: Flagged evidence gets one correction
When the check flags any evidence, the run SHALL ask the answering agent once for corrected
evidence, showing it each flagged quote, why it was flagged and the output of the call it cited.
Only the evidence may change. The corrected evidence SHALL be checked the same way, and the run
record SHALL keep both checks. For grading, evidence SHALL count as invented when the first check
flagged it, because the check can't tell whether a quote supports its observation.

#### Scenario: A reworded quote
- **WHEN** a quote joins a table's header to its values, so its text isn't in the cited call's output, and the correction quotes the lines as they appear
- **THEN** the saved diagnosis has the corrected evidence, and the run record shows the quote flagged by the first check and not by the second

#### Scenario: Invented evidence stays invented
- **WHEN** the first check flags a quote with a figure that no call returned, and the correction quotes a real line instead
- **THEN** the run record shows it flagged by the first check, and it counts as invented for grading

#### Scenario: A correction that changes the diagnosis
- **WHEN** the correction names a different component, category or mechanism
- **THEN** the saved diagnosis keeps those of the first answer, with the corrected evidence

#### Scenario: A correction that can't be read
- **WHEN** the correction can't be read as evidence
- **THEN** the first answer's diagnosis is saved, with its evidence and the first check, and the run record says why the correction was not used

## MODIFIED Requirements

### Requirement: The diagnosis is structured
A diagnosis SHALL name one component (a lab service, a dependency seen only from a service such as
the payment provider, the database or the broker, or `none` when nothing is at fault), one category
from a fixed list, a short mechanism, and the evidence it rests on. It SHALL NOT carry a confidence:
how sure the agent is gets measured by how often repeated runs agree. It SHALL be printed and saved
as JSON.

#### Scenario: A complete diagnosis
- **WHEN** a diagnosis finishes
- **THEN** the saved JSON has a component, a category from the list, a mechanism and at least one piece of evidence, and no confidence

#### Scenario: The model answers outside the format
- **WHEN** the model's answer can't be read as a diagnosis, or names a category that isn't on the list
- **THEN** the run is recorded as failed with the model's answer kept, and no diagnosis is saved

### Requirement: Evidence cites a query and quotes its result
Each piece of evidence SHALL cite the ID of the tool call it comes from and quote, exactly, one or
more whole lines of that call's output. After the answer, each citation SHALL be checked: evidence
whose call doesn't exist, or whose quote has a line that doesn't appear in that call's output, SHALL
be flagged as invented.

#### Scenario: Evidence the tools returned
- **WHEN** every piece of evidence cites a call of the run and quotes text found in that call's output
- **THEN** the run record reports no invented evidence, and no correction is asked for

#### Scenario: Invented evidence
- **WHEN** a piece of evidence cites a call that doesn't exist, or quotes a figure that isn't in the cited call's output
- **THEN** the run record lists it as invented, and the diagnosis is still saved
