# Tasks

## 1. Deltas

- [x] 1.1 Confirm main still has the 46 requirements in the proposal's tables (`openspec list --specs`). If a spec has changed since this change was written, regenerate the deltas from main with the throwaway script from design decision 2. Verify:
  - every ADDED block matches its main block byte for byte;
  - each old capability's REMOVED list names all of its requirements and nothing else;
  - `openspec validate rename-specs-to-projects --strict` passes.

## 2. Verification

- [x] 2.1 Run the proposal's Check end to end and record the results in the change's notes:
  1. Archive the change. `openspec list --specs` shows the ten capabilities with the counts in the proposal, and no old name.
  2. The comparison script finds the same 46 requirement blocks on main and in the new specs.
  3. `openspec validate --all --strict` passes. `dotnet build`, `dotnet format --verify-no-changes` and `dotnet test` pass, as no code changed.
