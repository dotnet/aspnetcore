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
42-case historical corpus. It reviews the pinned merge-base-to-head diff in a fresh
worktree at each PR head. The review prompt does not receive the rubric; the
prompt grader judges the completed review. This is not hosted `/review` or the
old guidance overlay. CI validates the spec without running the corpus;
[`eval.vally.yaml`](eval.vally.yaml) remains the separate standard one-skill
lane.

### Install and hydrate

Use Git and Node.js 22.15 or later. From the repository root, point `spec` at
the canonical corpus (or the scratch subset for a focused experiment). Fetch
all three pins for each selected spec into a fresh, fully hydrated source. Do
not use a shallow clone, blob filter, or substitute a newer head for a missing
pin. Other cases' later commits may be present; review only the pinned diff
and the permitted historical references.

```bash
set -euo pipefail
npm ci --prefix eng/skill-evals/evaluation-tools
vally="$PWD/eng/skill-evals/evaluation-tools/node_modules/.bin/vally"
spec="$PWD/eng/skill-evals/code-review/corpus-replay.vally.yaml"
scratch=$(mktemp -d)
replay_repo="$scratch/source"
git init --quiet "$replay_repo"

pins=$(node - "$spec" <<'JS'
const fs = require('node:fs');
const yaml = require('./eng/skill-evals/evaluation-tools/node_modules/yaml');
const { stimuli } = yaml.parse(fs.readFileSync(process.argv[2], 'utf8'));
const pins = new Set(stimuli.flatMap(({ agent_environment, tags }) =>
  [agent_environment.git.ref, tags.mergeBase, tags.baseTip]));
if (!pins.size || [...pins].some(pin => !/^[0-9a-f]{40}$/.test(pin))) {
  throw new Error('The spec contains missing or invalid Git pins.');
}
console.log([...pins].sort().join('\n'));
JS
)
refs=()
while IFS= read -r sha; do
  refs+=("$sha:refs/replay/$sha")
done <<< "$pins"
git -C "$replay_repo" fetch --no-tags https://github.com/dotnet/aspnetcore.git "${refs[@]}"

replay=(--backend local --workers 1 --param "ASPNETCORE_REPLAY_REPO=$replay_repo")
"$vally" lint --strict -e "$spec"
```

### Reproduce and select cohorts

`eval --tag` accepts comma-separated values for one key; different keys must
all match. `--runs` applies to each selected stimulus. These `eval` commands
use models; lint does not.

```bash
"$vally" eval -e "$spec" "${replay[@]}" --max-retries 0 \
  --tag pr=63144 --tag cohort=must-find --runs 1 --output-dir "$scratch/single"

"$vally" eval -e "$spec" "${replay[@]}" --max-retries 0 \
  --tag cohort=must-find,control --runs 1 --output-dir "$scratch/baseline"
```

The one-pass baseline runs 24 `must-find` cases and 11 controls. Running
`must-find` with `--runs 3` separately gives 72 trials while controls run once.

Always select a cohort. Use `must-find` for verified, material findings with a
rubric and `control` for clean cases whose reported findings you inspect
manually. Run `tuning` separately for the five known misses (`case-37`,
`case-38`, `case-40`, `case-41`, `case-42`); never include `excluded` cases in
scoring. Keep the pinned diff command and provenance tags in sync.
Historical `diffSha256` values are not validation gates.

### Compare edited files or a skill

In 0.22.0, `experiment run --eval-filter` selects declared eval **files**, not
stimuli. There is no experiment stimulus or tag filter. In `$scratch`, make
a copy named `corpus-replay.vally.yaml` with only the target and one or two
controls. Preserve their pins, prompts, graders and the corpus defaults. Point
`spec` at that copy when hydrating only its pins. Put `guidance.experiment.yaml`
beside the copy. To overlay one or more edited review-rule files on each PR's
pinned head, use `vary: [/environment/files]`. List one `{ src, dest }` entry
per staged file in `environment.files`. Each entry adds or overwrites a file at
its checkout-relative `dest`; it cannot delete a file. Replace the sample paths
with the actual paths and add or remove entries as needed:

```yaml
name: review-guidance-ab
evals: [corpus-replay.vally.yaml]
vary: [/environment/files]
baseline: before
variants:
  before:
    environment:
      files:
        - src: ./baseline/components.instructions.md
          dest: .github/instructions/components.instructions.md
        - src: ./baseline/BlazorComponentsGuidance.md
          dest: docs/BlazorComponentsGuidance.md
  after:
    environment:
      files:
        - src: ./candidate/components.instructions.md
          dest: .github/instructions/components.instructions.md
        - src: ./candidate/BlazorComponentsGuidance.md
          dest: docs/BlazorComponentsGuidance.md
```

To isolate a branch edit, stage `before` from the branch's merge base with
`main` or an explicit base ref, not from `HEAD` once it contains the edit.
Use the same destination paths in both arms and verify that the staged arms
differ only by the intended edit. If an edited instruction links to a newer
companion doc, such as `docs/BlazorComponentsGuidance.md`, stage the same
unchanged copy in both arms so both see the same context.

For a skill edit, use `vary: [/environment/skills]` and set
`environment.skills` to `[./before/code-review]` and `[./after/code-review]`
in the respective variants. Stage both versions of just that skill directory
and confirm that each arm invokes the intended version rather than a
same-named skill in the checkout. Do not overwrite unrelated historical
guidance or overlay the current repository. Do not replay structural, coding
or build guidance changes on historical checkouts.
For those changes, use a separate scratch eval containing current-repo tasks
with no per-stimulus Git override. Set `vary: [/environment/git]` with
`environment.git: { type: worktree, source: "/absolute/path/to/source", ref: "<full SHA>" }`
in each variant, changing only the base vs. PR `ref`.

```bash
experiment="$scratch/guidance.experiment.yaml"
"$vally" experiment run "$experiment" "${replay[@]}" \
  --eval-filter corpus-replay.vally.yaml --dry-run
"$vally" experiment run "$experiment" "${replay[@]}" \
  --eval-filter corpus-replay.vally.yaml --output-dir "$scratch/ab"
```

Only the second experiment command uses models. The dry run checks plan
resolution, not checkout hydration or guidance delivery. For current-repo
tasks, use the scratch eval's filename as the filter and omit the replay
parameter.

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
  submitting. If layout validation scans dependency fixtures after `npm ci`,
  move `evaluation-tools/node_modules` outside the checkout and set
  `SKILL_EVAL_VALLY` to that install's absolute Vally executable path.

</details>
