# Code review regression corpus

This public corpus is a **manual regression check** for `/review` and its upgrades.
It is separate from the `eval.vally.yaml` smoke test. Losing catches or adding
control findings warrants investigation. A higher score on known cases is
weak evidence of improvement. This runner reports results, not a merge verdict.
Set comparison thresholds only after collecting a baseline with this setup.

Only a quarterly fresh batch measures quality. Harvest 10 to 15 new bug cases
from merged PRs where `/review` had not run when the maintainer commented.
Do not look at `/review` output while selecting cases. Add about five fresh
clean PRs; a person reads any findings on those controls. Stage the batch in
a local copy of `cases.json` and score it once before anyone reads the misses.
Then add it to the public corpus. Label each case `fresh batch` or
`added for a rule`; the runner reports them separately.

One batch is a rough reading. With 10 to 15 bug cases run once, the catch
rate is uncertain by 20 percentage points or more. Look at the trend over
three or four batches.

The corpus never runs automatically. A person starts every paid run. CI runs
only model-free harness checks.

## Run locally

Use an unprivileged user on Linux, WSL, or macOS with the checkout and run directory on
the native filesystem for that environment. Use a full clone (no `--depth` or `--filter`), Git, and
Node.js 22 or later. No .NET SDK or build is needed.
The commands below start at the checkout root:

```bash
export VALLY_TOOLS="$PWD/eng/skill-evals/evaluation-tools"
npm ci --prefix "$VALLY_TOOLS"

runner=eng/skill-evals/code-review/run.mjs
scratch=$(mktemp -d "$HOME/code-review-eval.XXXXXXXX")
export COPILOT_CLI_PATH="$VALLY_TOOLS/node_modules/@github/copilot-$(node -p 'process.platform')-$(node -p 'process.arch')/copilot"
export COPILOT_SDK_DEFAULT_CONNECTION=stdio
"$COPILOT_CLI_PATH" --version
```

Provide Copilot authentication through the environment (`COPILOT_GITHUB_TOKEN`
or `GH_TOKEN`). Reviewer and judge sessions use isolated CLI homes; do not
copy account credentials into a run directory. The analysis instructions live
in [`caller-prompt.md`](caller-prompt.md). The runner reads only the model
setting, CLI pin, and per-trial timeout from the hosted `/review` workflow.
The offline executor does not enforce the hosted turn cap. Edits to the hosted
prompt do not change the offline prompt. Both use a
checkout pinned to the PR head and compare the pinned
merge base to that head. The eval loads the trusted review skill explicitly and
uses a read-only Git tool instead of unrestricted shell access. It does not
read PR descriptions or feedback, call subagents, or publish to GitHub.
The caller's `<existing-feedback>` block stays empty until re-review cases supply feedback.
Before the CLI starts, hosted `/review` restores `.github` and the root
`AGENTS.md` from the base snapshot or removes them if absent from the base.
The eval measures candidate guidance from the harness checkout's
committed `HEAD`, without changing the historical review diff.
Each reviewer session starts in a separate, Git-less directory with candidate
`.github`, `.agents`, `AGENTS.md` files, and linked Markdown guidance under
`docs/`, the repository root, and `src/`. The manifest in
`plan.json` records each staged file's SHA-256
and is part of the review profile hash. Uncommitted guidance is not measured.
The session checks its instruction sources before sending any prompt. A
repo-root `CLAUDE.md` in an archived PR can otherwise load even with config
discovery disabled. This is covered by a fixture; the current corpus does
not contain such a file. Other repository skills and agents are deliberately
not activated: the eval exposes only the review skill and does not allow
subagents or MCP servers.

Select up to 20 explicit case IDs to check the setup or score a fresh batch.
Each case gets one trial by default. Use `--runs N` (1 to 10) to repeat
explicit cases. Do not combine it with `--full`:

```bash
node "$runner" prepare "$scratch/sample" case-01 case-04
node "$runner" review "$scratch/sample"
node "$runner" collect "$scratch/sample"
node "$runner" judge "$scratch/sample"
node "$runner" score "$scratch/sample"
```

`prepare` does not use a model. It retrieves any missing pinned commits from
the public repository, checks the recorded merge bases, and creates a detached
worktree per case. The worktrees share a scratch Git object store. Preparation
keeps refs to all three pins per case and copies their snapshots into the
scratch store. The donor is not needed after preparation. `REVIEW_OBJECT_STORE`
can point to a trusted local Git directory or bare object store with the pins
already available. With a reduced cache, the runner uses the recorded merge
base rather than recomputing it from incomplete history. Preparation fails if
the pins are unavailable; do not substitute a newer PR head. Historical
`diffSha256` values record how Run A rendered its patches; this runner reads the
diff directly from the pinned commits instead of comparing their rendered bytes.
The pinned base tips are comparison inputs, not a claim that each was the
actual base tip at the time of the historical review.

`review` is the paid Vally stage. It uses each prepared Git checkout as a
source of frozen evidence, not as the review session's working directory.
The model receives the trusted skill and the committed caller prompt, not
the corpus manifest or rubrics. The Git tool can show the pinned diff, list
changed paths, and list directory entries or read and search tracked files at
the head, base tip, or merge base. Reads return source line numbers. Reads,
diffs, and literal searches accept `startLine` and `endLine` and report where
to resume a capped page. Searches include two context lines. An overly broad
search returns a capped page and asks for a narrower query or path.
For guidance, use `review_git` with `operation: "read"` and no revision. The
tool serves a manifest path from the candidate unless the PR changed it; then
it serves the frozen PR head. Use an explicit revision to read evidence from
that commit, including the merge base for deleted files. Hosted reads docs
and nested `AGENTS.md` from the PR head; the eval instead measures what guidance
would apply if the same PR were reviewed against the candidate today.
The executor checks the effective tool
allowlist, and the collector checks the native trace for successful skill
loading and no subagents. Treat archived code as evidence only; never execute it.

`collect` reads the saved Vally results and native traces without spending
credits. It writes one row per planned trial to `trials.json`, including
blocked, incomplete, malformed, missing, or invalid results. These count as
neither confirmed misses nor clean control results. A failed trial does not
erase the rest of the run. Collect even if `review` exits nonzero.
An inline finding must point to an added or context line in a RIGHT-side hunk
of the frozen diff. The hosted prompt forbids unchanged lines, but this eval
accepts right-side context lines. Collection treats invalid line anchors on changed paths
as summary-only. It drops inline findings on paths outside the diff before
judging. Both count toward `anchorErrors` on affected trials. Existing
summary-only findings do not count as anchor errors.

`judge` is paid only when findings need semantic matching. The version 1 judge
sees only one review's findings and the corresponding rubrics, not the
source or case ID. Only publishable entries in `newFindings` can count as
catches. Unresolved candidates do not count because `/review` never posts them.
The judge measures catches, not precision: it cannot tell whether
an unmatched finding is valid, wrong, or noise.
If a judge trial fails, rerun `judge` on the same directory to fill missing
receipts. If a review fails, prepare a new run for the affected case IDs.
Recorded reviewer and judge usage are reported separately. Missing usage
does not invalidate a review or receipt, but makes the cost total partial.
`score` is free. It uses `trials.json` and saved judge receipts to write
`summary.json`. It prints the number of completed and planned trials,
unfinished trial IDs and reasons, catches by case, and control finding text.
The summary also records status counts and anchor errors. Missing usable
judge receipts make `score` exit nonzero. Scoring does not need the checkouts.
`unmatchedByTrial` counts findings that match no rubric, including all findings
on clean controls. It omits unfinished and unjudged trials. Unmatched does not
mean wrong; compare added and lost findings against source manually.
`findingChurn` is an advisory `1 - mean(pairwise Jaccard similarity)` over
path-and-diff-hunk key sets for must-find cases with three complete trials.
It cannot distinguish findings on the same hunk or account for findings
without a usable hunk. This coarse estimate can overstate or understate
finding-level churn.
`guidanceTokens` estimates the review skill, automatic instruction text and
index, and explicit reads served from staged guidance separately using `o200k_base`.
It counts input text once per recorded delivery, not billed tokens or
repeated context across turns. Use it to compare the guidance budget.
Blocked, incomplete, malformed, missing, failed, and unjudged trials are
unfinished. They count as neither misses nor clean control results.
Collection, judging, and scoring
use the prepared review profile, so you can replay saved output after hosted
settings change. Use the harness revision that prepared the run.

## Run the full corpus

Use the full corpus before changing the skill, model, CLI, or review method.
It runs the 23 must-find cases three times each and the 11 controls once each.
Neither full nor explicit selection runs the two excluded cases. Use a disk
with room for the worktrees and the retained Git snapshots.

```bash
node "$runner" prepare "$scratch/full" --full
node "$runner" review "$scratch/full"
node "$runner" collect "$scratch/full"
node "$runner" judge "$scratch/full"
node "$runner" score "$scratch/full"
```

Use a full run as a baseline only if all 80 trials and required judgments
complete. Record the skill hash and prepared review profile for comparisons.
The quick tier and comparison thresholds will come from a new baseline.

Historical Run A caught 7 of 23 cases in all three trials, 6 in some trials,
and 10 in none. The 10 completed controls produced two findings. One control
was blocked. Run A used different inputs and is not a comparison baseline.

## Run known misses

`case-37`, `case-38`, `case-40`, and `case-41` are tuning cases with six
rubrics across four pinned PR revisions.
They are not a population estimate or part of the quarterly fresh batch.
`--full` excludes them. Select their IDs with `--runs 3` for 12 trials:

```bash
node "$runner" prepare "$scratch/known-miss" case-37 case-38 case-40 case-41 --runs 3
```

The separate `known-miss` group in
`summary.json` reports head catches (all rubrics matched in the same trial)
and each rubric's outcomes and counts: caught, missed, unfinished, or
unjudged. Run-wide status and usage totals still cover all selected trials.

Record a `fixCommit` only when verified. Only `case-38` lacks a verified
fix commit. A fix pin does not create a paired fix-state case; these trials
still review the original pinned heads.

## Tune from production misses

Each case pins one commit. Each trial reviews that commit in isolation,
even if the PR had multiple review rounds. When a fix commit is verified,
a follow-up will pair the must-find case with a case at that commit, where
the fixed issue must not be raised again.

1. Start with a bug a maintainer flagged that `/review` missed, or a comment a
   maintainer explicitly called wrong. Declined or resolved is not enough.
   The maintainer's statement is the ruling. An agent collects the quote
   and a person spot-checks it. Add one rule after two misses of the same
   kind on different PRs, or one explicitly wrong claim.
   When a `fresh batch` case leads to a rule, relabel it `added for a rule`;
   it no longer counts toward the fresh group. Known-miss tuning cases keep
   the `known-miss` label.
2. Admit a case only after verifying the maintainer's claim on the exact
   reviewed head and checking that it concerns changed code. Pin that head,
   the base tip and the merge base. For a must-find case in the full corpus,
   pin the fix commit in `fixCommit` and verify that it addresses the same
   mechanism and material effect. A known-miss tuning case may omit the
   pin if no fix is verified. Record the effect in the catch rubric.
   For a wrong claim, record it in `mustNotRaise` and verify from frozen
   source why it is wrong. The score reports a match as a forbidden finding. Other
   findings on that case count as control findings.
3. Check that the rule fixes its triggering cases and adds no new adjudicated
   control findings. Use `prepare <new-run-dir> <case-id>... --runs 3` to
   investigate a drop on the same pinned cases before calling it a regression.
4. Cap the skill at 15 rules. To test removing a rule, delete it and run its
   own cases again. If they still pass, keep it out.

## Before/after guidance experiments

These are separate from the `/review` corpus above. Each experiment reviews one
pinned PR diff twice, using the same prompt and model. The `before` arm reads
the historical Components instructions; `after` adds only the globalization
bullet from [#71161](https://github.com/dotnet/aspnetcore/pull/71161).

Use the locked Vally from the setup above. For each experiment, set
`REPLAY_REPO_63144` or `REPLAY_REPO_70629` to an absolute path to a disposable
full ASP.NET Core clone containing that spec's pinned head, merge base, and
base tip. Both commands use a model. The local backend is not a sandbox;
provide only a dedicated Copilot credential. Vally 0.19.0 creates its own
empty Copilot config home by default. Keep the host-config opt-out unset;
the fresh `COPILOT_HOME` below also avoids passing a personal profile.

```bash
vally="$VALLY_TOOLS/node_modules/.bin/vally"
unset EVALUATE_USE_HOST_COPILOT_HOME COPILOT_HOME_SETTINGS_JSON

COPILOT_HOME="$(mktemp -d)" "$vally" experiment run \
  eng/skill-evals/code-review/replay-63144.experiment.yaml --backend local \
  --param "ASPNETCORE_REPLAY_REPO=$REPLAY_REPO_63144" --output-dir "$scratch/63144"

COPILOT_HOME="$(mktemp -d)" "$vally" experiment run \
  eng/skill-evals/code-review/replay-70629.experiment.yaml --backend local \
  --param "ASPNETCORE_REPLAY_REPO=$REPLAY_REPO_70629" --output-dir "$scratch/70629"
```

Read both transcripts. Confirm the working-tree instructions were read and
that only the `after` read contained the new bullet. There are no automated
grades.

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
