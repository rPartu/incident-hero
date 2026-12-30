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
- **WHEN** the model answers a category other than `no-fault` with the component `none`
- **THEN** the run is recorded as failed with the model's answer kept, and no diagnosis is saved

#### Scenario: A component named with no fault
- **WHEN** the model answers `no-fault` with a component other than `none`
- **THEN** the diagnosis is saved with the component `none`, and the run record keeps the component the model named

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
more unbroken pieces of that call's output, each on its own line. After the answer, each citation SHALL
be checked. Evidence SHALL be flagged as invented when its call doesn't exist or gave no result, or when
a line of its quote isn't in that call's output. A figure SHALL only match a whole figure.

#### Scenario: Evidence the tools returned
- **WHEN** every piece of evidence cites a call of the run and quotes text found in that call's output
- **THEN** the run record reports no invented evidence

#### Scenario: Invented evidence
- **WHEN** a piece of evidence cites a call that doesn't exist, or quotes a figure that isn't in the cited call's output
- **THEN** the run record lists it as invented, and the diagnosis is still saved

#### Scenario: A copied piece that the model closed
- **WHEN** a quote is a piece of the cited call's output followed by `]]`, `"}` or `...`
- **THEN** the evidence is not flagged

#### Scenario: Evidence from a query without a result
- **WHEN** a piece of evidence cites a query that was refused past the limit, or that failed
- **THEN** the evidence is flagged as invented, whatever it quotes

#### Scenario: Part of a figure
- **WHEN** a quote is `0.9` or `9.3`, and the cited call's output only has `0.95` or `9.3e-05`
- **THEN** the evidence is flagged as invented
