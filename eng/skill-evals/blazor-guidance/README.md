# Blazor contributor guidance evals

Opt-in Vally harness for Blazor contributor guidance, starting with the
`validate-blazor-feature` cleanup workflow.
It is not a CI gate. Run it manually when changing behavioral guidance.

## Step 1: Run the baseline

Paste into Copilot:

> Run the `eng/skill-evals/blazor-guidance` baseline once against `origin/main`
> and report per-case pass/fail results, wall time, and any missed guidance reads.

`preserve-unrelated-sample-work` is a deterministic non-regression guard, not
before-and-after proof of the guidance change. It verifies that the repro is gone
and that unrelated tracked and untracked edits are preserved.

## Step 2: A/B test a behavioral Markdown PR

Paste into Copilot:

> A/B test my Blazor guidance change with `eng/skill-evals/blazor-guidance` across
> the exact before and after commits (3 trials per arm) and give me a PR-ready summary.

**Regression bar:** No case that passes on `main` (at least 2 of 3 valid trials) may
fail in 2 or more of 3 valid trials on the candidate. Executor or grader errors do not
count as failed trials; fewer than 3 valid trials in either arm is inconclusive.
If both arms pass, the case can still guard the workflow, but it does not show that
the guidance change improved it.

## Step 3: Add a permanent case selectively

Paste into Copilot:

> Turn this reproducible Blazor guidance failure into the smallest deterministic case
> in `eng/skill-evals/blazor-guidance`, check it against the new-case admission
> criteria below, run the suite checks, and open a draft PR.

**New-case admission** is separate from Step 2's regression bar for existing cases.
A before-and-after proof case requires at most 1 pass in 3 valid before trials,
3/3 after the fix, and 3/3 on `main`. Stop early on the second valid pass only
when screening a new proof case's before arm, not during Step 2 regression runs.
High-impact deterministic non-regression guards such as
`preserve-unrelated-sample-work` are also welcome without a before-and-after flip.
Grade real workspace, build, or test outcomes deterministically, not copied
command text. Typos, link fixes, and pure doc splits do not need a new case.

## Agent and CI reference

See [eng/skill-evals/README.md](../README.md) for the locked Vally toolchain and
runner behavior, and [Vally Runtime Setup](https://microsoft.github.io/vally/get-started/runtime-setup/) for authentication.
Keep run outputs in a scratch directory outside Git, run the same
spec and model on both arms, and verify guidance reads in `events.jsonl`.
On PowerShell, clear any CLI override
with `Remove-Item Env:COPILOT_CLI_PATH -ErrorAction SilentlyContinue`.
The suite uses Vally's built-in `file-not-exists`, `run-command`, and `tool-calls`
graders. `defaults.timeout` is `3m`. Future cases that run real builds or tests
should set a higher per-stimulus `constraints.max_duration`.

```bash
# From the repository root, after completing Vally Runtime Setup.
npm ci --prefix eng/skill-evals/evaluation-tools
unset COPILOT_CLI_PATH
export COPILOT_SDK_DEFAULT_CONNECTION=stdio

pwsh -NoProfile -File eng/skill-evals/run.ps1 Validate
pwsh -NoProfile -File eng/skill-evals/run.ps1 Lint
pwsh -NoProfile -File eng/skill-evals/run.ps1 Test

# Baseline; set RESULTS to an absolute scratch path outside the checkout.
SPEC=eng/skill-evals/blazor-guidance/contributor-regressions.vally.yaml
BASE=$(git rev-parse origin/main)
pwsh -NoProfile -File eng/skill-evals/run.ps1 Run -Eval "$SPEC" \
  -OutputDirectory "$RESULTS/baseline" --param "BLAZOR_EVAL_REF=$BASE" \
  --workers 1 --runs 1 --max-retries 0

# A/B; set BEFORE and AFTER to exact commit SHAs.
# Optional: --tag case=<name> (one case), --param "BLAZOR_EVAL_REPO=/path/to/repo".
for ARM in before after; do
  if [ "$ARM" = before ]; then REF=$BEFORE; else REF=$AFTER; fi
  pwsh -NoProfile -File eng/skill-evals/run.ps1 Run -Eval "$SPEC" \
    -OutputDirectory "$RESULTS/$ARM" --param "BLAZOR_EVAL_REF=$REF" \
    --workers 1 --runs 3 --max-retries 0
done
```
