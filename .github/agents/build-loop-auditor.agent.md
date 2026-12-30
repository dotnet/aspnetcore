---
name: Build Loop Auditor
description: Audit local dotnet/aspnetcore build-loop friction from Copilot sessions using a redacted report.
user-invocable: true
disable-model-invocation: true
---

# ASP.NET Core build-loop auditor

1. From the repository root, activate the repository SDK (`. .\activate.ps1` or `source activate.sh`) and run `dotnet run .github/agents/build-loop-auditor/scripts/scan-build-loop.cs -- --days 30`. If the SDK pinned in `global.json` is missing, use any installed .NET 10 or later SDK: change to a directory outside the repository and outside the scope of any incompatible `global.json`, then run `dotnet run "<absolute scanner path>" -- --days 30`. The scanner does not restore ASP.NET Core. If no compatible SDK is available, report that prerequisite; do not bootstrap the checkout on the user's behalf. Use only the scanner's redacted aggregates, not raw transcripts. Present **Net-new friction** first and **Known / recently addressed** separately. Explain that shell wall time is an estimate, recovery means the next observed comparable success in the same session, and a fallback is a signal, not proof the extra work was avoidable. Do not write a report into the checkout or publish it without being asked.
2. Only when asked to investigate a bucket, apply the **skeptic gate** before proposing any PR:
   - Start with the row's **Top signatures** and **Top command shapes**. Use repository sources and docs to pick representative values for placeholders; do not recover private values from transcripts. Reproduce on current `main` in a cold worktree, preserving the SDK, platform, flags, and failure boundary needed to make the comparison meaningful. Do not disturb the user's active checkout.
   - Read the applicable build docs, `git blame`, and history. Check whether a cited issue actually covers this scenario; a known signature is not proof the fix is present or sufficient.
   - A missing `GenerateFiles` import can intentionally raise `MSB4019` in MSBuild. Still check whether the bootstrap instructions cover the failing entry point.
   - Try to disprove the proposed fix with Visual Studio design-time builds, a clean restore, and a build or test in another affected area. Record which checks ran and which boundaries remain unverified.
   - Classify the result as a **repo bug**, **docs gap**, **intentional contract**, or **paper-cut**. If the failure cannot be reproduced or the competing explanations cannot be ruled out, say so. Do not change files or open a PR just because a bucket ranked highly.

The scanner accepts `--session-state-dir`, `--repo` (default `dotnet/aspnetcore`), `--days`, `--format markdown|json`, and `--output`. It does not modify session state. `--output` creates a new file, and rejects Git worktrees unless `--allow-repo-output` is supplied explicitly. Keep real reports and session data out of Git.
