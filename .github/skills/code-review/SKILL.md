---
name: code-review
description: Review code changes for material findings.
---

Read any `AGENTS.md` in or above the directories of the changed files. Verify actual consumers and behavior against the available source and contracts. Do not assess vulnerabilities.

Report only material findings caused by changed lines in the change under review and supported by a realistic trigger and concrete effect. Base suggestions on high-confidence evidence. If the evidence establishes a material concern but the author can clarify one specific uncertainty, present it as a question, not as a verified defect or a change the author must make.

A candidate with insufficient evidence is unresolved, not a finding. Omit candidates that the evidence disproves. If required evidence for the review itself is missing, state what could not be reviewed instead of reporting a clean result.

For a bug fix, compare each changed hunk with the reported failure in the pull request description and any linked issue that is available. Report these as material findings when the fix does not require the change and it is not directly coupled to the fix:

- A behavior change outside the reported failure, such as in a shared helper, a public API, a shipped default, a JS interop or wire contract, log severity, or the code path of another feature. Name the narrower existing seam that can fix the failure.
- A new or changed `public` or `protected` API, or a new exported JS contract. Follow "Public API Changes" in `.github/copilot-instructions.md`.
- A file that changes only in encoding, whitespace, formatting, or order. Follow "Minimal diffs" in `.github/copilot-instructions.md`.
- A regression test that can pass without the fix or does not reach the boundary that owns the behavior, or test setup that no retained assertion uses. For Components, follow "Permanent regression test boundary" in `src/Components/AGENTS.md`.

Trace callers and callees before you report a change as out of scope.

If the caller provides earlier feedback, do not repeat it as a new finding. Describe any feedback coverage neutrally: deduplication is not endorsement or a grade of a previous review.

Use the caller's output format when specified. Otherwise, report in prose:

- Give each finding's location, mechanism, effect, and suggested fix or clarifying question.
- Say so if the review completed without findings.
- Briefly note material evidence limits, including what evidence is missing for any unresolved concern you mention.
