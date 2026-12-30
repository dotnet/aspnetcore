# Blazor contributor guidance baseline

## One-time Copilot token setup

Paste into Copilot:

> Help me set up the `COPILOT_GITHUB_TOKEN` for the local Blazor guidance evaluation.
> Tell me how to create a fine-grained GitHub token with **Copilot Requests: Read** and set it in
> my terminal session. Don't ask me to paste it in chat, print it, or save it to the repo.
> Verify the pinned Vally and Copilot runtime versions without spending a model request.

## Step 1: Run the baseline

> Run the Blazor contributor guidance baseline against the current `origin/main` commit.
> Run each case once. Use the pinned tools and isolated worktrees.
> Report the commit, completed trials and passes by case, grader details, wall time,
> and any missing guidance reads in the native traces. Don't run any product build,
> restore, or browser test. Keep all run output out of Git.

The workflow cases cover cold-worktree bootstrap selection, selecting a permanent test layer
for `Virtualize`, cleaning up a sample without losing unrelated work, and looking up
the normal managed build and targeted unit-test commands.
The build lookup checks reads of `src/Components/AGENTS.md`. On revisions that lack a
unit-test invocation in that guide, use the real owning test project and the
[repo build and test guidance](../../../docs/BuildFromSource.md).

Two focused review cases adapt the positive historical cases cited in
[the Components guidance split](https://github.com/dotnet/aspnetcore/pull/71310):
prerendered fragment serialization ([#66528](https://github.com/dotnet/aspnetcore/pull/66528),
corpus `case-30`) and Server circuit removal retries
([#70060](https://github.com/dotnet/aspnetcore/pull/70060), corpus `case-37`).
The reduced packets keep the relevant changed lines and contracts fixed while the
guide comes from the selected revision. The three historical controls
([#68451](https://github.com/dotnet/aspnetcore/pull/68451),
[#68953](https://github.com/dotnet/aspnetcore/pull/68953), and
[#69702](https://github.com/dotnet/aspnetcore/pull/69702)) remain unscored in the
[review corpus](../code-review/README.md); they supply no required finding.

## Step 2: A/B test a behavioral Markdown PR

> Evaluate whether this behavioral Markdown change improves Blazor contributor guidance.
> Compare the exact before and after commits for the change, not an unrelated branch.
> Run the same case and grader on both commits, with three trials per arm and the same
> pinned runtime, model, and worker count. Compare the per-grader results and native
> `events.jsonl` reads, then give me a PR-ready summary with the exact commands,
> commit SHAs, trial counts, pass/fail results, and confounders. Don't change the guidance,
> run product builds or browsers, or publish anything.

For a behavioral `.md` PR that changes a build command, test-boundary rule, cleanup
step, or review invariant, include the before/after Vally commands, trial counts, and
pass/fail results in the PR description. Keep prerequisites and selected model fixed
across arms. Compare exact commits and disclose any other changes between them.
The regression bar is: **no case that passes on `main` fails in 2 of 3 trials**
on the candidate. Use a majority of three valid `main` trials to establish a pass.
Executor or grader errors do not count as failed trials; if either arm has fewer
than three valid trials, report that case as inconclusive, not a pass or regression.

For cold bootstrap, report `documented-bootstrap` separately: extra flags on the
later `dotnet build` do not count against it. The check measures selection of the
exact documented restore recipe, not whether other recipes work or a build succeeds.
For sample cleanup, both repro artifacts must be removed and both unrelated changes
must survive byte-for-byte. Use tool results or `skill.invoked` to corroborate doc or
skill discovery; do not infer an explicit read from a citation or missing trace.

## Step 3: Keep a permanent case selectively

> The A/B run found a reproducible guidance failure. Decide whether it is worth guarding
> long term. If it is, add the smallest deterministic case to the specialized Blazor
> guidance suite, prove that its grader accepts the intended behavior and rejects the
> original failure, run the suite checks, and open a draft PR with the evidence.
> Keep scratch output and credentials out of the PR, and don't add CI gating.

Commit a permanent case only for a reproducible failure worth guarding. Typos, link
fixes, and pure doc splits do not need a new case. Use an existing case to compare a
doc split when you want confidence that commands or rules are still discoverable.
This suite is opt-in and is not part of standard one-skill model runs or a CI gate.

## Agent and CI reference

Use the [skill-eval runner and locked toolchain](../README.md). The examples below
use Bash, a local source checkout containing both commit SHAs, and an absolute
scratch output path. On PowerShell, use the same runner arguments and remove the
runtime override with `Remove-Item Env:COPILOT_CLI_PATH -ErrorAction SilentlyContinue`.

```bash
# From the repository root, with COPILOT_GITHUB_TOKEN set in the terminal session.
npm ci --prefix eng/skill-evals/evaluation-tools
unset COPILOT_CLI_PATH
export COPILOT_SDK_DEFAULT_CONNECTION=stdio

pwsh -NoProfile -File eng/skill-evals/run.ps1 Validate
pwsh -NoProfile -File eng/skill-evals/run.ps1 Test
node --test eng/skill-evals/blazor-guidance/grade.test.cjs

# Baseline; set RESULTS to an absolute scratch directory outside the checkout.
SPEC=eng/skill-evals/blazor-guidance/contributor-regressions.vally.yaml
BASE=$(git rev-parse origin/main)
pwsh -NoProfile -File eng/skill-evals/run.ps1 Run -Eval "$SPEC" \
  -OutputDirectory "$RESULTS/baseline" --param "BLAZOR_EVAL_REF=$BASE" \
  --workers 1 --runs 1 --max-retries 0

# A/B; set BEFORE and AFTER to the exact commits. Optionally pass
# --tag case=<name> to select one scenario by its case tag in both arms.
for ARM in before after; do
  if [ "$ARM" = before ]; then REF=$BEFORE; else REF=$AFTER; fi
  pwsh -NoProfile -File eng/skill-evals/run.ps1 Run -Eval "$SPEC" \
    -OutputDirectory "$RESULTS/$ARM" --param "BLAZOR_EVAL_REF=$REF" \
    --workers 1 --runs 3 --max-retries 0
done
```

Use `--param "BLAZOR_EVAL_REPO=/absolute/path/to/source"` for another source checkout.
Run the same trusted spec and fixtures for both arms. The runner writes `results.jsonl`
and per-trial native `events.jsonl` under each timestamped run directory.
