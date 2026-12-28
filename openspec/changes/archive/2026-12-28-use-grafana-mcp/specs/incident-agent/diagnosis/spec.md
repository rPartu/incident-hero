## MODIFIED Requirements

### Requirement: A missing model server or lab is reported plainly
When the model server or Grafana's MCP server can't be reached, the agent SHALL stop with a message that names
what it couldn't reach and its address, and a non-zero exit code, without saving a diagnosis.

#### Scenario: The model server is not running
- **WHEN** `diagnose` is run with the model server stopped
- **THEN** it exits non-zero with a message naming the model server's address

#### Scenario: The lab is not running
- **WHEN** `diagnose` is run with no lab running
- **THEN** it exits non-zero with a message naming the MCP server's address
