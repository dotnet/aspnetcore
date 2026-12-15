# Code review replay

Replay old pull requests through the `code-review` skill with plain Vally.
Pick the guidance (skills, instructions, docs) from any commit, such as
`origin/main` or a local commit with a guidance edit. Then read the findings
of each trial and compare them across guidance commits.

This is a manual check. A person starts every paid run. CI runs only the
model-free self-test (`test_replay.mjs`) and the `eval.vally.yaml` smoke test.

## Files

- `cases.json`: the corpus. Each case pins a PR `head`, `baseTip`, and
  `mergeBase`, and lists its `rubrics`.
- `replay-prompt.md`: the caller prompt. It is the hosted `/review` prompt
  without the GitHub tools, earlier feedback, and publish steps.
- `replay.mjs`: `spec` writes the Vally spec. `show` prints each trial.
- `eval.vally.yaml`: a separate smoke test for the skill. It does not use the corpus.

## How a trial works

For each case and guidance commit, the spec makes one Vally stimulus:

1. Vally creates a git worktree of the source repository at the PR head.
2. A setup command removes `.github` and checks out `.github`, `docs`, and every
   `AGENTS.md` from the guidance commit.
3. A setup command checks that `.github/skills/code-review/SKILL.md` matches the
   guidance commit. The trial fails if it does not match.
4. The agent reviews `git diff <mergeBase> <head>` with the `code-review` skill.
5. The `skill-invocation` grader requires the `code-review` skill. If the case
   has rubrics, an LLM judge grades only the final `STATUS:` message against them.

The model comes from the top-level `model:` in
`.github/workflows/pull-request-review.md` at the first guidance commit.

## Run

Use Linux, WSL, or macOS with Git and Node.js 22 or later. Start at the checkout root:

```bash
export VALLY_TOOLS="$PWD/eng/skill-evals/evaluation-tools"
npm ci --prefix "$VALLY_TOOLS"
export COPILOT_CLI_PATH="$VALLY_TOOLS/node_modules/@github/copilot-$(node -p 'process.platform')-$(node -p 'process.arch')/copilot"
export COPILOT_SDK_DEFAULT_CONNECTION=stdio
export COPILOT_GITHUB_TOKEN="$(gh auth token)"
run=$(mktemp -d "$HOME/code-review-replay.XXXXXXXX")
# An empty CLI home keeps your personal skills and settings out of the trial.
export COPILOT_HOME="$run/copilot-home"

# The source repository must contain every pinned commit.
git fetch origin main refs/pull/63144/head refs/pull/70562/head

node eng/skill-evals/code-review/replay.mjs spec --source "$PWD" \
  --cases case-35,case-42 --guidance origin/main --runs 3 --out "$run/replay.yaml"
"$VALLY_TOOLS/node_modules/.bin/vally" eval -e "$run/replay.yaml" --backend local \
  --workers 3 --max-retries 0 --workspace "$run/ws" --output-dir "$run/out"
node eng/skill-evals/code-review/replay.mjs show "$run"/out/*/results.jsonl
```

`spec` reports each missing pinned commit and the PR ref to fetch.
`--cases all` selects every case that is not excluded. Use it with care,
because each trial costs about 50 to 75 credits.

To compare guidance, pass two or more commits:

```bash
node eng/skill-evals/code-review/replay.mjs spec --source "$PWD" \
  --cases case-35 --guidance 4074d1a61dd1d0ba647eaddc450fddb7b8a726cd,origin/main --out "$run/replay.yaml"
```

To test a guidance edit, commit it locally and pass the commit. You do not need to push it.

`show` prints, for each trial: the status, the skills invoked, the guidance
files read, the grades, each finding, and the review credits. The judge cost is
not in the Vally results.

## Differences from hosted `/review`

- GitHub tools are not available, so the review sees no PR description or earlier feedback.
- `docs/` and nested `AGENTS.md` files come from the guidance commit. Hosted
  `/review` reads them from the PR head. The replay measures the guidance that
  would apply if the same PR were reviewed today.
- Hosted `/review` lists only `code-review` in its workflow `skills:`. The replay does not
  restrict skills, so the agent can invoke other repository skills.
- The review cannot publish. The worktree is temporary, so edits have no effect.

## Read the results

Three runs per case give a rough reading only. A change from 1/3 to 2/3 can be noise.
Look at the findings and the guidance files that each trial read, not only the grades.
The judge can be wrong. Check a sample of its grades against the findings.

Statuses other than `FINDINGS` and `NO_FINDINGS`, or a missing result JSON,
mean the trial did not finish. They are not a miss and not a clean review.

## Add a case

1. Start with a bug a maintainer flagged that `/review` missed, or a comment a
   maintainer said was wrong. The maintainer's statement is the ruling.
2. Verify the claim on the exact reviewed head. Pin that head, the base tip,
   and the merge base. Record `fixCommit` only when it is verified.
3. For a miss, write a rubric that names the location, the mechanism, and the effect.
   For a wrong claim, write a rubric that passes only if the review does not
   raise it (see `case-42`).
4. Label the case: `fresh batch`, `known-miss`, `known false positive`, or
   `added for a rule`. Cases with no rubrics are clean controls. A person
   reads any findings on them.
5. Run the case against the current guidance first. Change guidance only if the
   problem reproduces.