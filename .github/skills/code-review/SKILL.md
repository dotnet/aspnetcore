---
name: code-review
description: Review code changes for material findings.
---

Read any `AGENTS.md` in or above the directories of the changed files. Verify actual consumers and behavior against the available source and contracts. Do not assess vulnerabilities.

When changed lines mutate state, arm a one-shot or in-progress flag, release/acquire a tracked resource, or change whether a callback/continuation runs synchronously on the caller's stack, trace what happens across callers and callees when the follow-up step throws or becomes a no-op that never triggers the expected completion event. Verify that flags, ambient state, resource counts, and pending operations still reset or settle.

Report only material findings caused by changed lines in the change under review and supported by a realistic trigger and concrete effect. Base suggestions on high-confidence evidence. If the evidence establishes a material concern but the author can clarify one specific uncertainty, present it as a question, not as a verified defect or a change the author must make.

A candidate with insufficient evidence is unresolved, not a finding. Omit candidates that the evidence disproves. If required evidence for the review itself is missing, state what could not be reviewed instead of reporting a clean result.

If the caller provides earlier feedback, do not repeat it as a new finding. Describe any feedback coverage neutrally: deduplication is not endorsement or a grade of a previous review.

Use the caller's output format when specified. Otherwise, report in prose:

- Give each finding's location, mechanism, effect, and suggested fix or clarifying question.
- Say so if the review completed without findings.
- Briefly note material evidence limits, including what evidence is missing for any unresolved concern you mention.
