# Spec Delta

## ADDED Requirements

### Requirement: The agent is asked for its findings
An agent that has used up its queries SHALL be asked for its findings and SHALL NOT be offered any more
queries. The findings of every investigation SHALL be given to the agent that answers, and kept in the run
record.

#### Scenario: The queries run out
- **WHEN** the agent has made as many queries as a run allows and would go on querying
- **THEN** it is asked for its findings with no query tools on offer, and what it writes is in the run record

#### Scenario: The agent stops by itself
- **WHEN** the agent writes its findings with queries left
- **THEN** the investigation ends there, and it isn't asked again

#### Scenario: Several queries at once
- **WHEN** the agent asks for more queries in one turn than it has left
- **THEN** those past the limit are refused and recorded as such, and the agent is then asked for its findings

#### Scenario: The agent never writes its findings
- **WHEN** the agent keeps asking for queries after it was asked for its findings
- **THEN** the investigation is stopped after a few more turns, and the diagnosis is still made, from the query results alone
