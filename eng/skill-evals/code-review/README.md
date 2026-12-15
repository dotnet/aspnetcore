# Code-review regression corpus

[`corpus-replay.vally.yaml`](corpus-replay.vally.yaml) is a manual native Vally
replay of [`cases.json`](cases.json). It reviews the pinned merge-base-to-head
diff in a fresh checkout of each historical PR, using the files and guidance at
that head. The reviewer does not receive the rubric in its prompt; the built-in
prompt grader evaluates completed must-find and tuning reviews afterwards.

This is not hosted `/review` and is not comparable to the old runner's
candidate-guidance overlay or historical scores. It does not enforce the old
read-only Git tool policy or produce the old harness's anchor, finding churn,
and per-profile guidance reports. The separate [`eval.vally.yaml`](eval.vally.yaml)
smoke test is unchanged. The corpus does not run in CI.

## Prepare and run

Use Git, jq, Node.js 22.15 or later, and a dedicated, disposable environment
with no unrelated files or credentials. A Vally local worktree is not a
sandbox; the Copilot SDK executor approves tool calls. Supply only a dedicated
Copilot credential via `COPILOT_GITHUB_TOKEN` for model-bearing commands.

From the repository root, install the locked evaluation tools and fetch the
exact commits into a standalone, fully hydrated local source. Do not use a
shallow clone, a blob filter, or a more recent PR head if a pin is missing.

```bash
set -euo pipefail
npm ci --prefix eng/skill-evals/evaluation-tools
vally="$PWD/eng/skill-evals/evaluation-tools/node_modules/.bin/vally"
spec=eng/skill-evals/code-review/corpus-replay.vally.yaml

REPLAY_REPO=$(mktemp -d)
git init --quiet "$REPLAY_REPO"
refs=()
while IFS= read -r sha; do
  refs+=("$sha:refs/replay/$sha")
done < <(jq -r '.[] | .head, .mergeBase, .baseTip' \
  eng/skill-evals/code-review/cases.json | sort -u)
test "${#refs[@]}" -gt 0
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

Always select a cohort. Vally 0.19 applies `--runs` per invocation. The four
known misses (`case-37`, `case-38`, `case-40`, `case-41`) are for tuning only;
use `--tag cohort=tuning` separately. Cases tagged `excluded` are retained for
correspondence with `cases.json`, not for scoring.

## Read the results

Keep the native `results.jsonl` and the per-trial `events.jsonl` transcripts.
Check the grader's justification against the rubric and the actual final
findings. A failed, incomplete, or unjudged run is not a confirmed miss.
The 11 controls have no grader: read any findings against the pinned source
and applicable `mustNotRaise` notes in `cases.json`. An ungraded control is
not a scored pass. Use the same pins, model, guidance and grader settings
for baseline comparisons.

The migration canary checked one case from each of the must-find, control and
tuning cohorts. Both reviewers found the exact rubric targets. Vally's default
judge effort timed out; grading the saved reviews at low effort agreed with
manual inspection. The control reported extra allocations and sorting before
warm cache hits, supported by source but with no measured throughput impact.
This is a wiring check, not a quality estimate.

The first one-pass baseline completed all 34 reviewer sessions. The native
judge recorded 10 catches and 12 misses; one must-find case (`case-08`)
remained ungraded after a judge timeout. Two other judge timeouts were
recovered from saved trajectories without repeating the reviews. Of the 11
controls, two reported source-supported findings and one reported no finding
but noted that it could not complete its historical hosted-review procedure.
Treat these results as a baseline for this replay configuration only.

## Before/after guidance experiments

The specs and fixtures for [#63144](https://github.com/dotnet/aspnetcore/pull/63144)
and [#70629](https://github.com/dotnet/aspnetcore/pull/70629) are separate from
the corpus. Each native experiment keeps the review inputs fixed and applies
one guidance fixture in the `after` variant. Fetch the three pins in the
selected replay spec into the same disposable source before running it:

```bash
"$vally" experiment run eng/skill-evals/code-review/replay-63144.experiment.yaml \
  --backend local --param "ASPNETCORE_REPLAY_REPO=$REPLAY_REPO" \
  --output-dir "$results/guidance"
```

Read both transcripts to confirm the reviewer read the working-tree guidance.
Static grades are screening signals, not substitutes for checking the exact
mechanism or adjudicating a new finding. `vally compare "$RUN_DIR"` is an
optional additional model-judged comparison.

`cases.json` is the canonical corpus: keep pins, rubrics, exclusions, known
misses, control notes, and verified fix commits there. Historical diff hashes
record the old renderer's output and are not validation gates. Update the
native projection when the canonical cases change.
