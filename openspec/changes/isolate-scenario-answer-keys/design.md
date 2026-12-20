# Design

## Context
See proposal.md (Why) for the leaks this closes. Today `apply` runs `git worktree add` from the
current commit and applies `defect.patch` there, so the worktree is a full checkout of the repo
with the defect sitting in `git diff`. The other pieces this change moves:
- `ProviderTimeoutsTests` sits in `tests/IncidentHero.IntegrationTests`, next to scenario-free
  tests, and uses that project's `Support/` helpers (`AppHostFixture`, `ProviderAdmin`, `Payments`,
  `Telemetry`).
- `ScenarioPatchTests` (in `ScenarioHarness.Tests`) makes its own temporary worktree to check the
  patches.
- The repo's top level holds the code (`src/`, `tests/`, `grafana/`, the build files), and the
  material about it (`README.md`, `openspec/`, `scenarios/`, `.github/`, `requests.http`,
  `telemetry.http`).

Constraints:
- The lab must still build and start from what `apply` produces, on Windows (Docker Desktop) and
  on Linux CI.
- `ScenarioHarness.Tests` has to stay fast and Docker-free.
- No new packages.

## Goals / Non-Goals

**Goals:**
- One function builds a workspace, and every caller uses it: `apply`, the leak test and the patch
  test. What the tests check is exactly what the agent will get.
- Keep a scenario's answer key in the repo, next to its patches, but out of every workspace.

**Non-Goals:**
- Automating grading. This change makes grading possible (regression tests that can be added to a
  copy of a workspace) and checks it by hand. The PR gates that run it come in phase 4.
- Stopping an agent that can reach GitHub or the internet. The agent's tools come in phase 1.

## Decisions

### The workspace is built with `git archive`, then patched, then committed once
`apply` does five steps, all with the `git` the harness already shells out to:
1. `git -c core.autocrlf=false -c core.eol=lf archive --format=tar --output=<temp>.tar HEAD --
   <allowlist>` writes the committed files under the allowlisted paths at the current commit to a
   tar file, with LF line endings on every OS (see below).
2. `TarFile.ExtractToDirectory` (in the base library) unpacks it into the workspace folder.
3. `git init`, so the workspace is a repository of its own before anything is patched.
4. `git apply <defect.patch>`. Without `--index`, `git apply` changes only the files, like a plain
   patch tool. Run outside a repository, it would treat any repository the folder happens to sit
   in (a parent folder under git) as its own, and silently skip paths outside the folder.
5. `git add -A`, and one commit with a fixed neutral identity and message
   (`Lab <lab@localhost>`, "Import the payments lab"). The commit is made with `-c user.name/email`
   and `-c commit.gpgsign=false`, so it doesn't depend on, or reveal, the machine's git config.

The order matters: the defect goes in before the first commit, so the history has nothing to diff
against.

**Line endings are forced to LF.** `.gitattributes` says `* text=auto`, so `git archive` writes
files with the machine's native line endings, which are CRLF under Git for Windows' default
`core.autocrlf=true`. The patches are LF, so on Windows `git apply` would fail on every context
line. Forcing LF for the archive makes the workspace identical on every OS. The .NET build doesn't
care, and git normalises line endings again when the workspace is committed.

Alternatives:
- **Keep `git worktree add`, then delete what isn't allowed and replace `.git`.** That's a
  denylist: anything new in the repo leaks until someone remembers to delete it.
- **Copy files from the working tree.** It would bring `bin/`, `obj/`, untracked files and
  uncommitted edits. `git archive` takes exactly the committed tree, like the old worktree did.
- **Pipe `git archive` straight into `tar`.** It needs a shell, and `tar` behaves differently on
  Windows. Writing a temporary tar file and unpacking it in .NET works the same everywhere.

### The allowlist: top-level entries, plus one exclusion
The allowlist lives in the harness as a list of repo paths:
- `src/`, except `src/ScenarioHarness` (passed to `git archive` as an `:(exclude)` pathspec)
- `tests/IncidentHero.IntegrationTests`
- `grafana/` (the AppHost bind-mounts files from it)
- the build files: `IncidentHero.slnx`, `Directory.Build.props`, `Directory.Packages.props`,
  `global.json`, `.config/`, `.editorconfig`, `.gitattributes`, `.gitignore`

`src/` is listed whole, so a new service is in the workspace without anyone editing the list. Only
the harness itself is excluded, because it knows the scenario names and triggers. Everything else
(`README.md`, `openspec/`, `scenarios/`, `runbooks/`, `.github/`, `requests.http`,
`telemetry.http`, the other test projects) is out because it isn't listed.

The simpler option, one flat list of every file, would need editing for each new project. A
denylist would be shorter, but it fails open.

### The solution file is filtered, not regenerated
`IncidentHero.slnx` lists `src/ScenarioHarness` and the test projects that stay out, so the copy
in the workspace wouldn't build as is. The harness loads it with `XDocument` and removes every
`<Project>` whose path isn't in the workspace. Running `dotnet sln remove` would also work, but it
starts the .NET CLI once per project. The slnx is plain XML, so filtering it is a few lines.

### One workspace builder, used by `apply`, the leak test and the patch test
`Worktree` becomes `Workspace`, with `Build(scenario, folder)` and `Remove(folder)`:
- **`apply`** builds into `../incident-hero-workspace`. It refuses if the folder exists, and
  deletes a half-built folder if a step fails.
- **`reset`** removes that folder. A plain recursive delete fails on Windows, because git marks
  the files in `.git/objects` read-only, so `Remove` clears the read-only attribute first.
- **`ScenarioPatchTests`** builds each scenario's workspace into a temporary folder, which
  already applies the defect, then checks that `fix.patch` applies on top. It no longer needs a
  worktree of its own.
- **The leak test** builds every scenario's workspace into a temporary folder and checks it (see
  below).

The workspace's folder name and commit don't name the scenario. The harness remembers which
scenario it applied by printing it, not by writing a marker file into the workspace.

### Regression tests: their own project, sharing the integration tests' helpers by linking
`tests/Scenarios.RegressionTests` is a new xUnit v3 project referencing the AppHost.
`ProviderTimeoutsTests` moves there and is tagged `[Trait("Scenario", "provider-timeouts")]`, so
grading can run one scenario's tests with `--filter-trait "Scenario=provider-timeouts"`.

It needs the integration tests' `Support/` helpers. The project includes them as linked source
files (`<Compile Include="../IncidentHero.IntegrationTests/Support/**/*.cs" LinkBase="Support" />`),
except `SharedLab.cs`: each regression class starts its own lab, and an unused collection
definition is an xUnit analyser error (xUnit1073).
In a copy of a workspace, the regression project sits at the same relative path, and
`IncidentHero.IntegrationTests/Support` is in the workspace, so the link still resolves when
grading.

Alternatives:
- **A shared helper library** (`tests/IncidentHero.Testing`). It's the textbook answer, but the
  helpers use `Assert` and `TestContext`, so the library would need extra xUnit packages, which
  this change rules out. Linking two projects to one folder of source files needs nothing new.
- **Referencing the integration test project.** With xUnit v3 every test project is an
  executable, and one test executable referencing another is awkward to run.
- **Keeping the regression test inside `scenarios/<name>/`.** That would put the whole package in
  one folder, but a test project that compiles files from outside its own folder is surprising to
  a .NET reader. Using the trait keeps the link between a test and its scenario explicit.

Grading by hand (the spec's "Grading a fix") is:
1. Copy the workspace.
2. Copy `tests/Scenarios.RegressionTests` into the copy, at the same relative path.
3. Run `dotnet test --project tests/Scenarios.RegressionTests -- --filter-trait "Scenario=<name>"`.

The answer key says this, and the Check runs it. It isn't a harness command yet, because the
phase 4 PR gates will own it.

### Canaries: one fixed prefix, plus a GUID per file
A canary reads `ANSWER-KEY-CANARY <guid>`. The prefix lets the leak test find *any* canary, even
one nobody registered, and the GUID says which file leaked. Where each one goes:
- **`fix.patch`:** on a line before the first `diff --git`. `git apply` ignores text before the
  first diff, which is where commit messages sit in `git format-patch` output.
- **`answer-key.md`:** an HTML comment on the first line, so it doesn't show when rendered.
- **Each regression test file:** a comment on the first line.

`defect.patch` gets no canary, because its content becomes the workspace's code. A canary in it
would end up in the workspace and fail the leak test by design.

### The leak test
`WorkspaceLeakTests`, in `ScenarioHarness.Tests`, runs one case per scenario folder. Each case
builds the workspace into a temporary folder, then fails, naming the scenario and the file, if:
- any file sits under a forbidden path: `scenarios/`, `openspec/`, `runbooks/`, `README.md`,
  `.github/`, `src/ScenarioHarness`, `tests/ScenarioHarness.Tests` or
  `tests/Scenarios.RegressionTests`. The test keeps this list itself. Checking the workspace against
  the builder's own allowlist would be circular: a path wrongly added to the allowlist would pass;
- any file outside `.git/` contains `ANSWER-KEY-CANARY`, the name of any scenario folder, or the
  word "scenario" in any letter case;
- `git rev-list --count HEAD` isn't 1, or the commit's message or author names a scenario.

It builds and searches, but doesn't compile or start anything, so it takes about a second per
scenario.

### Runbooks: a generic guide written from the answer key's first half
`runbooks/slow-dependency.md` keeps the parts of today's runbook that apply to any slow downstream
call:
- the dashboard symptoms;
- the PromQL, LogQL and TraceQL that show retries, timeouts, breaker state and calls in flight;
- how to tell a slow dependency from a dependency that's down or from a slow database.

It names a service and port only where a query needs them, as a parameter to fill in. It doesn't
name the scenario, its settings or the fix. `runbooks/` isn't in the workspace either: in phase 3
the agent gets runbooks through a retrieval tool, not as files next to the code.

`scenarios/provider-timeouts/runbook.md` becomes `answer-key.md`. It keeps everything it has now,
including the symptoms (a grader needs them), and adds the grading steps above.

### The giveaways
- **The trigger mapping (`wiremock.json`)** loses its `Title`. WireMock doesn't need one, and the
  agent could otherwise see it in the provider's admin API.
- **Comments that mention scenarios** in the copied paths are reworded:
  - `AppHost.cs` (two places): the stubbed provider's admin API lets mappings change at runtime,
    which is why the port is fixed, and the image is pinned so its behaviour can't change.
  - `PaymentProviderTests.cs` and `Support/ProviderAdmin.cs`: they describe what the tests do to the
    stub, without mentioning triggers.
  - `Directory.Packages.props`: the `<!-- ScenarioHarness -->` label becomes `<!-- Lab tooling -->`.

  The leak test's search for the word "scenario" keeps them out from now on.
- **The defect's own comment** ("give the slow provider more time…") stays. A real bad change
  comes with the reasoning of whoever made it, and reading that reasoning critically is part of
  the diagnosis.

## Under the hood
- **`git archive`** writes the tree of a commit, not the working directory, so it never sees
  `bin/`, `obj/`, untracked files or uncommitted edits. A pathspec can limit it to some paths, and
  `:(exclude)path` removes one. Files marked `export-ignore` in `.gitattributes` are skipped too;
  this repo marks none.
- **Line-ending conversion:** with `text=auto`, git stores text files with LF and converts them on
  the way out, to `core.eol` (native by default) or to CRLF when `core.autocrlf=true`. `git archive`
  applies the same conversion as a checkout, so the `-c` settings decide what lands in the tar.
- **`git apply` without `--index`** acts like `patch`: it reads the diff headers and changes the
  files relative to the repository's top folder, without touching the index. Run from a
  subfolder of a repository, it ignores paths outside that subfolder, which is why the workspace
  is made a repository first.
- **A commit's identity** comes from `user.name` and `user.email`, set with `-c` for just that
  command. Without them, `git commit` fails on a machine with no global git config, such as a CI
  runner.
- **Read-only `.git` files:** git writes its object and pack files read-only. On Linux that
  doesn't stop deleting them, because deleting needs write permission on the folder, not the
  file. On Windows a read-only file can't be deleted, so `Directory.Delete(recursive: true)`
  throws unless the attribute is cleared first.
- **`System.Formats.Tar`** has been in the base library since .NET 7. `TarFile.ExtractToDirectory`
  unpacks the ustar/pax format that `git archive` writes.
- **Linked `<Compile>` items** let MSBuild compile a file from another folder as if it were in
  this project. `LinkBase` sets where it appears in the IDE. The file has one copy on disk, so
  both projects always compile the same helpers.
- **xUnit traits** are name/value tags on a test class or method. Under Microsoft.Testing.Platform,
  `--filter-trait "Name=Value"` after `--` runs only the tests with that tag.
- **Canary strings** come from public benchmarks such as BIG-bench, which put a GUID in their data
  so anyone can later check whether a model was trained on it. Here the same string also catches a
  leak within a single run.

## Risks / Trade-offs
- **[The allowlist misses a file the lab needs, so the workspace doesn't build]** → The Check
  builds and starts the lab from a workspace. `src/` is listed whole, so new projects are in
  automatically. A `dotnet build` in the leak test would catch this on every run, but it would
  make `ScenarioHarness.Tests` take minutes instead of seconds. So this is left to the Check and
  the next person who runs a scenario.
- **[The integration tests tell the agent the provider is a stub that tests can slow down]**
  (`PaymentProviderTests`, `ProviderAdmin`) → It's the same for every scenario, so it says
  nothing about which fault is planted. A real repo also has tests for its fakes. Removing them
  would also drop the check that triggers work.
- **[Windows behaviour can't be checked in Linux CI]** Two steps differ on Windows: the forced LF
  line endings, and clearing read-only `.git` files before deleting. → Both are covered by a
  hand-check on Windows (apply, start the lab, reset) listed in the tasks' workflow follow-up.
- **[`apply` only sees committed code]** → As before with the worktree. `apply` prints the commit
  it used, so an uncommitted edit missing from the workspace is easy to spot.
- **[`reset` deletes a folder recursively]** → It only ever deletes the one fixed path,
  `../incident-hero-workspace`, never a path it was given.
- **[Linked helper files can break the regression project]** → An edit in `Support/` that breaks
  the regression tests fails CI, since `dotnet test` builds and runs every project.
- **[The public repo stays public]** → A model trained on it could know the answers. The canaries
  let that be tested. Keeping held-out scenarios private is the actual fix, and it's out of scope
  here.

## Migration Plan
1. Anyone with an old scenario worktree runs the current `reset` before pulling this change. If
   they forget, `git worktree remove --force ../incident-hero-scenario` removes it afterwards.
2. The README's "Running a scenario" commands stay the same (`apply`, `trigger`, `reset`). Only the
   folder they print changes, to `../incident-hero-workspace`.
3. Rollback is reverting the change. Patches, triggers and the answer key keep working with the old
   harness, because their content doesn't change apart from the canaries, which `git apply`
   ignores.
