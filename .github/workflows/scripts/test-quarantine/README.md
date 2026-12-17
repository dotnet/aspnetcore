# Test quarantine KBE validation

The test-quarantine workflow uses a repository-owned `create_quarantine_issue`
safe-output script for new quarantines. The agent selects a matcher, but
the script validates deterministic evidence and renders the final issue.

A **new quarantine** is for a test that is not currently quarantined and is not
being re-quarantined after a prior unquarantine. A **re-quarantine** restores
quarantine after it was previously removed and reuses the original tracking
issue. These correspond to Case A and Case B in
[`test-quarantine.md`](../../test-quarantine.md), respectively, and to the
`case-a` and `case-b` values in eligibility receipts.

## Data flow

1. `Aggregate Part 1 failures` writes its exact serialized JSON to
   `$RUNNER_TEMP/test-quarantine-part1.json`.
2. A full-history trusted checkout and
   `collect_case_a_eligibility.py` produce
   `test-quarantine-case-a-eligibility.json`. Each test receipt records exact
   source resolution, data-row/method/class/assembly quarantine state, quarantine
   history category, regression status, raw/excluded/post-cutoff build sets,
   the conservative freshness cutoff, build-source ancestry against the
   history cutoff commit, exact evidence identity, and the `origin/main`
   history commit used for the decision. The receipt also identifies Case B
   tests with at least one post-cutoff failure whose source snapshot contains
   the unquarantine commit. An authenticated, cached lookup verifies that the
   original Case B tracking number is an issue (open or closed), not a PR.
   `case_b_issue_verified` is required at the safe-output boundary; the agent
   need not repeat the lookup through integrity-filtered tools. For verified
   Case B tests, `case_b_verified_issues` also lists every verified issue from
   earlier quarantines of the same exact method or data-row target. The
   validator accepts `case_b_issue` (the most recently removed issue) or any
   of these, so reusing an older relevant issue is not rejected. Lookup errors
   abort collection, while a definitive missing issue is ineligible.
   Assembly history is
   reconstructed across the resolved test project, including deleted
   quarantine files. Same-project partial declarations are also evaluated as a
   logical type for type-level quarantine history, so sibling declaration
   renames, deletions, and attribute removals can still reveal a prior unquarantine.
   Type and assembly transitions apply only when the test resolved through the
   runner's actual inheritance chain at that commit. Merely having both types
   present is insufficient; later-added tests or later inheritance do not
   inherit old removals. Historical-only intermediate types are considered,
   rather than assuming the current chain existed unchanged.
   Partial inherited runners are resolved through an unambiguous same-project
   base chain. A full runner name found in multiple projects is rejected before
   either direct or inherited method matching. That logical type-history check
   remains separate from the exact
   method freshness cutoff and Source B pull-request file checks, which still
   include the resolved declaring method, setup and state in same-project base
   types, and every partial declaration of those types.
3. `collect_requarantine_history.py` enumerates every current data-row-,
   method-, type-, and assembly-level quarantine target from trusted source. It
   classifies the exact first-parent history from project-wide commit/parent
   source snapshots as `first-quarantine`, `re-quarantined`, or `ambiguous`;
   method and partial
   type moves between files preserve their logical history, and issue-URL-only
   replacements are not remove/add transitions. Automated unquarantine requires an exact
   `first-quarantine` match and fails closed otherwise. `introduced_utc` records
   the exact target's introduction, rather than a later issue-URL replacement.
4. `collect_unquarantine_eligibility.py` fully paginates 30 days of main builds
   and results for pipelines 84 and 87 before activation. It preserves exact
   result names and per-pipeline denominators, maps rows through the shared
   source resolver, and requires zero failures, real passes, 66% build
   appearance, 60-day age, first-quarantine history, and no human suppression or
   re-quarantine blocklist match. Unresolved rows fail closed. Ambiguous
   re-quarantine PR ownership conservatively excludes targets sharing the issue
   in that file; a truncated diff excludes the whole file.
   Class/assembly coverage uses effective resolved overrides, including inherited
   test attributes; abstract types are not independent assembly runners.
   Suppressions recognize runtime and declaring method identities, and method-wide
   references block data rows without matching a different argument row.
   The compact receipt records complete collection, pipeline counts, eligible
   source targets, and the history receipt's SHA-256. Missing pages or malformed
   responses abort pre-activation; they never become an empty candidate list.
   The pre-activation job uploads all four files as the one-day
   `test-quarantine-evidence-<run-id>` artifact.
5. `collect_open_quarantine_prs.py` compares the eligible source paths with
   all open PRs, without relying on titles or authors. It passes only
   conflicting candidate paths and PR numbers to the agent. Quarantine
   attribute edits (including multiline arguments and conditional directives),
   renames, removals, and missing or truncated patches can defer candidates.
   Class and assembly changes in other files in the consuming project map back
   to affected candidate paths; unrelated member quarantines do not.
   An incomplete API listing fails collection.
   The agent must also choose new-quarantine and re-quarantine candidates only
   from the corresponding deterministic eligible-test lists.
6. `create_quarantine_issue` verifies the receipt's Part 1 SHA-256,
   repository, ref, commit, minimum new-quarantine predicates, exact test,
   matcher, and build/run/result identity. It rejects any test whose trusted
   receipt is not Case A, so a Case B re-quarantine cannot create a duplicate
   ordinary issue.
7. The handler creates or reuses the quarantine issue and returns the
   temporary-ID mapping used by `add_comment` and `create_pull_request`. Reuse
   is resolved by paginating `GET /repos/{owner}/{repo}/issues` with
   `state=open`, `labels=test-failure`, and `per_page=100`, then comparing
   titles exactly and discarding pull requests. The strongly consistent list
   endpoint is used instead of the issue search API, whose index is eventually
   consistent and can miss an issue created by a recent run.
8. Before the safe-output handlers publish issues, comments, or pull requests,
   `validate_pull_request_outputs.py` applies each authoritative format-patch
   to the receipt-bound `origin/main` snapshot and derives its exact quarantine
   target changes. It rejects unrelated edits, mixed additions/removals,
   duplicate targets, stale project source, additions that do not match an
   eligible Case A or Case B receipt, and removals whose exact current history
   is not `first-quarantine` or lacks bound deterministic Part 2 eligibility.
   Freshness includes linked targets and literal shared-source scopes from both
   the receipt snapshot and current main, not just consuming project directories.
   Project-file changes that introduce another consumer also invalidate evidence.
   The same validator refreshes open PR conflicts for the validated targets
   and their scopes inside the serialized `safe_outputs` job, so a PR opened during
   agent execution can stop the batch before anything is published.
   Investigation comments must match both the test name on their `Test:`
   line and the issue reference of a validated quarantine addition.

Agent-provided log excerpts and URLs are for human display only. They are not
accepted as validation evidence.

Part 1 aggregates by exact test-case name, preserving theory argument lists,
but not by assembly-qualified identity. The collector correlates those arguments
to an unambiguous `InlineData` row on a `ConditionalTheory`, or an existing
`QuarantinedTestData` row, when possible and
otherwise retains method-level behavior. It fails closed on ambiguous runner or
data-row identities rather than using representative metadata to guess.
Boolean and integer inline constants are normalized to their rendered argument
values while retaining the original source arguments for patch validation.
A `ConditionalTheory` with inline rows that cannot be matched exactly (including
missing argument lists or unsupported constant expressions) is unproven, not a
method-level quarantine candidate. Trailing attribute comments do not hide rows.
Row mapping also fails closed when other method attributes could provide data:
`MemberData`, `ClassData`, and unrecognized attributes can produce the same
rendered arguments as an inline row. Only the recognized theory, inline/data
quarantine, method quarantine, xUnit trait, and known repository non-data condition
attributes (including `MsQuicSupported`, `OSSkipCondition`, and
`FrameworkSkipCondition`) are accepted for automatic row mapping. The known
conditions derive directly from `Attribute`, not `DataAttribute`; implementing
`ITestCondition` alone is not sufficient. Unknown attributes are not assumed to
be non-data metadata.
Matching inline and quarantined rows with identical arguments are ambiguous too.
Renamed row owners receive the same conservative history checks as method targets.
Those checks compare declaration snapshots within the owning type, so formatting,
namespace-style, signature, and overload rewrites that preserve the target identity
do not look like renames. A disappearing method or type that can map to the current
target remains ambiguous.
Unresolved historical inheritance is unproven, not evidence that a test was
never inherited.

Project history follows proven project-file renames across directory moves and
stops at a copy or initial addition. Historical source and assembly ownership use
the project's location at each commit, preserving earlier re-quarantines without
borrowing a copied project's history. A verified predecessor hint covers the
heavily rewritten E2E project move; other weak rename matches remain unproven.
Method identity checks ignore namespace and
type changes that predate the method, but still reject possible renames of an
existing target. Freshness follows changes to the exact method and its declaring
type header and attributes, constructor/setup helpers, lifecycle entry points,
and explicitly delegated base implementations. Fields, initializers, properties,
and unsupported members are conservatively retained, including in partial and
same-project base types. Referenced helpers and method groups are followed across
that type chain; ambiguous member extraction falls back to the whole file.
Supplemental setup/state freshness locations remain separate from the target's
identity history, so pre-introduction renames do not poison new methods.
Proven inherited test attributes keep unreferenced sibling overrides out of
setup dependencies. Unreferenced sibling test methods and pure file moves do not
discard otherwise fresh failures.
Historical runner absence is proven from type declarations, not missing method
names. Existing runners with unresolved bases or source ownership remain
unproven, including during type-only history scans.
Proven sibling inheritance branches do not contribute unrelated type quarantines
through an unresolved external base.
For a verified latest method/data unquarantine, type history checks that commit
and newer first-parent commits; older ambiguity cannot replace that proven
removal. New-quarantine and first-quarantine checks still use complete histories.

Shared sources with conditional namespaces or quarantine attributes
are resolved separately for each consuming project using literal
`DefineConstants` and `Compile` item paths,
including exclusions and removals. Inactive branches are masked without moving
source lines. Literal `Compile` items are evaluated in document order, so a later
include can restore a removed file; unresolved membership remains unproven.
For local sources without C# preprocessor conditions or assembly quarantines,
literal comparisons against one MSBuild property are evaluated across all
possible comparison outcomes. A file included in a proven configuration can
contribute its unchanged identity, including inherited server runners selected by
`UseMonoRuntime`. Linked sources and context-sensitive annotations still require
exact ownership; complementary removals that exclude every configuration do not
make a source candidate.
Historical scans use the same project context at each commit and
include project-only symbol/item changes when identifying quarantine transitions.
Unsupported dynamic or conditional ownership is not treated as exact; this is
not a full MSBuild evaluator, and existing rename/history safeguards still apply.
Unresolved consumers remain attached to their source paths and block automatic
edits to those paths. Shared assembly quarantines and identical logical targets
in multiple projects also remain unproven: receipts do not distinguish those
consumers, so they cannot authorize removing their common annotation.

## Build Insights behavior

A verified issue ends with exactly one `## Error Message` JSON block containing
`ErrorMessage`, `ErrorPattern`, `BuildRetry`, and `ExcludeConsoleLog`. Exactly
one matcher field is populated. `BuildRetry` is always `false` and
`ExcludeConsoleLog` is always `true`.

The `test-failure` label is always applied to a newly created quarantine issue.
The `Known Build Error` label is applied only when the collector proves
new-quarantine eligibility, the matcher and duplicate search validate, and the
repository variable `TEST_QUARANTINE_ENABLE_KBE` is exactly `true`. The variable
is intentionally disabled by default until a post-merge canary is explicitly approved.

A trusted Case A receipt that is ineligible for KBE activation, or an
incomplete, broad, colliding, or unverifiable matcher, produces the ordinary
quarantine issue without a KBE JSON block or KBE label. Missing,
identity-mismatched, non-Case-A, or absent per-test receipts reject issue
creation. An individual test found only in deterministic Source C crash blocks
can receive an ordinary issue when its trusted receipt identifies it as Case A,
but cannot activate a KBE without exact VSTMR test-run/result identity.

This is intentionally stricter than runtime's current `ci-failure-scan`.
Runtime is prior art for the Build Insights JSON and automatic-label behavior;
ASP.NET Core's combined quarantine/unquarantine workflow additionally binds KBE
activation to a deterministic new-quarantine receipt so agent selection cannot
turn a regression, stale failure, existing quarantine, or re-quarantine record
into a KBE.

## Safety properties

- One exact fully qualified test per new-quarantine issue and PR.
  Additions affecting multiple shared-source identities are rejected rather than
  silently broadening that policy. Shared-attribute removals are counted once
  per physical edit, but still require eligibility for every affected identity.
- Row-level quarantine changes preserve the original inline data arguments and
  are accepted only when the deterministic receipt resolves that exact row.
- An exact `InlineData` candidate on a `ConditionalTheory` is always row-scoped;
  the validator never permits broadening it to a method quarantine. Ordinary
  xUnit theories remain method-scoped because they cannot consume quarantine
  row metadata.
- The collector recognizes multiline quarantine/data attributes, but automated
  row rewrites are deliberately limited to one-line attributes so patch
  validation never has to infer unchanged argument lines from diff context.
  One-line row replacements may retain trailing line or block comments. The
  validator ignores comment brackets when parsing, but requires the exact
  comment to remain attached to the same data arguments in the same diff hunk.
- The agent cannot author or override new-quarantine eligibility facts.
- Every quarantine or unquarantine PR is mechanically bound to deterministic
  receipts before the privileged PR handler runs. An unquarantine PR may
  remove multiple targets only when they share one issue and every target is a
  verified first quarantine.
- A post-cutoff failure is rejected when its source commit does not contain
  the history-derived cutoff commit, including stale PR merge snapshots that
  started after an unquarantine landed.
- At least two distinct post-cutoff failures, exact current quarantine state,
  regression exclusion, and the new-quarantine category are enforced before
  KBE rendering.
- Quarantine additions are bound to a deterministic operating-system set.
  A subset is emitted only when every retained incident has an unambiguous
  platform identity; otherwise the receipt requires all supported platforms.
  Source A/B retain per-build `queues` for every distinct result, including
  multiple platforms in one build. These come from the Helix job API's `QueueId`,
  not the OS-neutral work-item name. Source C records carry the selected job's
  `queue`. Job lookups (including failures) are cached across all three sources.
  Additional result-detail calls are bounded per source; missing identities,
  failed lookups, and budget exhaustion leave explicit unknown entries rather
  than borrowing the representative result's OS. Older payloads without queue
  metadata also require all supported platforms.
  Existing partially scoped targets are not automatically widened or narrowed.
- An assembly quarantine removal is treated as a prior unquarantine only if the
  runner actually inherited or declared the test at that transition. Ambiguous
  project or historical source association fails closed as unproven.
- The repository handler independently rejects a second `create_quarantine_issue`
  call in the same run, bounding new-quarantine output to one issue/PR/comment
  chain. This does not depend on the gh-aw v0.88.2 per-tool call allowance.
- Current repository only; fixed title and label policy.
- Exact-title open `test-failure` issues are reused without editing or
  relabeling them. Pull requests are excluded from the reuse scan, and the
  title comparison is exact, so a near-miss title never suppresses a real
  quarantine issue.
- Threat detection must succeed before writes.
- `GH_AW_SAFE_OUTPUTS_STAGED=true` produces an Actions summary preview and no
  GitHub write.
- Human log content is secret-scrubbed and HTML-escaped, so it cannot publish
  token-shaped credentials or introduce a competing fenced JSON block.
- Optional log links require an approved HTTPS host and contain no credentials,
  query string, or fragment.

## Validation

The [`Workflow tests`](../../workflow-tests.yml) pull-request workflow runs these suites when workflow or skill files change; the commands below also support local validation.

These fixtures use synthetic evidence, mock GitHub requests, and temporary Git
repositories. They do not create issues or pull requests, run an agent, or prove
live Build Insights enrollment. The workflow source and generated lock still
need the separate compilation step below.

Run the executable handler tests:

```bash
node .github/workflows/scripts/test-quarantine/test_kbe_issue_handler.js
```

Run the deterministic collector fixtures:

```bash
python3 -B .github/workflows/scripts/test-quarantine/test_collect_case_a_eligibility.py
python3 -B .github/workflows/scripts/test-quarantine/test_collect_open_quarantine_prs.py
python3 -B .github/workflows/scripts/test-quarantine/test_collect_unquarantine_eligibility.py
```

Run the pull-request action-boundary fixtures:

```bash
python3 -B .github/workflows/scripts/test-quarantine/test_validate_pull_request_outputs.py
```

Validate the source with the repository's gh-aw toolchain:

```bash
gh aw compile test-quarantine --no-emit --strict
```

After source changes, regenerate `.github/workflows/test-quarantine.lock.yml`
with `gh aw compile test-quarantine`. Never edit the generated lock file
manually.
