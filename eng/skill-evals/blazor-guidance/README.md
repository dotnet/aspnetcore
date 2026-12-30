# Blazor contributor guidance evals

Opt-in Vally regression suite for Blazor contributor guidance
(`src/Components/AGENTS.md` and `docs/BlazorComponentsGuidance.md`).
It is not a CI gate. Run it manually when changing behavioral guidance.

## One-time setup

Paste into Copilot:

> Help me set up `COPILOT_GITHUB_TOKEN` (`Copilot Requests: Read`) in my shell
> for `eng/skill-evals/blazor-guidance`, without printing or committing the token,
> and verify the pinned Vally toolchain.

## Step 1: Run the baseline

Paste into Copilot:

> Run the `eng/skill-evals/blazor-guidance` baseline once against `origin/main`
> and report per-case pass/fail results, wall time, and any missed guidance reads.

Covers four workflow checks (cold-worktree bootstrap, `Virtualize` test-layer choice,
sample cleanup with unrelated edits preserved, managed build and unit-test lookup)
and two Blazor review regressions
([#66528](https://github.com/dotnet/aspnetcore/pull/66528) and
[#70060](https://github.com/dotnet/aspnetcore/pull/70060)).

## Step 2: A/B test a behavioral Markdown PR

Paste into Copilot:

> A/B test my Blazor guidance change with `eng/skill-evals/blazor-guidance` across
> the exact before and after commits (3 trials per arm) and give me a PR-ready summary.

**Regression bar:** No case that passes on `main` (at least 2 of 3 valid trials) may
fail in 2 or more of 3 valid trials on the candidate. Executor or grader errors do not
count as failed trials; fewer than 3 valid trials in either arm is inconclusive.

## Step 3: Add a permanent case selectively

Paste into Copilot:

> Turn this reproducible Blazor guidance failure into the smallest deterministic case
> in `eng/skill-evals/blazor-guidance`, verify the grader passes the fix and rejects
> the failure, run the suite checks, and open a draft PR.

Add a permanent case only for a reproducible failure worth guarding long term.
Typos, link fixes, and pure doc splits do not need a new case.

## Agent and CI reference

See [eng/skill-evals/README.md](../README.md) for the locked Vally toolchain and
runner behavior. Keep run outputs in a scratch directory outside Git, run the same
spec and model on both arms, verify guidance reads in `events.jsonl`, and do not
run product builds, restores, or browser tests. On PowerShell, clear any CLI override
with `Remove-Item Env:COPILOT_CLI_PATH -ErrorAction SilentlyContinue`.

```bash
# From the repository root, with COPILOT_GITHUB_TOKEN set in the terminal session.
npm ci --prefix eng/skill-evals/evaluation-tools
unset COPILOT_CLI_PATH
export COPILOT_SDK_DEFAULT_CONNECTION=stdio

pwsh -NoProfile -File eng/skill-evals/run.ps1 Validate
pwsh -NoProfile -File eng/skill-evals/run.ps1 Test
node --test eng/skill-evals/blazor-guidance/grade.test.cjs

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
