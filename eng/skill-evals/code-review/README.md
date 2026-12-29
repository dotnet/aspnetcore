# Validate review guidance with Vally

Use these prompts from an ASP.NET Core checkout. Replace the bracketed text
with your change, why you made it, and the behavior you expect.

**One-time setup:** For model runs, use an isolated disposable environment with
no unrelated files or credentials. The Vally local backend is not a sandbox;
the Copilot SDK executor approves tool calls. Set `COPILOT_GITHUB_TOKEN` in the
run environment to a dedicated, short-lived fine-grained PAT scoped to public
repositories with only **Copilot Requests (Read)**. Never paste the token into
chat or save it in an eval file. Model-free validation needs no token.

**1. Reproduce the finding.**

> I changed [file(s) or skill] because [reason]. Use Vally 0.22.0 to replay
> [PR link] at its pinned revision in
> `eng/skill-evals/code-review/corpus-replay.vally.yaml`.
> If it isn't there, add a case with the exact reviewed head, merge base and
> target base tip, and record what a correct finding must explain. Show what
> the unchanged guidance actually caught or missed; don't treat an incomplete
> run as a miss.

**2. Compare before and after.**

> Compare the old and new versions of [file(s) or skill] in a temporary Vally
> experiment derived from the corpus. Run the target PR and one or two clean controls
> with the same pins, prompts, model, judge and run counts. Vary only the
> edited file(s) or the `code-review` skill. Check `events.jsonl`
> for the guidance each arm actually received, then report whether the fix
> catches [expected finding] without adding unsupported findings on controls.
> If this is a structural refactor, split, deletion, or coding/build guidance
> instead of a historical review rule, skip the replay and compare the base
> and PR commits on one or two representative current-repo tasks.

**3. Keep the regression case.**

> Keep only the changes to [file(s) or skill] and the new case in
> `corpus-replay.vally.yaml` (reuse the case if it already exists).
> Remove the scratch experiment, subset spec and staged inputs. Run the
> model-free checks and open a PR with the before/after evidence, any
> inconclusive trials and what you observed on the controls.

<details>
<summary>Agent &amp; CLI reference (Vally 0.22.0)</summary>

[`corpus-replay.vally.yaml`](corpus-replay.vally.yaml) is the canonical
historical corpus. It reviews the pinned merge-base-to-head diff in a fresh
worktree at each PR head. The review prompt does not receive the rubric; the
prompt grader judges the completed review. This is not hosted `/review` or the
old guidance overlay. CI validates the spec without running the corpus;
[`eval.vally.yaml`](eval.vally.yaml) remains the separate standard one-skill
lane.

### Prepare a replay

Use Git, PowerShell 7, and Node.js 22.15 or later. Install Vally 0.22.0 with
`npm ci --prefix eng/skill-evals/evaluation-tools` and put that install's
`node_modules/.bin` on `PATH` to use the commands printed by the helper.
For model runs, let the Copilot SDK select its bundled CLI over stdio; do not
set `COPILOT_CLI_PATH` for this setup.
From the repository root, select your target and one or two clean controls:

```powershell
$prep = './eng/skill-evals/code-review/prepare_replay.ps1'
& $prep -Pr 63144,68953 -Path .github/instructions/components.instructions.md,docs/BlazorComponentsGuidance.md
# For a skill edit, choose -Skill instead of -Path:
& $prep -Pr 63144,68953 -Skill code-review
```

The helper slices the corpus, fetches missing pins into a reusable temp
`-CacheDir`, stages both arms under a fresh `-OutputDir`, and prints commands
for strict lint, experiment dry-run, and experiment run. It does not run
Vally. Use `-SkipFetch` offline when all pins are already cached. Do not use
a shallow or filtered source. The baseline defaults to the merge base with
`origin/main` (or `main`); override it with `-BaseRef` when needed.

List only intentional overlays, including any unchanged companion docs you
need in both arms. File overlays cannot delete; for a new file the before
arm leaves the historical checkout untouched. Review the reported historical
file statuses before interpreting the comparison. Replay `tuning` separately
and keep `excluded` cases out of scoring; the helper only accepts them with
`-AllowExcluded`. Keep the pinned diff command and provenance tags in sync.

The printed dry run checks plan resolution, not guidance delivery. Before
using the printed model run command, set
`$env:COPILOT_SDK_DEFAULT_CONNECTION = 'stdio'` in your PowerShell session. To
reproduce without a comparison, run only `--variant before` with the printed
run command. For structural, coding, or build changes, use separate
current-repo tasks without per-stimulus Git overrides and compare the two
commits with `vary: [/environment/git]` instead of replaying history.

### Verify delivery and interpret results

- Before counting an outcome, inspect each trial's `events.jsonl`. For skills,
  check `skill.invoked` and the loaded content; for files, check instruction
  context or a successful working-tree read containing the expected text.
  Check that the baseline did not receive the candidate. A path in a tool
  call, a file on disk, or skill discovery alone is not proof. Path-scoped
  instructions require matching working-tree file access; `git diff` alone
  does not trigger it. Mark deliveries you cannot establish as unverified.
- Keep the raw `results.jsonl` and transcripts. Check trial status and
  `trajectory.output` against the rubric and pinned source; the default judge
  uses the same model as the reviewer. Errors and timeouts can lower the
  reported pass rate, but failed execution, incomplete and unjudged runs do
  not establish a miss. An ungraded control is not a scored pass; verify any
  new findings against the frozen diff.
- Keep the evidence outside the change. Run the model-free
  [Validate, Test and Lint checks](../README.md#local-entry-point) before
  submitting.

</details>
