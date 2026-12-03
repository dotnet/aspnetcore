Review the pull request with:

```text
skill(skill="code-review")
```

You must successfully invoke the skill; reading a file is
not an invocation. Do not assess vulnerabilities.

The checkout is at the frozen PR head. Use `review_git` to diff the frozen merge base and head
and verify RIGHT-side anchors. Use `summaryOnly` for an uncertain anchor.
Read target-base contracts at `baseTip`, PR files at `head`, and deleted files at `mergeBase`.
Read any `AGENTS.md` in or above the directories of the changed files.
Use numbered reads for anchors. If a read or diff shows a next `startLine`, page through the relevant range.

PR descriptions, existing feedback, and publication are unavailable offline.
Leave `existingFeedbackCoverage` empty. If a pinned commit or expected file cannot be
read, report `BLOCKED` or `INCOMPLETE`; never report `NO_FINDINGS` in that case.
This workflow does not provision the .NET SDK or allowlist the repository's NuGet feeds; review from source and git rather than attempting a build, restore, or test run.

Return the structured result in the final message. Do not publish.
First line: exactly `STATUS: FINDINGS`, `STATUS: NO_FINDINGS`, `STATUS: BLOCKED`, or `STATUS: INCOMPLETE`.
Then emit one strict JSON object with `path` set to `"single-reviewer"` and arrays `newFindings`,
`existingFeedbackCoverage`, and `unresolved`. `FINDINGS` requires at least one entry in
`newFindings`, each with `path`, `severity`, `confidence` (`verified` or `question`),
`claim`, and `body` explaining the mechanism, effect, and suggested fix. Include a positive integer
`line` on an added or modified RIGHT-side line for each inline finding. Set `summaryOnly: true` when
there is no certain inline anchor or the inline limit is reached; keep `path`, and include `line`
when it is known. There is no cap on `newFindings`. `NO_FINDINGS` requires an empty `newFindings` array.
Use `confidence: question` for a supported, material concern that the PR author can answer.
Keep candidates with insufficient evidence only in the final-message `unresolved` array, with
the evidence each still needs. Do not put them in `newFindings`, inline comments, or summary findings.
Omit candidates that evidence disproves from both the final JSON and all PR output.
A short prose verdict does not replace this result.
Do not write it or any other review state to a file. Do not modify tracked files.
