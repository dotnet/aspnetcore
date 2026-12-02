# Code review regression corpus

This public corpus is a **manual regression check** for `/review` and its upgrades.
It is separate from the `eval.vally.yaml` smoke test. Losing catches or adding
control findings warrants investigation. A higher score on known cases is
weak evidence of improvement. Use the quick check as proposed practice, not
as a merge requirement. Watch production `/review` for a sharp drop.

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

Use an unprivileged user on Linux or WSL with the checkout and run directory on
the Linux filesystem. Use a full clone (no `--depth` or `--filter`), Git, and
Node.js 22 or later. No .NET SDK or build is needed.
The commands below start at the checkout root:

```bash
export VALLY_TOOLS="$PWD/eng/skill-evals/evaluation-tools"
npm ci --prefix "$VALLY_TOOLS"

runner=eng/skill-evals/code-review/run.mjs
scratch=$(mktemp -d "$HOME/code-review-eval.XXXXXXXX")
export COPILOT_CLI_PATH="$VALLY_TOOLS/node_modules/@github/copilot-linux-$(node -p 'process.arch')/copilot"
export COPILOT_SDK_DEFAULT_CONNECTION=stdio
"$COPILOT_CLI_PATH" --version
```

Provide Copilot authentication through the environment (`COPILOT_GITHUB_TOKEN`
or `GH_TOKEN`). Reviewer and judge sessions use isolated CLI homes; do not
copy account credentials into a run directory. The runner takes its analysis
instructions, model, CLI pin, and per-trial timeout from the hosted `/review`
workflow. The offline executor does not enforce the hosted turn cap and
rejects changes to that setting until the difference is reviewed. Both use a
checkout pinned to the PR head and compare the pinned
merge base to that head. The eval loads the trusted review skill explicitly and
uses a read-only Git tool instead of unrestricted shell access. It does not
read PR descriptions or feedback, call subagents, or publish to GitHub.
Before the CLI starts, hosted `/review` restores `.github` and the root
`AGENTS.md` from the base snapshot or removes them if absent from the base.
The eval does not stage that snapshot: it disables automatic custom
instructions and reads case-specific instructions explicitly from the frozen
Git revisions. It measures `SKILL.md` under the current caller prompt, not
the effect of loaded repository guidance (`copilot-instructions.md`,
`AGENTS.md`, or other skills).

Select explicit case IDs to check the setup or score a fresh batch. Each
selected case gets one trial:

```bash
node "$runner" prepare "$scratch/sample" case-01 case-04
node "$runner" review "$scratch/sample"
node "$runner" collect "$scratch/sample"
node "$runner" judge "$scratch/sample"
node "$runner" score "$scratch/sample"
```

`prepare` does not use a model. It retrieves any missing pinned commits from
the public repository, checks the recorded merge bases, and creates a detached
worktree per case. The worktrees share a scratch Git object store backed by
the original clone, which must stay available for the run. `REVIEW_OBJECT_STORE`
can point to a trusted local Git directory or bare object store with the pins
already available. With a reduced cache, the runner uses the recorded merge
base rather than recomputing it from incomplete history. Preparation fails if
the pins are unavailable; do not substitute a newer PR head. Historical
`diffSha256` values record how Run A rendered its patches; this runner reads the
diff directly from the pinned commits instead of comparing their rendered bytes.
The pinned base tips are comparison inputs, not a claim that each was the
actual base tip at the time of the historical review.

`review` is the paid Vally stage. It runs against each prepared checkout in
place. The model receives the trusted skill and the adapted hosted prompt, not
the corpus manifest or rubrics. The Git tool can show the pinned diff, list
changed paths, and list directory entries or read and search tracked files at
the head, base tip, or merge base. Reads return source line numbers. Reads,
diffs, and literal searches accept `startLine` and `endLine` and report where
to resume a capped page. Searches include two context lines. An overly broad
search returns a capped page and asks for a narrower query or path.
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
If the native and Vally reviewer usage amounts differ, collection records a
warning and keeps the Vally amount.

`judge` is paid only when findings need semantic matching. The version 1 judge
sees only one review's findings and the corresponding rubrics, not the
source or case ID. Only publishable entries in `newFindings` can count as
catches. Unresolved candidates do not count because `/review` never posts them.
The judge measures catches, not precision: it cannot tell whether
an unmatched finding is valid, wrong, or noise.
If a judge trial fails, rerun `judge` on the run directory to retry only
trials with missing receipts, including any collected quick retries.
Missing usage records do not discard judge matches. The total judge usage
is reported as not recorded.
`score` is free. It uses `trials.json` and saved judge receipts to write
`summary.json` and print new control finding text. The summary includes the
anchor error count for each case and for the run, final status counts across
the planned trials, and the total malformed attempts, including retries.
The separate `malformedGate` counts final trial outcomes. It fails at two
malformed trials out of 18 for quick, after any retries, or four out of 80
for full. It reports an advisory verdict and does not change the exit status.
Even below this limit, the quick check still requires every trial to complete.
Scoring does not need the checkouts.
Blocked, incomplete, malformed, missing, failed, and unjudged trials are
unfinished. They count as neither misses nor clean control results.
Collection, judging, and scoring
use the prepared review profile, so you can replay saved output after the
hosted workflow changes. Keep the same corpus and baseline. Use a new
directory only for a new paid review.

## When to run each tier

Historical runs used about 26 credits per review. That suggests about 470
credits for the quick tier and 2,100 for the full tier, but checkout-based
review costs have not been measured.

**Quick:** Use for a rule edit or CLI bump. Run the seven always-caught cases
from [`baseline.json`](baseline.json) and all 11 controls, one trial each.
The suggested threshold is at least six catches, no forbidden claim, and no more than one
ordinary finding above Run A on controls that completed in both runs. With
all comparable controls complete, that limit is three. After collection,
`retry` makes one new attempt for each review with status `blocked`,
`incomplete`, `malformed`, `missing`, or `error`. It spends credits and
judges the replacement when needed.
A missing judge receipt does not trigger a new review. The summary reports
how many trials had a retry and how many completed on retry. The quick check remains unmet unless all
planned trials are complete. Run A was blocked on `case-05`, so the runner
reports it separately and excludes it from both compared totals. The rule
shipping bar is stricter: no new control findings. Read any unpaired control
findings before shipping; compare them to the frozen source.
Run A used CLI 1.0.80 and code-only inputs. It is a historical reference, not
a baseline for comparing changes to the current checkout-based reviewer. The
quick check is advisory and does not set the score command's exit status.

```bash
node "$runner" prepare "$scratch/quick" --quick
node "$runner" review "$scratch/quick"
node "$runner" collect "$scratch/quick"
node "$runner" judge "$scratch/quick"
node "$runner" retry "$scratch/quick"
node "$runner" score "$scratch/quick"
```

Collect even if `review` exits nonzero. Rerun `judge` for missing judge
receipts, not `retry`. A failed or interrupted review retry stays unfinished
and is not retried again.

**Full:** Use for a model or review-method change and once a quarter with the
fresh batch. Skip the quarterly full run if the skill, model, CLI and review
method are unchanged since the last full run; still run the fresh batch.
Run the 23 scored cases three times each and the 11 controls once each.
The two cases marked `excluded` stay in the corpus for the record; neither
tier nor a direct case selection runs them. Use a disk with room for the
worktrees, not a RAM-backed `/tmp`.

```bash
node "$runner" prepare "$scratch/full" --full
node "$runner" review "$scratch/full"
node "$runner" collect "$scratch/full"
node "$runner" judge "$scratch/full"
node "$runner" score "$scratch/full"
```

For full runs, `score` prints an advisory completeness verdict and per-status
counts before the malformed-trial check. The same results are in
`summary.json` as `fullCompleteness` and `trialStatuses`. Use the run as a
baseline only if all planned trials are complete, including required judgments.
Meeting the malformed-trial limit does not make an incomplete run usable.
The verdict does not change the exit status. Missing usable judge receipts
still make `score` exit nonzero.

A previously always-caught case is lost if it is caught in one or zero of
three trials. One or two cases lower is noise on its own. Replay only the
dropped case (`prepare <new-run-dir> --replay <case-id>`) before calling it a
regression. Record the skill hash, reviewer settings, and CLI pin for upgrade
comparisons.

## Tune from production misses

Each case pins one commit. Each trial reviews that commit in isolation,
even if the PR had multiple review rounds. A follow-up will pair must-find
cases with cases at their fix commits, where the fixed issue must not be
raised again.

1. Start with a bug a maintainer flagged that `/review` missed, or a comment a
   maintainer explicitly called wrong. Declined or resolved is not enough.
   The maintainer's statement is the ruling. An agent collects the quote
   and a person spot-checks it. Add one rule after two misses of the same
   kind on different PRs, or one explicitly wrong claim.
   When a case leads to a rule, relabel it `added for a rule`; it no longer counts toward the fresh group.
2. Admit a case only after verifying the maintainer's claim on the exact
   reviewed head and checking that it concerns changed code. Pin that head,
   the base tip and the merge base. For a missed bug, pin the fix
   commit in `fixCommit` and verify that it addresses the same
   mechanism and material effect. Record the effect in the catch rubric.
   For a wrong claim, record it in `mustNotRaise` and verify from frozen
   source why it is wrong. A match in any trial fails the case. Other
   findings on that case count as control findings.
3. Check that the rule fixes its triggering cases and adds no new adjudicated
   control findings. Use the quick check to guide the decision.
4. Cap the skill at 15 rules. To test removing a rule, delete it and replay
   its own cases. If they still pass, keep it out.
