# Spec Delta

## ADDED Requirements

### Requirement: Every investigation ends with findings
An investigation SHALL end with the agent's written findings, also when it has used up its queries. Once
they are used up, the agent SHALL be asked for its findings and SHALL NOT be offered any more queries.
The findings SHALL be given to the agent that answers, and kept in the run record.

#### Scenario: The queries run out
- **WHEN** the agent has made as many queries as a run allows and would go on querying
- **THEN** it is asked for its findings with no query tools on offer, and what it writes is in the run record

#### Scenario: The agent stops by itself
- **WHEN** the agent writes its findings with queries left
- **THEN** the investigation ends there, and it isn't asked again

#### Scenario: Several queries at once
- **WHEN** the agent asks for more queries in one turn than it has left
- **THEN** those past the limit are refused and recorded as such, and the agent is then asked for its findings

### Requirement: The structured answer is given without thinking
The agent that gives the structured answer SHALL ask the model not to think first, so that its output
limit goes to the answer. The agent that investigates SHALL still let the model think.

#### Scenario: The requests of one run
- **WHEN** a diagnosis runs
- **THEN** the request for the structured answer turns the model's thinking off, and the investigation's requests don't
