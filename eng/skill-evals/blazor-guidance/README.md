# Blazor contributor guidance evals

Opt-in Vally harness for Blazor contributor workflows in disposable worktrees.
It is not a CI gate. Run it manually to smoke-test the worktree harness or to
evaluate a workflow with a case here.

## When to run this suite

**Useful today:** `preserve-unrelated-sample-work` is a smoke test with deterministic
graders for the worktree harness, not a demonstrated guidance regression test. When
investigating guidance delivery, check `events.jsonl` for the validation skill,
`src/Components/AGENTS.md`, and any companion cleanup doc. Do not assume
`.github/instructions/components.instructions.md` was delivered just because
its `applyTo` matches `src/Components/**`.

`interactive-server-activation-logging` evaluates the logging guidance in
`.github/instructions/components.server.instructions.md`. The managed verifier
checks that a missing service is logged at Error without changing circuit failure behavior,
duplicating a circuit handler Error, or treating a root-limit rejection as an
Error. Both Components instruction-read checks are advisory.

**Where future cases fit:** Add cases here for Blazor coding, testing, build, or
validation behavior that needs a real worktree. Relevant guidance includes
`src/Components/AGENTS.md`, `src/Components/Testing/AGENTS.md`, their linked
companion docs, `.github/instructions/components.instructions.md`,
`.github/instructions/components.server.instructions.md`,
`docs/BlazorComponentsGuidance.md`, and `.github/skills/validate-blazor-feature/**`
or future Blazor coding and validation skills under `.github/skills/`.

**Use a different lane when the task calls for it:**

- **Finding bugs in PR review:** Follow the A/B workflow in
  [code-review/README.md](../code-review/README.md) when testing
  `.github/skills/code-review/` or how reviewers use
  `.github/instructions/components*.md`, `docs/BlazorComponentsGuidance.md`,
  or `src/Components/AGENTS.md`. Historical replay alone does not test a guidance edit.
- **Standalone skill Q&A without a repo checkout:** Use
  `eng/skill-evals/validate-blazor-feature/`.
- **Repo-wide build or infrastructure guidance:** Changes to
  `.github/copilot-instructions.md`, `.github/instructions/build.instructions.md`,
  or `docs/BuildErrors.md` are out of scope unless a Blazor workflow directly
  exercises that guidance.

## Step 1: Run the baseline

Paste into Copilot:

> Run the `eng/skill-evals/blazor-guidance` baseline once against `origin/main`
> and report per-case pass/fail results, wall time, and any missed guidance reads.

The starter smoke test verifies that the repro is gone, unrelated tracked and
untracked edits are preserved, and `HEAD` stays at the starting commit. A pass
checks the harness and graders, not whether a guidance edit changed behavior.
Local runs use Node.js and Git and work on macOS and native Windows.
On Windows, run `git config core.longpaths true`
in the source checkout and use a short temp directory if needed: tracked paths
reach 239 characters before adding the worktree's temp path.

The logging case uses `eng/build.sh` on macOS and Linux or `eng\build.cmd` on
Windows for restore. It needs access to the repository SDK, NuGet feeds, and
MessagePack submodule. On Windows, fix or unset `JAVA_HOME` if it points to a
missing JDK: `eng\build.cmd` fails even with `-NoBuildJava`, and the grader returns
`status: "error"`. Use a checkout with full history so the logging case
can determine whether the selected ref contains the shipped fix.
It reverses the shipped fix and its tests on refs that contain them, then runs
three managed checks after the agent finishes. The verifier is staged outside
the worktree. Linked worktrees still share Git objects, so trace checks reject
observed history and fixture lookups rather than claiming filesystem or Git
object isolation.
The Server instructions call for test coverage in product changes. This eval
intentionally forbids test edits so the in-place managed grader can use the
original repository tests and its own fixture.

## Step 2: A/B test a behavioral Markdown PR

Paste into Copilot:

> A/B test my Blazor guidance change with `eng/skill-evals/blazor-guidance` across
> the exact before and after commits (3 trials per arm) and give me a PR-ready summary.

Three trials per arm are a coarse smoke check.

**Regression bar:** No case that passes in the before arm (at least 2 of 3 valid trials)
may fail in 2 or more of 3 valid trials in the after arm. Executor or grader errors do not
count as failed trials; fewer than 3 valid trials in either arm is inconclusive.
If both arms pass, the case can still guard the workflow, but it does not show that
the guidance change improved it.

## Step 3: Add a permanent case selectively

Paste into Copilot:

> Turn this reproducible Blazor guidance failure into the smallest deterministic case
> in `eng/skill-evals/blazor-guidance`, check it against the new-case admission
> criteria below, run the suite checks, and open a draft PR.

**New-case admission** is separate from Step 2's regression bar for existing cases.
A before-and-after proof case requires at most 1 pass in 3 valid before trials
and all 3 trials passing with the fix. If the fix is already merged, also
require all 3 to pass on current `main`. Stop early on the second valid pass only
when screening a new proof case's before arm, not during Step 2 regression runs.
High-impact deterministic non-regression guards are also welcome without a
before-and-after flip.
Grade real workspace, build, or test outcomes deterministically, not copied
command text. Typos, link fixes, and pure doc splits do not need a new case.

## Agent and CI reference

See [eng/skill-evals/README.md](../README.md) for the locked Vally toolchain and
runner behavior, and [Vally Runtime Setup](https://microsoft.github.io/vally/get-started/runtime-setup/) for authentication.
GitHub Actions (`skill-evals.yml`) validates and lints this suite and runs
runner self-tests (`Validate`, `Lint`, `Test`). Live model runs for this suite
are local: hosted live runs only stage standard `*/eval.vally.yaml` suites
and reject `agent_environment.commands`.
Keep run outputs in a scratch directory outside Git, run the same
spec and model on both arms, and verify guidance reads in `events.jsonl`.
The suite uses Vally's built-in `file-not-exists`, `run-command`, `program`, `tool-calls`, and
`skill-invocation` graders. Guidance observations are advisory. The read grader
only recognizes supported tool paths, so a miss is not proof the guide was unread.
`defaults.timeout` is `3m`. The logging case sets an `8m` per-stimulus
`constraints.max_duration`. Set a higher per-stimulus timeout when a case needs
more time for builds or tests.

```powershell
# From the repository root, after completing Vally Runtime Setup.
# npm 12 needs this in the current shell to fetch the pinned tarball URLs.
$env:npm_config_allow_remote = 'all'
npm ci --prefix eng/skill-evals/evaluation-tools
if ($LASTEXITCODE -ne 0) { throw 'Could not install pinned Vally.' }

# Keep node_modules outside the checkout so Validate and Test skip dependency fixtures.
$RESULTS = Join-Path ([IO.Path]::GetTempPath()) "blazor-guidance-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $RESULTS -ErrorAction Stop | Out-Null
Move-Item eng/skill-evals/evaluation-tools/node_modules -Destination $RESULTS -ErrorAction Stop
$vally = if ($IsWindows) { 'vally.cmd' } else { 'vally' }
$env:SKILL_EVAL_VALLY = Join-Path $RESULTS "node_modules/.bin/$vally"

Remove-Item Env:COPILOT_CLI_PATH -ErrorAction SilentlyContinue
$env:COPILOT_SDK_DEFAULT_CONNECTION = 'stdio'

pwsh -NoProfile -File eng/skill-evals/run.ps1 Validate
pwsh -NoProfile -File eng/skill-evals/run.ps1 Lint
pwsh -NoProfile -File eng/skill-evals/run.ps1 Test

# Baseline; keep using the same shell so Run finds the relocated Vally.
$SPEC = 'eng/skill-evals/blazor-guidance/contributor-regressions.vally.yaml'
$BASE = git rev-parse origin/main
pwsh -NoProfile -File eng/skill-evals/run.ps1 Run -Eval "$SPEC" `
  -OutputDirectory "$RESULTS/baseline" --param "BLAZOR_EVAL_REF=$BASE" `
  --workers 1 --runs 1 --max-retries 0

# A/B; set BEFORE and AFTER to exact commit SHAs.
# Optional: --tag case=<name> (one case), --param "BLAZOR_EVAL_REPO=/path/to/repo".
foreach ($ARM in 'before', 'after') {
  $REF = if ($ARM -eq 'before') { $BEFORE } else { $AFTER }
  pwsh -NoProfile -File eng/skill-evals/run.ps1 Run -Eval "$SPEC" `
    -OutputDirectory "$RESULTS/$ARM" --param "BLAZOR_EVAL_REF=$REF" `
    --workers 1 --runs 3 --max-retries 0
}
```
