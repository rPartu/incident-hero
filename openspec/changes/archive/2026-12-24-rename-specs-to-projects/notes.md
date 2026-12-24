# Notes

## Verification (task 2.1), 2026-12-24
Run on main at 19aedca (PR 12 merged), with OpenSpec 2.4.2.

1. The deltas regenerated from main matched the committed ones exactly, and
   `openspec validate rename-specs-to-projects --strict` passed. The archive reported
   `+ 46, ~ 0, - 46` and retired the seven old spec files. `openspec list --specs` shows the ten
   capabilities with the counts in the proposal (3, 7, 6, 2, 7, 6, 5, 5, 3, 2) and no old name.
2. Comparing every requirement block in the seven specs on main with the ten new specs found the
   same 46 blocks, word for word.
3. `openspec validate --all --strict` passes: 10 specs, 0 failures. The archive wrote the four
   new scenario-harness Purposes on one line each; they were rewrapped to the specs' line width.

`dotnet build`, `dotnet format` and `dotnet test` were not run locally: the container has no .NET
SDK. No file outside `openspec/` changed, so CI on the pull request is the check.

## For the poison-message change
`add-poison-message-scenario` was started on the old PR 12 branch before this change. Its deltas
must target the new paths, mostly `scenario-harness/packages`, `scenario-harness/commands` and
`settlement-worker`.
