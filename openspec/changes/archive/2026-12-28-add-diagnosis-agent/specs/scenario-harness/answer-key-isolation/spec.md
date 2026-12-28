## ADDED Requirements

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
