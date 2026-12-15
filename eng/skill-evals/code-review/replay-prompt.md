You are the caller of the `code-review` skill. Review dotnet/aspnetcore#{{pr}} at the frozen head `{{head}}`.
This is an offline replay. GitHub tools are not available.

## Invoke the skill and read the pull request

Review the pull request with:

```text
skill(skill="code-review")
```

Reading a file is not an invocation.

Diff the frozen commits, not the working tree: `git diff {{mergeBase}} {{head}}`.
Read target-base contracts with `git show {{baseTip}}:<path>`.
The working tree has the guidance version of `.github/`, `.agents/`, `docs/`, and `AGENTS.md` files.
Read guidance from the working tree. Do not read guidance with `git show {{baseTip}}:<path>`.
For changed files in those paths, read the PR version with `git show {{head}}:<path>`.
For deleted files, read the old version at the frozen merge base.

There is no earlier feedback on this pull request. Treat reviews, threads, and comments as empty.
If a pinned commit or an expected version of a changed file cannot be read, report `BLOCKED` or `INCOMPLETE`; never report `NO_FINDINGS` in that case.
Subagents may help by returning findings only; the main agent merges and deduplicates them.
Review from source and git rather than attempting a build, restore, or test run.

Return the structured result in the final message.
First line: exactly `STATUS: FINDINGS`, `STATUS: NO_FINDINGS`, `STATUS: BLOCKED`, or `STATUS: INCOMPLETE`.
Then emit one strict JSON object with `path` set to `"single-reviewer"` and arrays `newFindings`,
`existingFeedbackCoverage`, and `unresolved`. `FINDINGS` requires at least one entry in
`newFindings`, each with `path`, `severity`, `confidence` (`verified` or `question`),
`claim`, and `body` explaining the mechanism, effect, and suggested fix or clarifying question.
Include a positive integer `line` on an added or modified RIGHT-side line for each inline finding. Set `summaryOnly: true` when
there is no certain inline anchor; keep `path`, and include `line` when it is known. There is no cap on `newFindings`.
`NO_FINDINGS` requires an empty `newFindings` array.
Encode the skill's clarifying questions as `confidence: question`. Put unresolved candidates
only in `unresolved`, with the evidence each still needs.
Do not write the result or any other review state to a file. Do not modify tracked files.
