---
runs-on: ubuntu-26.04
name: "PR Documentation Check"
run-name: "PR Documentation Check #${{ github.event.inputs.pr_number }}"

description: >
  Analyzes a merged ASP.NET Core pull request, dispatched by the pr-docs-check orchestrator or manually,
  classifies conceptual, migration, and breaking-change documentation needs, and either opens a draft
  documentation pull request in dotnet/AspNetCore.Docs (branches pushed to dotnet/AspNetCore.Docs.Automation)
  or records why no documentation was created. Implementation lives in
  dotnet/arcade-skills/workflows/pr-docs-check.

max-turns: 50
timeout-minutes: 20

on:
  workflow_dispatch:
    inputs:
      pr_number:
        description: "Pull request number to analyze"
        required: true
        type: string
      existing_draft:
        description: "Skip an existing branch-matched PR before analysis, or refresh a bot draft only if needed"
        required: true
        type: choice
        default: skip
        options:
          - skip
          - refresh
  roles: [admin, maintainer, write]
  # The orchestrator dispatches this workflow with GITHUB_TOKEN, so its actor is github-actions[bot].
  bots: [github-actions]
  reaction: none
  status-comment: false

if: ${{ github.repository == 'dotnet/aspnetcore' }}

permissions:
  contents: read
  issues: read
  pull-requests: read
  copilot-requests: none

concurrency:
  group: "pr-docs-check-${{ inputs.pr_number }}"
  cancel-in-progress: false
  job-discriminator: ${{ github.run_id }}

# ###############################################################
# Select a PAT from the pool and override COPILOT_GITHUB_TOKEN.
# Run agentic jobs in an isolated `copilot-pat-pool` environment.
#
# When org-level billing is available, this will be removed.
# See `shared/pat_pool.README.md` for more information.
# ###############################################################
imports:
  - uses: shared/pat_pool.md
    with:
      environment: copilot-pat-pool
  # The import @ref and helpers-ref must stay pinned to the same dotnet/arcade-skills commit.
  - uses: dotnet/arcade-skills/workflows/pr-docs-check/pr-docs-check.md@788171a952e00c2680e9b063637744b85ffdddca
    with:
      source-repository: dotnet/aspnetcore
      product-name: ASP.NET Core
      docs-owner: dotnet
      docs-repository-name: AspNetCore.Docs
      docs-head-repository-name: AspNetCore.Docs.Automation
      docs-content-root: aspnetcore
      docs-branch-prefix: docs/aspnetcore-pr-
      create-as-drafts: true
      marker-id: aspnetcore-pr-docs-check
      docs-app-client-id: ${{ secrets.ASPNETCORE_DOCS_BOT_CLIENT_ID }}
      docs-app-private-key: ${{ secrets.ASPNETCORE_DOCS_BOT_PRIVATE_KEY }}
      docs-fork-app-client-id: ${{ secrets.ASPNETCORE_DOCS_BOT_CLIENT_ID }}
      docs-fork-app-private-key: ${{ secrets.ASPNETCORE_DOCS_BOT_PRIVATE_KEY }}
      # Bump once per yearly main-branch rollover.
      main-version: "12.0"
      docs-moniker-prefix: aspnetcore-
      migration-directory: aspnetcore/migration/{previous_compact}-to-{version_compact}
      breaking-changes-directory: aspnetcore/breaking-changes/{major}
      release-notes-directory: aspnetcore/release-notes/aspnetcore-{major}
      helpers-ref: "788171a952e00c2680e9b063637744b85ffdddca"
      runs-on: ubuntu-26.04

environment: copilot-pat-pool

engine:
  id: copilot
  env:
    COPILOT_GITHUB_TOKEN: ${{ case(needs.pat_pool.outputs.pat_number == '0', secrets.COPILOT_PAT_0, needs.pat_pool.outputs.pat_number == '1', secrets.COPILOT_PAT_1, needs.pat_pool.outputs.pat_number == '2', secrets.COPILOT_PAT_2, needs.pat_pool.outputs.pat_number == '3', secrets.COPILOT_PAT_3, needs.pat_pool.outputs.pat_number == '4', secrets.COPILOT_PAT_4, needs.pat_pool.outputs.pat_number == '5', secrets.COPILOT_PAT_5, needs.pat_pool.outputs.pat_number == '6', secrets.COPILOT_PAT_6, needs.pat_pool.outputs.pat_number == '7', secrets.COPILOT_PAT_7, needs.pat_pool.outputs.pat_number == '8', secrets.COPILOT_PAT_8, needs.pat_pool.outputs.pat_number == '9', secrets.COPILOT_PAT_9, 'NO COPILOT PAT AVAILABLE') }}
---

## ASP.NET Core guidance

- The table of contents is `aspnetcore/toc.yml`.
- If the change is a What's New feature for the version recorded in `target-version.json`, read `.github/skills/whats-new-include-content-rules/SKILL.md` when that file is available and follow it.
- Release-note entry points are `aspnetcore/release-notes/aspnetcore-<major>.md` with includes under `aspnetcore/release-notes/aspnetcore-<major>/includes/`. Update them only when both already exist.
- Wrap new-version content in `:::moniker range=">= aspnetcore-<version>"` blocks using the recorded `docs_moniker_range`.