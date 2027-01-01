# Skill evaluations

This directory contains evaluation-only assets for skills shipped from
`.github/skills`. Runtime skill instructions and references stay under
`.github/skills`; eval specifications, their fixtures, runners, and validators
stay here.

## Layout and discovery

`eng/skill-evals/<skill>/eval.vally.yaml` is the standard one-skill lane,
auto-discovered by this repository's experiment and runner.
`skills-vs-baseline.experiment.yaml` runs the generic skill specs twice with the
same stimuli: once without a skill and once with exactly
`.github/skills/<skill>` loaded. The experiment owns `environment.skills`;
standard specs must not set it themselves.

Any other `*.vally.yaml` file is a specialized suite. Specialized suites are not
auto-discovered and must be passed explicitly to the runner. Keep fixture files
beside the spec that consumes them, normally under a `fixtures` directory. Do
not place eval specs, `evals` directories, or eval runners in runtime skill
directories. A runtime skill may use a `fixtures` directory for non-eval assets.

The [code-review regression corpus](code-review/README.md) runs manually on
pinned PR checkouts using a native Vally spec. CI checks the spec without
running the corpus.

## Local entry point

Run these commands from any directory:

```powershell
# Safe default: deterministic checks with no model or judge calls
./eng/skill-evals/run.ps1

# Prove every validator rule and runner isolation with self-tests
./eng/skill-evals/run.ps1 Test

# Select one suite for layout and lint.
./eng/skill-evals/run.ps1 Validate -Suite review-public-api

# Strict Vally parsing/schema lint; does not call a model
./eng/skill-evals/run.ps1 Lint

# Model-bearing operations are explicit and are not part of validation
./eng/skill-evals/run.ps1 Run
./eng/skill-evals/run.ps1 Run -Eval eng/skill-evals/review-public-api/eval.vally.yaml
./eng/skill-evals/run.ps1 Run -Eval eng/skill-evals/review-public-api/eval.vally.yaml -Experiment eng/skill-evals/skills-smoke.experiment.yaml
./eng/skill-evals/run.ps1 Run -Eval eng/skill-evals/<skill>/<specialized>.vally.yaml
```

Without a suite or explicit experiment, `Run` dispatches each standard suite into
its own output subdirectory.
Experiment-only options require `-Suite` or `-Experiment` and are rejected before all-suite dispatch.
Each single-eval experiment checks its own new run directory with
`assert_results.ps1` before it returns. A Vally exit code of 1 is accepted only
after those checks pass; any failed check stops the run, including in the
all-suite dispatch.
Experiment runs with `--variant skilled` or `--variant=skilled` check only the
selected variant; without this option, both baseline and skilled are required.
Experiments without `-Suite`/`-Eval`, or with `--eval-filter` or `--shard`, skip result-set checks and return Vally's exit status.

Specialized eval runs do not support `--dry-run`; use
`Validate` for model-free checks instead. A Vally failure before run output is
created reports its exit code rather than a missing-result gate failure.
Result-set checks reject grader errors, including errors nested in weighted
grader details. Baseline-only runs check completion and grader validity but do
not apply score thresholds. An explicit `--require-pass` preserves Vally's
nonzero verdict even when the repository checker would not apply a threshold.
The hosted workflow uses the runner's result-set checks and does not repeat them.

### Public API governance

The public API governance suite checks repository policy guidance and
`api-review` skill activation. It does not file GitHub issues. Run it explicitly
from the repository root; the hosted model-bearing workflow does not select it.

```powershell
# Model-free schema and lint checks
./eng/skill-evals/run.ps1 Lint -Eval eng/skill-evals/copilot-instructions/public-api-governance.vally.yaml

# Local model run; --require-pass makes a failed verdict exit nonzero
npm ci --prefix eng/skill-evals/evaluation-tools
./eng/skill-evals/run.ps1 Run -Eval eng/skill-evals/copilot-instructions/public-api-governance.vally.yaml --require-pass
```

## Hosted entry point

`.github/workflows/skill-evals.yml` runs `Validate` automatically when pull
requests or pushes to `main` change `.github/copilot-instructions.md`, runtime
skills, eval assets, or the workflow itself. Validation parses and dry-runs
both the standard and smoke experiments without invoking a model or judge.

Maintainers can also dispatch `Validate`, `Test`, or `Lint` manually. The
model-bearing `Run` action requires selecting one standard skill and defaults to
the one-run-per-stimulus smoke experiment. Full runs retain the standard spec's
trial count. Both modes use the repository-scoped `copilot-pat-pool`
environment with one worker, serialize model-bearing runs, and retain the raw
Vally output as a workflow artifact for seven days. A dedicated trusted job
finds the configured `COPILOT_PAT_0` through `COPILOT_PAT_9` pool entries,
randomly selects one, and exposes only its numeric slot to the worker. The Vally
step resolves that slot to the selected secret, or uses the repository
`COPILOT_GITHUB_TOKEN` when the pool is empty. Same-repository `write`,
`maintain`, or `admin` access is the authorization boundary for selecting and
running a host workflow revision. The in-file default-ref checks prevent
accidental non-default dispatches of the unmodified workflow, but a trusted
writer could deliberately change those checks in a branch-selected workflow
revision.
Pool entries are fine-grained PATs that grant only `Copilot Requests (Read)` for
public repositories and expire after eight days. The selected credential
materializes only in the Vally execution step as `COPILOT_GITHUB_TOKEN`;
checkout, target resolution, staging, artifact upload, and reporting never
receive it.

After the workflow is present on the repository's default branch, maintainers
with `write`, `maintain`, or `admin` permission can request a smoke evaluation
for an open, same-repository pull request:

- In the PR conversation, comment `/evaluate <sha>`. A bare `/evaluate` posts
  guidance because an `issue_comment` event does not identify a commit. This
  event loads the workflow from the default branch rather than the PR merge
  context.

Requests from actors whose repository permission cannot be verified or is below
`write` are logged as notices and ignored before any PR or model work begins.
Repository `write`, `maintain`, or `admin` permission is the authorization
boundary for model-bearing requests. The gate resolves the full commit, verifies
it belongs to the PR, refuses fork content, and discovers standard evals affected
by the change. A central runner, experiment, or workflow change selects every
standard eval, but candidate control-plane files are never executed. Changes in
specialized-only suite directories are not central and do not select any
standard evals on their own. The gate posts one pending `skill-evaluations`
commit status so duplicate requests for the same commit normally stop at the gate.

After acquiring the global model lane, the worker verifies that its run still
owns the pending status, then rechecks after a short stabilization window that
lets the preceding run's separate reporter replace any racing claim. A racing
request therefore cannot cause a second model run. The worker checks out
`github.workflow_sha` as the trusted control plane and the validated PR commit
as a separate exact-SHA candidate. For each selected eval, it creates a clean
temporary tree containing only the trusted runner, assertion, and central
experiments plus the candidate's selected skill, `eval.vally.yaml`, and fixture
tree. Symlinks, reparse points, path traversal names, source-nested staging
destinations, and missing inputs fail closed. Staging also rejects a candidate
`eval.vally.yaml` that declares a `commands`, `mcpServers`, or
`executor.config.provider` field, since those let an eval run arbitrary
commands, start MCP servers, or redirect model calls; staged fixture files have
their executable bit set automatically instead. The trusted runner and assertion
execute from that staged tree, so candidate changes to `run.ps1`,
`assert_results.ps1`, central experiments, or the workflow cannot gain code
execution in the PAT-backed step. Both baseline and skilled variants must
produce the exact planned result count, successful trial statuses, and grader
scores; only the skilled score is threshold-gated. The final status and PR
comment link to the retained artifacts. Smoke checks execution and the skilled
score threshold with one trial per stimulus. Use Full runs for quality comparisons.

Vally and Copilot still interpret the staged candidate skill and eval stimuli as
agent instructions inside the token-bearing execution step. The staging boundary
also does not defend against a trusted writer deliberately modifying the host
workflow revision itself. Authorizing repository writers is therefore an
explicit trust decision: a malicious writer could attempt to disclose the
Copilot token through either surface. The repository-scoped token's single read
permission, public-repository restriction, and eight-day expiry bound that
accepted risk.

`workflow_dispatch` remains the first control surface. PAT-backed dispatches
must select the repository default branch; selecting a feature branch fails
before candidate checkout or token materialization when the unmodified workflow
is running. Supplying both `pr_number` and `head_sha` exercises the same
exact-SHA PR gate while the selected `eval` acts as a bounded override; omitting
them preserves the original one-skill manual run. Comment events load workflow
YAML from the default branch. Candidate skill instructions and eval data come
from the validated exact SHA, while every executable control-plane file comes
from the selected host workflow revision.

Environment deployment-branch policies or required reviewers are optional,
broader hardening if repository owners decide write access alone should not
authorize PAT use. Because `copilot-pat-pool` is shared, apply that decision
consistently across all workflows that consume the environment rather than
uniquely to this workflow.

Hosted `Validate`, `Lint`, and `Run` operations use the toolchain pinned by
`evaluation-tools/package-lock.json`, including `@microsoft/vally-cli@0.22.0`
and `@github/copilot-sdk@1.0.34` (which bundles Copilot CLI 1.0.112).
The workflow installs that lockfile with `npm ci` before any Copilot credential
enters scope. It starts the SDK's bundled CLI over stdio, checks the runtime
version against SDK metadata, and lists its tools without sending a model prompt.

The local runner defaults to the installed pinned toolchain when present.
Local model-bearing `Run` operations require
`npm ci --prefix eng/skill-evals/evaluation-tools` first. When using that
installed toolchain, `Run` defaults `COPILOT_SDK_DEFAULT_CONNECTION` to
`stdio`. The SDK uses its bundled Copilot CLI unless the caller sets
`COPILOT_CLI_PATH` to an explicit override. Model-free validation
can still download the exact Vally version through `npx` and the Microsoft
package feed proxy without modifying the checked-in manifests. Set
`SKILL_EVAL_VALLY` to another installed Vally executable, or pass
`-Vally <command> -VallyPrefix <arguments>`, to intentionally override that
invocation. The runner prints the resolved command and reported version for
provenance. Additional Vally arguments can be appended to the command. Run
output defaults to `artifacts/skill-evals`.

Skill-comparison runs use Vally's experiment `--compare` mode. Vally 0.13 and later do
not use the old per-stimulus `pairwise` grader, so comparison is owned by the
experiment rather than repeated in each eval spec.

## Result interpretation and provenance

An incomplete run, an unavailable model or judge, a timeout, an authentication
failure, or too few completed trials is an infrastructure/inconclusive result,
not evidence that the skill failed. A quality conclusion requires completed
baseline and skilled trials under the same inputs and identities.

Retain the raw Vally output and enough provenance to reproduce a conclusion:

- repository commit and whether the worktree was dirty;
- eval and experiment file paths and revisions;
- Vally version and full invocation;
- executor/tool identity and version;
- model and judge model identities;
- timestamps, run counts, retries, and incomplete trials.

Defaults in each standard spec identify its model and judge. CLI overrides are
allowed for an intentional run, but the override and resulting identities must
remain in the saved provenance. Do not compare runs whose relevant identities
or inputs differ without calling out that difference.

## Validation boundaries

Pinned Vally owns YAML parsing, duplicate-key rejection, and eval/grader schema
validation. Vally 0.22 replaces weighted scores with binary trial verdicts:
every required grader must pass, and graders marked `must_pass: false` are
diagnostic only. The runner applies the existing suite-level minimums to the
skilled pass rate because Vally no longer writes a threshold to new plans.
Do not compare these pass rates directly with historical weighted scores.
Default `Validate` also resolves the experiment with Vally
`--dry-run`, so experiment YAML, variants, and eval discovery are checked
without model or judge calls. The parser-free repository checks cover standard
eval-to-skill mapping, git-tracked eval specs and fixture trees, symlink-free
fixtures, and separation of eval specs and `evals` directories from runtime
skills. The self-tests inject every repository-layout failure class and
exercise runner dispatch without model calls.

Checks that require interpreting eval YAML remain deferred until Vally exposes a
stable machine-readable validation contract or this repository has enough
demonstrated failures to justify a repo-native parser. These include
reference-specific fixture/path validation, trial-count policy, standard eval
skill-selection ownership, model/judge policy, and answer-material staging
rules. Do not approximate those checks with prose matching.

Specialized suites own case promotion, consolidation, retirement, and held-out
refresh to keep coverage representative and bounded.

Validation does not judge prompt or rubric quality, run a model, validate
runtime skill behavior, or decide whether a specialized suite is statistically
persuasive. Those concerns belong in skill-specific review and runtime
validation. Scheduled model evals and cross-repository comparison adapters are
deliberate follow-ups.
