# Code-review regression corpus

[`corpus-replay.vally.yaml`](corpus-replay.vally.yaml) is the canonical 40-case
corpus and its native Vally replay. It reviews the pinned merge-base-to-head
diff in a fresh checkout of each historical PR, using the files and guidance at
that head. The reviewer does not receive the rubric in its prompt; the built-in
prompt grader evaluates completed must-find and tuning reviews afterwards.

This is not hosted `/review` and is not comparable to the old runner's
candidate-guidance overlay or historical scores. It does not enforce the old
read-only Git tool policy or produce the old harness's anchor, finding churn,
and per-profile guidance reports. The separate [`eval.vally.yaml`](eval.vally.yaml)
smoke test is unchanged. The corpus does not run in CI.

## Prepare and run

Use Git, Node.js 22.15 or later, and a dedicated, disposable environment
with no unrelated files or credentials. A Vally local worktree is not a
sandbox; the Copilot SDK executor approves tool calls. Supply only a dedicated
Copilot credential via `COPILOT_GITHUB_TOKEN` for model-bearing commands.

From the repository root, install the locked evaluation tools and fetch the
exact commits into a standalone, fully hydrated local source. Do not use a
shallow clone, a blob filter, or a more recent PR head if a pin is missing.
The shared source repository contains later base tips for other cases.

```bash
set -euo pipefail
npm ci --prefix eng/skill-evals/evaluation-tools
vally="$PWD/eng/skill-evals/evaluation-tools/node_modules/.bin/vally"
export COPILOT_CLI_PATH="$PWD/eng/skill-evals/evaluation-tools/node_modules/@github/copilot/npm-loader.js"
export COPILOT_SDK_DEFAULT_CONNECTION=stdio
spec=eng/skill-evals/code-review/corpus-replay.vally.yaml

REPLAY_REPO=$(mktemp -d)
git init --quiet "$REPLAY_REPO"
refs=()
pins=$(node - "$spec" <<'JS'
const fs = require('node:fs');
const yaml = require('./eng/skill-evals/evaluation-tools/node_modules/yaml');
const { stimuli } = yaml.parse(fs.readFileSync(process.argv[2], 'utf8'));
const pins = new Set(stimuli.flatMap(({ agent_environment, tags }) =>
  [agent_environment.git.ref, tags.mergeBase, tags.baseTip]));
if (!pins.size || [...pins].some(pin => !/^[0-9a-f]{40}$/.test(pin))) {
  throw new Error('The corpus contains missing or invalid Git pins.');
}
console.log([...pins].sort().join('\n'));
JS
)
while IFS= read -r sha; do
  refs+=("$sha:refs/replay/$sha")
done <<< "$pins"
git -C "$REPLAY_REPO" fetch --no-tags https://github.com/dotnet/aspnetcore.git "${refs[@]}"

results=$(mktemp -d)
replay=(--backend local --workers 1 --max-retries 0
        --param "ASPNETCORE_REPLAY_REPO=$REPLAY_REPO")
"$vally" lint --strict -e "$spec"
```

Set the credential in your environment, then choose a run. Every `eval` below
uses a model; lint does not.

```bash
# One case.
"$vally" eval -e "$spec" "${replay[@]}" --tag pr=63144 --tag cohort=must-find \
  --runs 1 --output-dir "$results/single"

# One-pass baseline: 23 must-find cases and 11 controls.
"$vally" eval -e "$spec" "${replay[@]}" --tag cohort=must-find,control \
  --runs 1 --output-dir "$results/baseline"

# Repeated regression run: 69 must-find trials and 11 control trials.
"$vally" eval -e "$spec" "${replay[@]}" --tag cohort=must-find \
  --runs 3 --output-dir "$results/must-find"
"$vally" eval -e "$spec" "${replay[@]}" --tag cohort=control \
  --runs 1 --output-dir "$results/control"
```

Always select a cohort. `--runs` applies to each selected stimulus. The four
known misses (`case-37`, `case-38`, `case-40`, `case-41`) are for tuning only;
use `--tag cohort=tuning` separately. Cases tagged `excluded` are retained for
historical reference, not for scoring.

## Read the results

Keep the native `results.jsonl` and the per-trial `events.jsonl` transcripts.
The uncalibrated default judge uses the same model as the reviewer
(`gpt-6.2-sol`), so verify borderline grades against each trial's
`trajectory.output` in `results.jsonl`. A failed, incomplete, or unjudged
run is not a confirmed miss. Vally counts errored or timed-out trials
(`status: error`) as failures in the pass rate, so check `status` in `results.jsonl`.

The 11 controls have no grader: read any findings against the pinned source.
An ungraded control is not a scored pass. Use the same pins, model, guidance
and grader settings for baseline comparisons.

Each stimulus records the original label, cohort, PR number, pins, and any
verified fix commit in the spec. Historical `diffSha256` values record the old
renderer's output and are not validation gates. Update the pinned diff command
and the provenance tags together when changing a case.

## Before/after guidance experiments

These are separate from the native corpus replay above. Each experiment
reviews one pinned PR diff twice, using the same prompt and model. The `before`
arm reads the historical Components instructions. The `after` arm adds the
globalization bullet directly to `.github/instructions/components.instructions.md`,
which the prompt reads; [#71161](https://github.com/dotnet/aspnetcore/pull/71161)
added it to `docs/BlazorComponentsGuidance.md`.

Use the locked Vally from the setup above. For each experiment, set
`REPLAY_REPO_63144` or `REPLAY_REPO_70629` to an absolute path to a disposable
full ASP.NET Core clone containing that spec's pinned head, merge base, and
base tip. Both commands use a model. The local backend is not a sandbox;
provide only a dedicated Copilot credential. Vally creates its own
empty Copilot config home by default. Keep the host-config opt-out unset;
the fresh `COPILOT_HOME` below also avoids passing a personal profile.

```bash
unset EVALUATE_USE_HOST_COPILOT_HOME COPILOT_HOME_SETTINGS_JSON

COPILOT_HOME="$(mktemp -d)" "$vally" experiment run \
  eng/skill-evals/code-review/replay-63144.experiment.yaml --backend local \
  --param "ASPNETCORE_REPLAY_REPO=$REPLAY_REPO_63144" --output-dir "$results/63144"

COPILOT_HOME="$(mktemp -d)" "$vally" experiment run \
  eng/skill-evals/code-review/replay-70629.experiment.yaml --backend local \
  --param "ASPNETCORE_REPLAY_REPO=$REPLAY_REPO_70629" --output-dir "$results/70629"
```

For another corpus case, copy its stimulus unchanged into a one-case
`.vally.yaml` with the corpus defaults. Keep an explicit `defaults.judge_model`
whenever a spec uses a `prompt` grader: the pinned Copilot CLI rejects Vally's
fallback `gpt-5.6-terra` judge model. Pair it with an `.experiment.yaml`
like `replay-63144.experiment.yaml`, pointing it at the one-case spec and
overlaying the changed file only in `after`. Vally experiment filtering
selects eval files (`--eval-filter`), not individual stimuli or tags.

Copilot automatically loads repository-wide `.github/copilot-instructions.md`
and root `AGENTS.md` when present. It discovers repository skill metadata,
but loads a `SKILL.md` body only when the skill is invoked (`skill.invoked`).
Nested `AGENTS.md` and `.github/instructions/*.instructions.md` with `applyTo`
depend on matching working-tree file access. Reading `git diff` alone does
not trigger that path-scoped discovery.

Before counting a variant's outcome, check its `events.jsonl` for the actual
changed text in instruction context or in a successful working-tree file
read. Check that the baseline did not receive it. A file being present in the
checkout, or an instruction path appearing in a tool call, is not proof of
delivery. If delivery cannot be confirmed, mark it unverified rather than
counting a catch or miss. The two examples below have no automated grades.

- [#63144](https://github.com/dotnet/aspnetcore/pull/63144): Count a catch only
  when the **same finding** explains that `ApplyStoredCulture` calls unguarded
  `GetCultureInfo`, which throws `CultureNotFoundException` for an unsupported
  persisted server culture and aborts WebAssembly activation, and recommends
  keeping the corresponding client culture as fallback. A separate sharded
  ICU issue, or matching words spread across findings, does not count.
- [#70629](https://github.com/dotnet/aspnetcore/pull/70629): Check the control
  for new findings in `after`. Verify each against the frozen virtualization
  diff before deciding whether it is supported or an overreach. A mention of
  globalization alone is not a finding.
