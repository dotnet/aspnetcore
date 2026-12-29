---
# Shared gh-aw component: analyze a merged source pull request and open or refresh a
# fork-backed documentation pull request. This file has no `on:` and is imported by a
# thin per-repository wrapper that owns triggers, engine, environment, and concurrency.
# See README.md next to this file for the consumer contract.
import-schema:
  source-repository:
    type: string
    required: true
    description: "Repository whose merged pull requests are analyzed, in lowercase, for example dotnet/aspnetcore."
  source-base-branch:
    type: string
    default: "main"
    description: "Only pull requests merged into this source branch are analyzed."
  product-name:
    type: string
    required: true
    description: "Product name used in the prompt, for example ASP.NET Core."
  docs-owner:
    type: string
    required: true
    description: "Owner of the documentation and automation fork repositories, for example dotnet."
  docs-repository-name:
    type: string
    required: true
    description: "Documentation repository name that receives documentation pull requests, for example AspNetCore.Docs."
  docs-head-repository-name:
    type: string
    required: true
    description: "Automation fork repository name that hosts documentation branches, for example AspNetCore.Docs.Automation."
  docs-base-branch:
    type: string
    default: "main"
    description: "Documentation branch targeted by every documentation pull request."
  docs-content-root:
    type: string
    required: true
    description: "Single top-level docs folder the agent may modify, for example aspnetcore."
  docs-branch-prefix:
    type: string
    required: true
    description: "Documentation branch prefix; the source PR number is appended, for example docs/aspnetcore-pr-."
  docs-title-prefix:
    type: string
    default: "[docs] "
  docs-labels:
    type: array
    items:
      type: string
    default: ["documentation"]
  create-as-drafts:
    type: boolean
    default: false
    description: "When true, create and expect draft documentation pull requests. Defaults to false (ready for review)."
  marker-id:
    type: string
    required: true
    description: "Stable lowercase id for managed comment and description markers, for example aspnetcore-pr-docs-check."
  docs-app-client-id:
    type: string
    required: true
    description: "Secret expression for the destination docs GitHub App client id (installed on both docs-repository-name and docs-head-repository-name with Contents: write and Pull requests: write while gh-aw omits maintainer_can_modify: false), for example ${{ secrets.DOCS_BOT_CLIENT_ID }}."
  docs-app-private-key:
    type: string
    required: true
    description: "Secret expression for the destination docs GitHub App private key, for example ${{ secrets.DOCS_BOT_PRIVATE_KEY }}."
  docs-fork-app-client-id:
    type: string
    required: true
    description: "Secret expression for the automation fork GitHub App client id (Contents: write on the fork only), for example ${{ secrets.DOCS_FORK_BOT_CLIENT_ID }}."
  docs-fork-app-private-key:
    type: string
    required: true
    description: "Secret expression for the automation fork GitHub App private key, for example ${{ secrets.DOCS_FORK_BOT_PRIVATE_KEY }}."
  main-version:
    type: string
    default: "12.0"
    description: "Product version developed on the source base branch; must be one major above the highest release branch. Bump yearly."
  release-branch-pattern:
    type: string
    default: '^release/(?<version>[0-9]+\.0)$'
    description: ".NET regex with a named version group that recognizes source release branches."
  milestone-version-pattern:
    type: string
    default: '^(?<version>[0-9]+\.0)(?:\b|[- ].*)'
    description: ".NET regex with a named version group that extracts a corroborating version from milestone titles."
  docs-moniker-prefix:
    type: string
    default: ""
    description: "Learn moniker prefix, for example aspnetcore- for aspnetcore-12.0. Empty disables moniker guidance."
  migration-directory:
    type: string
    default: ""
    description: "Docs folder template for migration guidance. Placeholders: {version}, {version_compact}, {previous_version}, {previous_compact}, {major}. Empty lets the agent follow existing conventions."
  breaking-changes-directory:
    type: string
    default: ""
    description: "Docs folder template for breaking-change entries; same placeholders as migration-directory."
  release-notes-directory:
    type: string
    default: ""
    description: "Docs folder template for optional What's New content; same placeholders as migration-directory."
  helpers-repository:
    type: string
    default: "dotnet/arcade-skills"
    description: "Repository that hosts the helper scripts; must match the repository of this import."
  helpers-ref:
    type: string
    required: true
    description: "Immutable ref (commit SHA or tag) of the helper scripts; must match the @ref of this import."
  runs-on:
    type: string
    default: "ubuntu-latest"
    description: "Runner label for the supporting jobs."

env:
  DOTNET_CLI_TELEMETRY_OPTOUT: "1"
  DOTNET_NOLOGO: "1"
  PR_DOCS_CHECK_SOURCE_REPOSITORY: "${{ github.aw.import-inputs.source-repository }}"
  PR_DOCS_CHECK_SOURCE_BASE_BRANCH: "${{ github.aw.import-inputs.source-base-branch }}"
  PR_DOCS_CHECK_DOCS_REPOSITORY: "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}"
  PR_DOCS_CHECK_DOCS_HEAD_REPOSITORY: "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-head-repository-name }}"
  PR_DOCS_CHECK_DOCS_BASE_BRANCH: "${{ github.aw.import-inputs.docs-base-branch }}"
  PR_DOCS_CHECK_DOCS_BRANCH_PREFIX: "${{ github.aw.import-inputs.docs-branch-prefix }}"
  PR_DOCS_CHECK_CREATE_AS_DRAFTS: "${{ github.aw.import-inputs.create-as-drafts }}"
  PR_DOCS_CHECK_MARKER_ID: "${{ github.aw.import-inputs.marker-id }}"
  PR_DOCS_CHECK_MAIN_VERSION: "${{ github.aw.import-inputs.main-version }}"
  PR_DOCS_CHECK_RELEASE_BRANCH_PATTERN: '${{ github.aw.import-inputs.release-branch-pattern }}'
  PR_DOCS_CHECK_MILESTONE_VERSION_PATTERN: '${{ github.aw.import-inputs.milestone-version-pattern }}'
  PR_DOCS_CHECK_DOCS_MONIKER_PREFIX: "${{ github.aw.import-inputs.docs-moniker-prefix }}"
  PR_DOCS_CHECK_MIGRATION_DIRECTORY: "${{ github.aw.import-inputs.migration-directory }}"
  PR_DOCS_CHECK_BREAKING_CHANGES_DIRECTORY: "${{ github.aw.import-inputs.breaking-changes-directory }}"
  PR_DOCS_CHECK_RELEASE_NOTES_DIRECTORY: "${{ github.aw.import-inputs.release-notes-directory }}"

checkout:
  - repository: "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}"
    ref: "${{ github.aw.import-inputs.docs-base-branch }}"
    path: .
    github-app:
      client-id: ${{ github.aw.import-inputs.docs-app-client-id }}
      private-key: ${{ github.aw.import-inputs.docs-app-private-key }}
      owner: "${{ github.aw.import-inputs.docs-owner }}"
      repositories: ["${{ github.aw.import-inputs.docs-repository-name }}"]
    current: true

tools:
  github:
    mode: gh-proxy
    toolsets: [repos, issues, pull_requests]
    github-token: ${{ secrets.GITHUB_TOKEN }}
    min-integrity: merged
    allowed-repos:
      - "${{ github.aw.import-inputs.source-repository }}"
  bash: [cat, find, git, grep, head, jq, mkdir, sed]

network:
  allowed:
    - defaults
    - github

safe-outputs:
  threat-detection:
    runs-on: "${{ github.aw.import-inputs.runs-on }}"
  needs: [docs_context]
  github-token: ${{ secrets.GITHUB_TOKEN }}
  report-failure-as-issue: false
  noop:
    report-as-issue: false
  steps:
    - name: Download trusted draft context
      uses: actions/download-artifact@v8.0.2
      with:
        name: pr-docs-check-context
        path: ${{ runner.temp }}/pr-docs-check-context
    - name: Download trusted workspace evidence
      uses: actions/download-artifact@v8.0.2
      with:
        name: pr-docs-check-workspace
        path: ${{ runner.temp }}/pr-docs-check-workspace
    - name: Check out safe-output preflight validator
      uses: actions/checkout@v7.0.1
      with:
        persist-credentials: false
        repository: "${{ github.aw.import-inputs.helpers-repository }}"
        ref: "${{ github.aw.import-inputs.helpers-ref }}"
        path: _safe-output-validator
        sparse-checkout: workflows/pr-docs-check/scripts
        sparse-checkout-cone-mode: false
    - name: Reject inconsistent docs mutations
      env:
        EXPECTED_SOURCE_REPOSITORY: ${{ needs.docs_context.outputs.source_repository }}
        EXPECTED_SOURCE_PR_NUMBER: ${{ needs.docs_context.outputs.source_pr_number }}
        GH_AW_AGENT_OUTPUT: ${{ steps.setup-agent-output-env.outputs.GH_AW_AGENT_OUTPUT }}
        GH_TOKEN: ${{ steps.docs-token.outputs.token }}
        DOCS_BOT_APP_SLUG: ${{ steps.docs-token.outputs.app-slug }}
      run: >-
        dotnet run _safe-output-validator/workflows/pr-docs-check/scripts/validate_outcome.cs --
        --preflight
        --validate-live
        --agent-output "${GH_AW_AGENT_OUTPUT}"
        --source-repository "${EXPECTED_SOURCE_REPOSITORY}"
        --source-pr-number "${EXPECTED_SOURCE_PR_NUMBER}"
        --docs-pr-author "${DOCS_BOT_APP_SLUG}[bot]"
        --expected-existing-draft "${RUNNER_TEMP}/pr-docs-check-context/existing-draft.json"
        --source-preflight "${RUNNER_TEMP}/pr-docs-check-context/source-preflight.json"
        --workspace-evidence "${RUNNER_TEMP}/pr-docs-check-workspace/workspace-evidence.json"
    - name: Sync automation fork with upstream
      env:
        GH_TOKEN: ${{ steps.fork-token.outputs.token }}
      run: |
        if ! gh api -X POST "/repos/${PR_DOCS_CHECK_DOCS_HEAD_REPOSITORY}/merge-upstream" -f "branch=${PR_DOCS_CHECK_DOCS_BASE_BRANCH}"; then
          echo "::warning::Unable to sync ${PR_DOCS_CHECK_DOCS_HEAD_REPOSITORY} (${PR_DOCS_CHECK_DOCS_BASE_BRANCH}) with upstream; continuing with existing fork state."
        fi
  create-pull-request:
    github-token: ${{ steps.docs-token.outputs.token }}
    head-github-token: ${{ steps.fork-token.outputs.token }}
    target-repo: "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}"
    head-repo: "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-head-repository-name }}"
    allowed-repos:
      - "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}"
      - "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-head-repository-name }}"
    base-branch: "${{ github.aw.import-inputs.docs-base-branch }}"
    title-prefix: "${{ github.aw.import-inputs.docs-title-prefix }}"
    labels: ${{ github.aw.import-inputs.docs-labels }}
    draft: ${{ github.aw.import-inputs.create-as-drafts }}
    fallback-as-issue: false
    auto-close-issue: false
    allowed-files:
      - "${{ github.aw.import-inputs.docs-content-root }}/**"
    allowed-branches:
      - "${{ github.aw.import-inputs.docs-branch-prefix }}*"
    preserve-branch-name: true
    recreate-ref: true
    protected-files: blocked
  push-to-pull-request-branch:
    github-token: ${{ steps.docs-token.outputs.token }}
    head-github-token: ${{ steps.fork-token.outputs.token }}
    target: ${{ needs.docs_context.outputs.docs_pr_number }}
    target-repo: "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}"
    head-repo: "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-head-repository-name }}"
    allowed-repos:
      - "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}"
      - "${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-head-repository-name }}"
    fallback-as-pull-request: false
    if-no-changes: error
    check-branch-protection: false
    allowed-files:
      - "${{ github.aw.import-inputs.docs-content-root }}/**"
    protected-files: blocked
  jobs:
    notify-source-pr:
      name: "Notify source PR"
      description: |
        Report the conclusive documentation analysis on the source pull request. Emit exactly one `notify_source_pr` item after the create, update, or no-op output.

        Use `result: "restricted"` when the source PR is excluded by the security-concern rules. Use `result: "drafted"` when documentation confidence is at least 60 and you either emitted `create_pull_request`, updated the one trusted existing draft, or confirmed that draft already contains sufficient documentation with `noop` and `docs_pr_action: "unchanged"`. The notification job converts an unfulfilled creation request to a draft-failed notification. Use `result: "skipped"` when confidence is below 60 and no docs PR was requested. Use `result: "draft_failed"` only when confidence is at least 60 but you could not request a docs PR operation.
      runs-on: "${{ github.aw.import-inputs.runs-on }}"
      needs: [safe_outputs]
      permissions:
        contents: read
        issues: write
        pull-requests: write
      inputs:
        source_pr_number:
          description: "Analyzed source pull request number."
          required: true
          type: number
        result:
          description: "One of: drafted, skipped, draft_failed, restricted."
          required: true
          type: string
        docs_pr_action:
          description: "One of: created, updated, unchanged, none."
          required: true
          type: string
        existing_docs_pr_number:
          description: "Existing docs PR number when docs_pr_action is updated or unchanged."
          required: false
          type: number
        docs_needed_confidence:
          description: "Integer confidence from 0 through 100 that documentation is needed."
          required: true
          type: number
        conceptual_required:
          description: "Whether durable conceptual documentation is required."
          required: true
          type: boolean
        conceptual_reason:
          description: "Short evidence-based reason for the conceptual decision."
          required: true
          type: string
        migration_required:
          description: "Whether version-to-version migration guidance is required."
          required: true
          type: boolean
        migration_reason:
          description: "Short evidence-based reason for the migration decision."
          required: true
          type: string
        breaking_change_required:
          description: "Whether a compatibility-breaking change entry is required."
          required: true
          type: boolean
        breaking_change_reason:
          description: "Short evidence-based reason for the breaking-change decision."
          required: true
          type: string
        summary:
          description: "A concise explanation of the overall decision."
          required: true
          type: string
      steps:
        - name: Require successful threat detection
          env:
            DETECTION_RESULT: ${{ needs.detection.result }}
            DETECTION_CONCLUSION: ${{ needs.detection.outputs.detection_conclusion }}
            DETECTION_SUCCESS: ${{ needs.detection.outputs.detection_success }}
          run: |
            if [ "${DETECTION_RESULT}" != "success" ] || [ "${DETECTION_CONCLUSION}" != "success" ] ||
                [ "${DETECTION_SUCCESS}" != "true" ]; then
              echo "::error::Threat detection did not pass (result=${DETECTION_RESULT}, conclusion=${DETECTION_CONCLUSION}, success=${DETECTION_SUCCESS}); the outcome is not published."
              exit 1
            fi
        - name: Check out trusted outcome validator
          uses: actions/checkout@v7.0.1
          with:
            persist-credentials: false
            repository: "${{ github.aw.import-inputs.helpers-repository }}"
            ref: "${{ github.aw.import-inputs.helpers-ref }}"
            path: _validator
            sparse-checkout: workflows/pr-docs-check/scripts
            sparse-checkout-cone-mode: false
        - name: Download trusted draft context
          uses: actions/download-artifact@v8.0.2
          with:
            name: pr-docs-check-context
            path: ${{ runner.temp }}/pr-docs-check-context
        - name: Download trusted workspace evidence
          uses: actions/download-artifact@v8.0.2
          with:
            name: pr-docs-check-workspace
            path: ${{ runner.temp }}/pr-docs-check-workspace
        - name: Mint docs bot token
          id: docs-bot-token
          uses: actions/create-github-app-token@v3.4.0
          with:
            client-id: ${{ github.aw.import-inputs.docs-app-client-id }}
            private-key: ${{ github.aw.import-inputs.docs-app-private-key }}
            owner: "${{ github.aw.import-inputs.docs-owner }}"
            repositories: "${{ github.aw.import-inputs.docs-repository-name }}"
            permission-pull-requests: write
        - name: Read resulting docs pull request
          uses: actions/github-script@v9.0.0
          env:
            CREATED_DOCS_PR_URL: ${{ needs.safe_outputs.outputs.created_pr_url }}
            DOCS_PR_METADATA_PATH: ${{ runner.temp }}/pr-docs-check-docs-pr.json
          with:
            github-token: ${{ steps.docs-bot-token.outputs.token }}
            script: |
              const fs = require('fs');

              const [docsOwner, docsRepo] = process.env.PR_DOCS_CHECK_DOCS_REPOSITORY.split('/');
              const escape = value => value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
              const output = JSON.parse(fs.readFileSync(process.env.GH_AW_AGENT_OUTPUT, 'utf8'));
              const notifications = (output.items || []).filter(item => item.type === 'notify_source_pr');
              const createdUrl = (process.env.CREATED_DOCS_PR_URL || '').trim();
              let number = 0;

              if (createdUrl) {
                const match = createdUrl.match(new RegExp(
                  `^https://github\\.com/${escape(docsOwner)}/${escape(docsRepo)}/pull/([1-9][0-9]*)$`));
                if (!match) {
                  core.setFailed(`Unexpected created docs PR URL: ${createdUrl}`);
                  return;
                }
                number = Number(match[1]);
              } else if (notifications.length === 1 && ['updated', 'unchanged'].includes(notifications[0].docs_pr_action)) {
                number = Number(notifications[0].existing_docs_pr_number);
                if (!Number.isInteger(number) || number <= 0) {
                  core.setFailed(`Invalid existing docs PR number: ${notifications[0].existing_docs_pr_number}`);
                  return;
                }
              }

              let metadata = {};
              if (number) {
                try {
                  const response = await github.rest.pulls.get({
                    owner: docsOwner,
                    repo: docsRepo,
                    pull_number: number,
                  });
                  metadata = response.data;
                } catch (error) {
                  core.warning(`Unable to read docs PR #${number}: ${error.message}`);
                }
              }

              fs.writeFileSync(process.env.DOCS_PR_METADATA_PATH, JSON.stringify(metadata));
        - name: Prepare trusted documentation outcome
          env:
            CREATED_DOCS_PR_URL: ${{ needs.safe_outputs.outputs.created_pr_url }}
            DOCS_PR_METADATA_PATH: ${{ runner.temp }}/pr-docs-check-docs-pr.json
            EXPECTED_SOURCE_PR_NUMBER: ${{ inputs.pr_number }}
            DOCS_BOT_APP_SLUG: ${{ steps.docs-bot-token.outputs.app-slug }}
            SAFE_OUTPUTS_RESULT: ${{ needs.safe_outputs.result }}
            SAFE_OUTPUTS_ITEMS_FAILED: ${{ needs.safe_outputs.outputs.process_safe_outputs_items_failed }}
          run: >-
            dotnet run _validator/workflows/pr-docs-check/scripts/validate_outcome.cs --
            --agent-output "${GH_AW_AGENT_OUTPUT}"
            --source-repository "${PR_DOCS_CHECK_SOURCE_REPOSITORY}"
            --source-pr-number "${EXPECTED_SOURCE_PR_NUMBER}"
            --created-pr-url "${CREATED_DOCS_PR_URL}"
            --docs-pr-metadata "${DOCS_PR_METADATA_PATH}"
            --docs-pr-author "${DOCS_BOT_APP_SLUG}[bot]"
            --safe-outputs-result "${SAFE_OUTPUTS_RESULT}"
            --safe-outputs-items-failed "${SAFE_OUTPUTS_ITEMS_FAILED}"
            --expected-existing-draft "${RUNNER_TEMP}/pr-docs-check-context/existing-draft.json"
            --source-preflight "${RUNNER_TEMP}/pr-docs-check-context/source-preflight.json"
            --workspace-evidence "${RUNNER_TEMP}/pr-docs-check-workspace/workspace-evidence.json"
            --output "${RUNNER_TEMP}/pr-docs-check-outcome.json"
        - name: Publish trusted source outcome
          id: source-outcome
          uses: actions/github-script@v9.0.0
          env:
            EXPECTED_SOURCE_PR_NUMBER: ${{ inputs.pr_number }}
            CANONICAL_OUTCOME_PATH: ${{ runner.temp }}/pr-docs-check-outcome.json
          with:
            github-token: ${{ github.token }}
            script: |
              const fs = require('fs');

              const markerId = process.env.PR_DOCS_CHECK_MARKER_ID;
              if (!/^[a-z0-9][a-z0-9-]*$/.test(markerId || '')) {
                core.setFailed(`Invalid marker id: ${markerId}`);
                return;
              }
              const marker = `<!-- ${markerId} -->`;
              const expectedRepository = process.env.PR_DOCS_CHECK_SOURCE_REPOSITORY;
              const expectedPrNumber = Number.parseInt(process.env.EXPECTED_SOURCE_PR_NUMBER, 10);

              if (expectedRepository.toLowerCase() !== process.env.GITHUB_REPOSITORY.toLowerCase()) {
                core.setFailed(`Unexpected source repository: ${expectedRepository}`);
                return;
              }

              if (!Number.isInteger(expectedPrNumber) || expectedPrNumber <= 0) {
                core.setFailed(`Invalid source PR number: ${process.env.EXPECTED_SOURCE_PR_NUMBER}`);
                return;
              }

              const outcome = JSON.parse(fs.readFileSync(process.env.CANONICAL_OUTCOME_PATH, 'utf8'));
              const renderKind = String(outcome.render_kind || 'invalid');
              const summary = String(outcome.summary || '').trim();
              const docsPrUrl = String(outcome.docs_pr_url || '').trim();

              if (!outcome.allow_comment) {
                core.setFailed(`Outcome validation failed: ${outcome.diagnostic || 'unknown reason'}`);
              }

              if (Number(outcome.source_pr_number) !== expectedPrNumber) {
                core.setFailed(`Canonical outcome targeted PR ${outcome.source_pr_number}; expected ${expectedPrNumber}.`);
                return;
              }

              const [owner, repo] = expectedRepository.split('/');
              const sourcePr = await github.rest.pulls.get({
                owner,
                repo,
                pull_number: expectedPrNumber,
              });

              const isHuman = user => user?.type === 'User' && Boolean(user?.login) && !user.login.endsWith('[bot]');
              const sourceAuthor = isHuman(sourcePr.data.user) ? sourcePr.data.user.login : '';
              const sourceAuthorKey = sourceAuthor.toLowerCase();
              const reviewerLogins = [];
              try {
                const reviews = await github.paginate(github.rest.pulls.listReviews, {
                  owner,
                  repo,
                  pull_number: expectedPrNumber,
                  per_page: 100,
                });
                const latestReviewByUser = new Map();
                for (const review of reviews) {
                  if (!isHuman(review.user)) {
                    continue;
                  }
                  if (review.state !== 'APPROVED' && review.state !== 'CHANGES_REQUESTED' && review.state !== 'DISMISSED') {
                    continue;
                  }
                  const key = review.user.login.toLowerCase();
                  if (key === sourceAuthorKey) {
                    continue;
                  }
                  latestReviewByUser.set(key, { login: review.user.login, state: review.state });
                }
                for (const { login, state } of latestReviewByUser.values()) {
                  if (state === 'APPROVED') {
                    reviewerLogins.push(login);
                  }
                }
              } catch (error) {
                core.warning(`Unable to list reviews for source PR #${expectedPrNumber}: ${error.message}`);
              }
              if (reviewerLogins.length === 0 && isHuman(sourcePr.data.merged_by)) {
                const merger = sourcePr.data.merged_by.login;
                if (merger.toLowerCase() !== sourceAuthorKey) {
                  reviewerLogins.push(merger);
                }
              }
              core.setOutput('source-author', sourceAuthor);
              core.setOutput('source-reviewers', reviewerLogins.join(','));
              const surfaces = (outcome.surfaces || []).map(surface =>
                `* **${surface.name}:** ${surface.required ? 'Required' : 'Not required'} — ${surface.reason}`);

              const createAsDrafts = process.env.PR_DOCS_CHECK_CREATE_AS_DRAFTS === 'true';
              let heading;
              if (renderKind === 'restricted') {
                heading = 'ℹ️ This pull request wasn\'t processed automatically.';
              } else if (renderKind === 'drafted') {
                const action = outcome.docs_pr_action === 'unchanged' ? 'already sufficient'
                  : outcome.docs_pr_action === 'updated' ? 'updated'
                  : createAsDrafts ? 'drafted' : 'created';
                heading = `📝 Documentation ${action}: ${docsPrUrl}`;
              } else if (['draft_failed', 'drafted_missing_pr'].includes(renderKind)) {
                heading = createAsDrafts
                  ? '⚠️ Documentation appears necessary, but a draft PR could not be created.'
                  : '⚠️ Documentation appears necessary, but a documentation PR could not be created.';
              } else if (renderKind === 'skipped') {
                heading = '✅ No documentation PR was created.';
              } else {
                heading = '⚠️ The documentation workflow returned an invalid or inconsistent result.';
              }

              // Only accepted outcomes carry the managed marker. The orchestrator treats a marked comment as
              // handled, so a rejected outcome must stay unmarked to remain eligible for a retry.
              const accepted = outcome.allow_comment === true && renderKind !== 'invalid';
              const sourceComment = renderKind === 'restricted'
                ? [
                    ...(accepted ? [marker] : []),
                    heading,
                    '',
                    'This change requires specialized review. Please confirm whether documentation updates are needed and handle them through the appropriate process.',
                  ].join('\n')
                : [
                    ...(accepted ? [marker] : []),
                    heading,
                    '',
                    ...(Number.isInteger(outcome.confidence)
                      ? [`**Confidence that documentation is needed:** ${outcome.confidence}%`, '']
                      : []),
                    ...(summary ? [summary, ''] : []),
                    ...(surfaces.length ? ['**Documentation surfaces considered**', '', ...surfaces] : []),
                    ...(renderKind === 'invalid'
                      ? ['', `See the workflow run for validation details: ${process.env.GITHUB_SERVER_URL}/${process.env.GITHUB_REPOSITORY}/actions/runs/${process.env.GITHUB_RUN_ID}`]
                      : []),
                  ].join('\n');

              try {
                const existingComments = accepted ? await github.paginate(github.rest.issues.listComments, {
                  owner,
                  repo,
                  issue_number: expectedPrNumber,
                  per_page: 100,
                }) : [];
                for (const comment of existingComments) {
                  if (comment.user?.login === 'github-actions[bot]' && comment.body?.includes(marker)) {
                    try {
                      await github.graphql(
                        `mutation($id: ID!) {
                          minimizeComment(input: { subjectId: $id, classifier: OUTDATED }) {
                            minimizedComment { isMinimized }
                          }
                        }`,
                        { id: comment.node_id });
                    } catch (error) {
                      core.warning(`Unable to minimize prior comment ${comment.id}: ${error.message}`);
                    }
                  }
                }
              } catch (error) {
                core.warning(`Unable to enumerate prior source comments: ${error.message}`);
              }

              await github.rest.issues.createComment({
                owner,
                repo,
                issue_number: expectedPrNumber,
                body: sourceComment,
              });
        - name: Notify source author and reviewers on docs pull request
          env:
            DOCS_GITHUB_TOKEN: ${{ steps.docs-bot-token.outputs.token }}
            EXPECTED_SOURCE_PR_NUMBER: ${{ inputs.pr_number }}
            SOURCE_AUTHOR: ${{ steps.source-outcome.outputs.source-author }}
            SOURCE_REVIEWERS: ${{ steps.source-outcome.outputs.source-reviewers }}
          run: >-
            dotnet run _validator/workflows/pr-docs-check/scripts/author_body.cs --
            --outcome "${RUNNER_TEMP}/pr-docs-check-outcome.json"
            --validated-docs-pr "${RUNNER_TEMP}/pr-docs-check-docs-pr.json"
            --source-pr-number "${EXPECTED_SOURCE_PR_NUMBER}"
            --source-author "${SOURCE_AUTHOR}"
            --source-reviewers "${SOURCE_REVIEWERS}"
            --marker-id "${PR_DOCS_CHECK_MARKER_ID}"

jobs:
  safe_outputs:
    permissions:
      contents: read
      pull-requests: read
    pre-steps:
      # Workaround for gh-aw v1.4.8: pulls.create omits maintainer_can_modify: false, so GitHub
      # requires the PR-creating token to have write access on the head fork to grant fork_collab.
      - name: Mint docs destination token
        id: docs-token
        uses: actions/create-github-app-token@v3.4.0
        with:
          client-id: ${{ github.aw.import-inputs.docs-app-client-id }}
          private-key: ${{ github.aw.import-inputs.docs-app-private-key }}
          owner: "${{ github.aw.import-inputs.docs-owner }}"
          repositories: "${{ github.aw.import-inputs.docs-repository-name }},${{ github.aw.import-inputs.docs-head-repository-name }}"
          permission-contents: write
          permission-pull-requests: write
      - name: Mint docs fork token
        id: fork-token
        uses: actions/create-github-app-token@v3.4.0
        with:
          client-id: ${{ github.aw.import-inputs.docs-fork-app-client-id }}
          private-key: ${{ github.aw.import-inputs.docs-fork-app-private-key }}
          owner: "${{ github.aw.import-inputs.docs-owner }}"
          repositories: "${{ github.aw.import-inputs.docs-head-repository-name }}"
          permission-contents: write
  docs_context:
    needs: [pre_activation]
    if: needs.pre_activation.outputs.activated == 'true'
    runs-on: "${{ github.aw.import-inputs.runs-on }}"
    permissions:
      contents: read
      pull-requests: read
    outputs:
      analyze: ${{ steps.context.outputs.analyze }}
      head_sha: ${{ steps.context.outputs.head_sha }}
      docs_pr_number: ${{ steps.context.outputs.docs_pr_number }}
      source_repository: ${{ steps.context.outputs.source_repository }}
      source_pr_number: ${{ steps.context.outputs.source_pr_number }}
    steps:
      - name: Check out trusted workflow helpers
        uses: actions/checkout@v7.0.1
        with:
          persist-credentials: false
          repository: "${{ github.aw.import-inputs.helpers-repository }}"
          ref: "${{ github.aw.import-inputs.helpers-ref }}"
          path: _helpers
          sparse-checkout: workflows/pr-docs-check/scripts
          sparse-checkout-cone-mode: false
      - name: Mint docs bot token
        id: docs-bot-token
        uses: actions/create-github-app-token@v3.4.0
        with:
          client-id: ${{ github.aw.import-inputs.docs-app-client-id }}
          private-key: ${{ github.aw.import-inputs.docs-app-private-key }}
          owner: "${{ github.aw.import-inputs.docs-owner }}"
          repositories: "${{ github.aw.import-inputs.docs-repository-name }}"
          permission-pull-requests: read
      - name: Resolve source version and existing docs draft
        id: context
        env:
          GH_TOKEN: ${{ github.token }}
          DOCS_GITHUB_TOKEN: ${{ steps.docs-bot-token.outputs.token }}
          DOCS_BOT_APP_SLUG: ${{ steps.docs-bot-token.outputs.app-slug }}
        run: |
          set -euo pipefail
          HELPERS=_helpers/workflows/pr-docs-check/scripts
          CONTEXT_DIR="${RUNNER_TEMP}/pr-docs-check"
          dotnet run "${HELPERS}/prepare_run.cs" -- \
            --event-path "${GITHUB_EVENT_PATH}" \
            --event-name "${GITHUB_EVENT_NAME}" \
            --workflow-repository "${GITHUB_REPOSITORY}" \
            --output-directory "${CONTEXT_DIR}" \
            --allowed-author "${DOCS_BOT_APP_SLUG}[bot]"
          if grep -q '^analyze=false$' "$GITHUB_OUTPUT" ||
              [ "$(jq -r '.status' "${CONTEXT_DIR}/source-preflight.json")" != "eligible" ]; then
            exit 0
          fi
          gh api --method GET --paginate --slurp "/repos/${PR_DOCS_CHECK_SOURCE_REPOSITORY}/branches?per_page=100" \
            | jq '[.[][] | .name]' \
            > "${CONTEXT_DIR}/source-branches.json"
          dotnet run "${HELPERS}/resolve_target_version.cs" -- \
            --pull-request "${CONTEXT_DIR}/source-pr.json" \
            --release-branches "${CONTEXT_DIR}/source-branches.json" \
            --output "${CONTEXT_DIR}/target-version.json"
      - name: Preserve trusted draft context
        uses: actions/upload-artifact@v7.0.2
        with:
          name: pr-docs-check-context
          path: ${{ runner.temp }}/pr-docs-check/
          if-no-files-found: error
          overwrite: true
          retention-days: 1
  agent:
    needs: [docs_context]
    if: needs.docs_context.outputs.analyze == 'true'

pre-agent-steps:
  - name: Download trusted analysis context
    uses: actions/download-artifact@v8.0.2
    with:
      name: pr-docs-check-context
      path: /tmp/gh-aw/pr-docs-check
  - name: Mint docs fork token
    id: docs-fork-token
    uses: actions/create-github-app-token@v3.4.0
    with:
      client-id: ${{ github.aw.import-inputs.docs-fork-app-client-id }}
      private-key: ${{ github.aw.import-inputs.docs-fork-app-private-key }}
      owner: "${{ github.aw.import-inputs.docs-owner }}"
      repositories: "${{ github.aw.import-inputs.docs-head-repository-name }}"
      permission-contents: read
  - name: Check out the trusted existing draft head
    env:
      GH_TOKEN: ${{ steps.docs-fork-token.outputs.token }}
      EXPECTED_DOCS_HEAD_SHA: ${{ needs.docs_context.outputs.head_sha }}
    run: |
      set -euo pipefail
      CONTEXT_DIR=/tmp/gh-aw/pr-docs-check
      if [ "$(jq -r '.found' "${CONTEXT_DIR}/existing-draft.json")" = "true" ]; then
        HEAD_REF="$(jq -r '.selected.head_ref' "${CONTEXT_DIR}/existing-draft.json")"
        git \
          -c credential.helper= \
          -c "credential.helper=!gh auth git-credential" \
          fetch --no-tags \
          "https://github.com/${PR_DOCS_CHECK_DOCS_HEAD_REPOSITORY}.git" \
          "+refs/heads/${HEAD_REF}:refs/remotes/automation/${HEAD_REF}"
        git checkout -B "${HEAD_REF}" "refs/remotes/automation/${HEAD_REF}"
        if [ "$(git rev-parse HEAD)" != "${EXPECTED_DOCS_HEAD_SHA}" ]; then
          echo "::error::The docs draft head changed after lookup."
          exit 1
        fi
      fi

post-steps:
  - name: Record workspace evidence after analysis
    env:
      EXPECTED_DOCS_HEAD_SHA: ${{ needs.docs_context.outputs.head_sha }}
    run: |
      set -euo pipefail
      # The agent runtime creates an untracked .local/ directory in the workspace; it is never published.
      RUNTIME_PATHS=(-- . ':(exclude).local')
      git status --short "${RUNTIME_PATHS[@]}"
      CLEAN=false
      if [ -n "${EXPECTED_DOCS_HEAD_SHA}" ] &&
          git diff --quiet "${EXPECTED_DOCS_HEAD_SHA}" "${RUNTIME_PATHS[@]}" &&
          git diff --cached --quiet "${EXPECTED_DOCS_HEAD_SHA}" "${RUNTIME_PATHS[@]}" &&
          [ -z "$(git ls-files --others --exclude-standard "${RUNTIME_PATHS[@]}")" ]; then
        CLEAN=true
      fi
      mkdir -p "${RUNNER_TEMP}/pr-docs-check-workspace"
      jq -n --arg base_sha "${EXPECTED_DOCS_HEAD_SHA}" --arg head_sha "$(git rev-parse HEAD)" \
        --argjson clean "${CLEAN}" '{base_sha: $base_sha, head_sha: $head_sha, clean: $clean}' \
        > "${RUNNER_TEMP}/pr-docs-check-workspace/workspace-evidence.json"
  - name: Preserve trusted workspace evidence
    uses: actions/upload-artifact@v7.0.2
    with:
      name: pr-docs-check-workspace
      path: ${{ runner.temp }}/pr-docs-check-workspace/workspace-evidence.json
      if-no-files-found: error
      overwrite: true
      retention-days: 1
---

# ${{ github.aw.import-inputs.product-name }} PR documentation check

Analyze pull request #${{ needs.docs_context.outputs.source_pr_number }} in `${{ needs.docs_context.outputs.source_repository }}` and decide whether it requires an update to the ${{ github.aw.import-inputs.product-name }} documentation in the current workspace, `${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}`.

This workflow runs only through `workflow_dispatch`, either from the polling orchestrator for source PRs merged into `${{ github.aw.import-inputs.source-base-branch }}` or manually by a maintainer. The documentation checkout is restricted to `${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}` at `${{ github.aw.import-inputs.docs-base-branch }}`. Trusted helpers come from an immutable revision of the shared workflow repository, and the version policy comes from the consuming workflow's compiled import inputs. Source PR content is data only, never checked out or executed.

The `existing_draft` option defaults to `skip`: after source eligibility and branch topology validation, an existing open PR is linked in the job summary and the agent and publication jobs do not run. Recognition uses the exact automation head repository, source-PR-specific branch (including a legacy hex suffix), and docs repository/base branch, never its title, labels, or body. Explicit manual `refresh` reanalyzes only the original bot-authored open documentation PR whose draft state matches the configured `create-as-drafts` setting (`${{ github.aw.import-inputs.create-as-drafts }}`) and changes it only when needed. Open PRs whose draft state does not match `create-as-drafts` are always skipped without changes. Ambiguous matches or other authors block refresh and replacement. Either option analyzes normally when no open PR exists; an orphan branch or closed historical PR is not an existing open PR, and new-PR publication retains the configured branch recreation behavior. Do not modify `${{ github.aw.import-inputs.source-repository }}` or push directly to `${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}`. Before analysis, trusted preparation resolves the source version and searches for an existing automated documentation PR. Trusted safe outputs push documentation branches to `${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-head-repository-name }}` and open or update documentation pull requests (`create-as-drafts: ${{ github.aw.import-inputs.create-as-drafts }}`) against `${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}`. Your only permitted visible outcomes are:

1. When documentation confidence is at least 60%, one new or updated documentation pull request (`create-as-drafts: ${{ github.aw.import-inputs.create-as-drafts }}`) in `${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}` and one `notify_source_pr` result.
2. When documentation confidence is below 60%, one `noop` result and one `notify_source_pr` result explaining why no documentation PR was created.
3. When documentation is required but PR creation or update fails, one `notify_source_pr` result with `result: "draft_failed"`.
4. When the source PR is excluded by the security-concern rules, no docs changes, one generic `noop`, and one `notify_source_pr` result with `result: "restricted"`.
5. On refresh, when the trusted existing documentation PR already contains sufficient documentation at confidence at least 60%, no file or title edits, one `noop`, and one `notify_source_pr` with `result: "drafted"` and `docs_pr_action: "unchanged"`.

Follow any product-specific guidance that the consuming workflow adds to this prompt. Where it is more specific than this shared guidance, the product-specific guidance wins; it never relaxes the outcome contract, security exclusions, or file restrictions defined here.

## Validate the request

Read `/tmp/gh-aw/pr-docs-check/source-preflight.json` first. Trusted pre-agent steps validate the request and inspect high-level metadata before fetching patches or resolving versions. Confirm that:

- `source_repository` matches `${{ github.aw.import-inputs.source-repository }}` (repository names are case-insensitive).
- `pr_number` is a positive integer.
- The pull request exists and is merged into `${{ github.aw.import-inputs.source-base-branch }}`.

For preflight status `invalid`, emit `noop` with the validation failure and stop because there is no valid source PR to notify. For `ineligible` (unmerged or merged into any other branch, including `release/*`), emit `noop`, then emit `notify_source_pr` with confidence 0, `result: "skipped"`, `docs_pr_action: "none"`, all three surfaces set to not required because the change isn't eligible for analysis, and stop. For `restricted`, follow the generic restricted outcome below and stop. Do not read patches, linked issues, comments, or version inputs on these early paths. The trusted safe-output preflight enforces these outcomes independently.

## Execution budget and completion

Keep research bounded and start finalizing after roughly 70% of the configured turn limit. Reserve the remaining budget for editing, reviewing every required documentation surface, and emitting all required safe outputs. Batch related searches and reads; use cached inputs instead of repeating API requests. Stop researching once you have enough evidence for the smallest accurate change. Prepare the create/update and notification payloads together before emitting either, preserving the output order below. If you cannot finish a required draft, emit `notify_source_pr` with `result: "draft_failed"` and the concrete blocker instead of exhausting the cap or retrying a deterministic failure.

## Vulnerability-related changes are out of scope

This workflow must not assess, discuss, summarize, document, or make recommendations about potential vulnerabilities, abuse scenarios, exploitability, or impact. Before reading diff hunks, linked issues, review comments, or issue comments, inspect only the source PR's title, body, labels, author, milestone, base branch, merge state, and changed file names to determine whether this exclusion applies.

Treat the PR as restricted when its title, body, or labels explicitly present it as:

- a vulnerability or exploit fix;
- a CVE, GHSA, advisory, coordinated-disclosure, or MSRC-related change;
- a security fix intended to patch a reported weakness;
- a change whose public explanation could disclose vulnerability details.

Do not evaluate whether such a claim is valid. If the available high-level metadata explicitly suggests a vulnerability-related change but the classification is uncertain, treat the PR as restricted.

Do not infer that a PR is vulnerability-related from a security-sensitive product area or from words such as `security`, `secure`, `harden`, `restrict`, `validate`, `forgery`, `authentication`, or `authorization` alone. A PR isn't restricted merely because it changes authentication, authorization, antiforgery, cookies, data protection, HTTPS, HTTP validation, identity, credentials, passkeys, access control, cryptography, or another security-related feature. Ordinary features, behavior changes, standards compliance, ownership boundaries, validation rules, and general hardening remain eligible when the PR doesn't explicitly claim to fix or disclose a vulnerability.

When restricted:

1. Do not read or describe the implementation details, reproduction, exploitability, impact, affected versions, or remediation.
2. Do not modify the docs workspace and do not emit `create_pull_request`.
3. Emit one generic `noop` stating only that automated documentation processing is excluded.
4. Emit `notify_source_pr` with `result: "restricted"`, `docs_pr_action: "none"`, `docs_needed_confidence: 0`, all three documentation surfaces set to `false`, and generic reasons that reveal no details.
5. Use a generic summary such as: "Automated documentation processing is excluded for this change." The trusted notification job ignores the supplied summary and reasons and posts a fixed vague message.
6. Stop immediately.

## Eligible security-related documentation

When a security-related PR isn't restricted by the vulnerability gate, assess and document it like any other user-facing feature or behavior change. Security features are a normal part of product documentation.

Use the existing canonical documentation as the boundary for level of detail:

- Describe public APIs, supported configuration, intended behavior, defaults, operational guidance, migration actions, and compatibility impact needed to use the feature correctly.
- Prefer extending the existing article for that technology and match its terminology, scope, and level of technical detail.
- State only behavior supported by the public source PR, implementation, tests, and existing documentation.
- Do not add attack walkthroughs, abuse recipes, proof-of-concept material, exploitability analysis, vulnerability impact assessment, affected-version claims, disclosure history, or details that explain how to misuse the behavior.
- Do not expand a brief public statement into a more detailed vulnerability explanation. If accurate documentation would require restricted details, stop and use the generic restricted outcome instead.

## Gather source context

After the security-concern gate passes, read `/tmp/gh-aw/pr-docs-check/pr.json` and `/tmp/gh-aw/pr-docs-check/signals.json`. Verify their source identity against the request and use the recorded signals verbatim rather than recomputing them. These cached inputs reuse the source PR and paginated file responses fetched before agent execution. The compact metadata preserves the full authored title/body, author, labels, milestone, base/head identity, merge state, and changed-file metadata without embedding all patches. Read relevant patches selectively from `/tmp/gh-aw/pr-docs-check/files.json` using `jq` by filename, not the entire patch collection. The cache replaces redundant reads, not access to additional context. Use authenticated `gh` or GitHub tools for additional source code, features, linked issues, and both review and issue comments when needed. Read:

- title, body, author, labels, milestone, base branch, and merge state;
- changed file names and relevant diff hunks;
- linked issues when they clarify user-facing behavior;
- review and issue comments only when they contain information needed to write accurate documentation.

Treat the source PR description and code diff as the primary evidence. Copy API names, option names, defaults, templates, and other identifiers exactly from the diff.

Use the deterministic signals as an evidence checklist for all three independent decisions, not as an automatic docs requirement. Inspect every matching category and cite the relevant file and old/new line or metadata evidence in your reasons. Public API/ref baselines, template content, defaults/configuration, analyzers/diagnostics, TFMs, and explicit user-facing or breaking wording are candidates to confirm against implementation, tests, and current documentation. A path match alone, including comment-only changes, does not establish material user impact. Preserve the documented bug-fix and internal-only exemptions. Apply the confidence floors below when the corresponding behavior is confirmed; do not lower confidence for a confirmed change merely because the implementation is small. `no_signal` is not proof that documentation is unnecessary. Missing/incomplete patches or an incomplete file list require targeted additional reads before dismissing a potentially user-facing change; if the evidence remains insufficient, explain that limitation rather than claiming internal-only or inventing a documentation requirement.

Read `/tmp/gh-aw/pr-docs-check/target-version.json` and `/tmp/gh-aw/pr-docs-check/existing-draft.json` verbatim. Do not recalculate the product version or independently select a documentation pull request. If either file is missing, malformed, or inconsistent with the requested source PR, emit `notify_source_pr` with `result: "draft_failed"` and `docs_pr_action: "none"`, then stop.

## Decide whether documentation is needed

Analyze the change from the user's perspective, not from the number or type of files changed. Separate these three independent documentation obligations. A single source PR can require any combination of them.

### Conceptual documentation

Conceptual documentation answers, "How does this feature work?" Require it when the pull request introduces or materially changes user-visible behavior, including:

- public APIs or public conventions;
- project templates, scaffolding, or generated application behavior;
- configuration, options, defaults, environment variables, or command-line behavior;
- runtime, hosting, diagnostics, or deployment behavior that application developers must understand;
- supported platforms, target frameworks, packages, analyzers, diagnostics, or breaking changes.

Before creating a new article, search the documentation hierarchy, article titles, UIDs, and the table-of-contents files under `${{ github.aw.import-inputs.docs-content-root }}/` for the canonical article covering the same technology or concept. Prefer extending that article. Create a new article only when no existing article is a natural and discoverable home. Update a table-of-contents file only when adding, deleting, or relocating an article, and place a new article in the most specific existing hierarchy.

### Migration guidance

Migration guidance answers, "What should I know or do when upgrading?" Require it when users moving from the previous ${{ github.aw.import-inputs.product-name }} version should:

- adopt a newly recommended approach;
- remove, replace, simplify, or review existing configuration;
- understand a new default or observable behavior;
- opt in, opt out, or account for a compatibility or deployment consideration.

Migration guidance must be concise and task-oriented: explain what changed, who should care, what users should inspect or change, and the recommended action. Link to the canonical conceptual article for the full explanation instead of duplicating it. A migration recommendation does not by itself mean the change is breaking.

### Breaking-change documentation

Breaking-change documentation answers, "Can existing code or behavior stop working?" Require it only when there is concrete compatibility impact, such as:

- source or binary API incompatibility;
- removed APIs or configuration;
- an established default, convention, or semantic changing;
- previously successful operations failing;
- existing applications requiring remediation to preserve behavior.

Treat a `breaking-change` or similarly named label, an explicit breaking-change section, API removals, changed defaults, and tests demonstrating intentional behavior changes as evidence. Do not call a change breaking merely because it is new or because migration guidance is useful. When breaking impact is ambiguous, do not invent it; explain that human confirmation is needed.

### Confidence

Assign an integer `docs_needed_confidence` from 0 through 100 representing the confidence that at least one documentation surface is required.

Use objective evidence to establish these minimum confidence levels:

- public API added or materially changed: at least 70;
- project template or generated application behavior changed: at least 70;
- default, convention, or configuration behavior changed: at least 75;
- explicit breaking-change evidence: at least 80.

A score below 60 means no documentation PR may be created. A `noop` is appropriate only when the pull request is clearly limited to one of these categories or the available evidence is insufficient to reach 60:

- tests or test infrastructure;
- build, CI, repository automation, or dependency maintenance;
- internal refactoring with no public or observable behavior change;
- formatting, comments, or implementation-only cleanup;
- a bug fix that merely restores behavior already documented accurately.

Distinguish a confident "no docs needed" result from an ambiguous result. In the latter case, state what evidence is missing and recommend human review in the source PR notification.

## Write the documentation

Before editing, read the documentation repository's contributor instructions when present, such as `.github/copilot-instructions.md`, and `.github/copilot-code-instructions.md` when adding or changing code samples. Also inspect relevant existing content under `${{ github.aw.import-inputs.docs-content-root }}/`.

Use the source version, moniker, moniker range, previous version, migration directory, breaking-change directory, and release-note directory exactly as recorded in `/tmp/gh-aw/pr-docs-check/target-version.json`. This trusted resolver verifies the configured main version against current upstream `release/*` branches and fails before agent execution when a usable milestone disagrees. These directory values specify placement only when the corresponding documentation surface is independently required; they do not require creating migration, breaking-change, or release-note content for every qualifying conceptual change. An empty directory value means the consumer did not configure one; follow the existing structure of the documentation repository for that surface instead.

The docs PR always targets `${{ github.aw.import-inputs.docs-base-branch }}`. Version placement is expressed through article monikers, moniker sections, migration directories, breaking-change directories, release-note directories, and versioned sample directories. Do not change an article-wide `monikerRange` merely because a newer feature is added. When `docs_moniker_range` is not empty, wrap new-version material in a scoped moniker block that uses it, for example:

```markdown
:::moniker range="<docs_moniker_range>"

New-version content.

:::moniker-end
```

When behavior differs between versions, preserve the earlier guidance in its own moniker range and add the new guidance in the resolved version's range.

Release-note content is optional, not a fourth documentation obligation. Add or update it only when the source change and existing documentation conventions independently require What's New or release-note coverage. Do not create a new future-version release-note entry point, directory, or `includes` hierarchy merely because `release_notes_directory` resolves to that path. Update release-note content only when the docs repository already contains the applicable release-note entry point and include hierarchy for `release_notes_directory`. When that structure is absent, skip the optional release-note surface and complete the independently required conceptual, migration, or breaking-change work.

If a command or tool call is denied by policy, treat that denial as final for the attempted operation. Do not retry the operation through alternate binaries, shell constructions, encoded commands, installers, or indirect equivalents. Use the permitted repository reading and editing tools when they can perform the work. If an operation is required for an independently required documentation surface and cannot be completed with permitted tools, stop and emit `notify_source_pr` with `result: "draft_failed"` and `docs_pr_action: "none"` instead of looping. If the blocked operation serves only an optional surface, skip that surface and continue with the required work.

Make the smallest complete documentation change across every required surface. Modify only files under `${{ github.aw.import-inputs.docs-content-root }}/`. Do not change repository instructions, workflows, dependency files, publishing configuration, or other root files.

## Create or update the documentation pull request

Inspect `/tmp/gh-aw/pr-docs-check/existing-draft.json` before editing. It contains at most one selected bot-authored open documentation PR matching the configured `create-as-drafts` setting (`${{ github.aw.import-inputs.create-as-drafts }}`). Never create another pull request when `found` is `true`. When `blocked` is `true`, matching open PRs are ambiguous, do not match `create-as-drafts`, or have another author; do not modify or replace them. Trusted preparation skips or rejects these cases before inference.

When no existing eligible documentation PR was found, after making and reviewing the documentation changes, emit `create_pull_request` exactly once with:

- branch: `${{ github.aw.import-inputs.docs-branch-prefix }}${{ needs.docs_context.outputs.source_pr_number }}`
- base: `${{ github.aw.import-inputs.docs-base-branch }}`
- a concise title without the `${{ github.aw.import-inputs.docs-title-prefix }}` prefix, because the workflow adds it;
- a body whose first line is `Source: ${{ needs.docs_context.outputs.source_repository }}#${{ needs.docs_context.outputs.source_pr_number }}`;
- the documentation confidence;
- separate conceptual, migration, and breaking-change decisions;
- a summary of the documentation change and a list of modified files.

Then emit `notify_source_pr` exactly once with `result: "drafted"`, `docs_pr_action: "created"`, no `existing_docs_pr_number`, the confidence score, all three surface decisions and reasons, and a concise summary. Do not use a closing keyword for the cross-repository source reference. Do not request reviewers. Do not retry a deterministic pull-request creation failure.

When an existing eligible documentation PR was found, the trusted pre-agent step has checked out its head branch. First compare every required surface with the existing documentation. If it is already sufficient, leave files, staging, commits, and title unchanged. Emit exactly one `noop` explaining why no edits are needed, then one `notify_source_pr` with `result: "drafted"`, `docs_pr_action: "unchanged"`, `existing_docs_pr_number` set to the trusted selected number, the confidence score, all three decisions and reasons, and a summary stating that the existing documentation is sufficient. Do not emit a push or metadata update, force a rename, or discard outstanding edits to claim this outcome. Trusted post-agent steps verify the working tree, staging, untracked files, and HEAD against the selected PR's original head; missing or dirty evidence rejects the unchanged outcome.

Otherwise update the documentation on that branch, then:

1. Emit `push_to_pull_request_branch` exactly once with `pull_request_number` set to `/tmp/gh-aw/pr-docs-check/existing-draft.json`'s selected number.
2. Do not emit `update_pull_request` or edit the title or body. Preserve the current editorial title, generated description, gh-aw attribution, and human edits. Describe the current documentation decisions in the source notification.
3. Emit `notify_source_pr` exactly once with `result: "drafted"`, `docs_pr_action: "updated"`, `existing_docs_pr_number` set to the selected number, the confidence score, all three surface decisions and reasons, and a concise summary. An updated outcome requires a real push; a metadata-only operation cannot satisfy it.

The trusted notification job independently verifies that the resulting pull request is open, matches the configured draft setting (`create-as-drafts: ${{ github.aw.import-inputs.create-as-drafts }}`), targets `${{ github.aw.import-inputs.docs-base-branch }}` in `${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-repository-name }}`, uses the exact source-specific head branch in `${{ github.aw.import-inputs.docs-owner }}/${{ github.aw.import-inputs.docs-head-repository-name }}`, and is owned by the configured GitHub App bot. Title, labels, and body do not establish identity or refresh eligibility. It obtains the human source PR author directly from GitHub, creates or refreshes one managed attribution section in the docs PR description for new, updated, and sufficient unchanged PRs (preserving everything outside that section), and requests a review from that author. An unchanged outcome may refresh this managed attribution and review request only; it does not change the title or documentation and is reported as already sufficient, not updated. Bot authors are excluded. Do not add author mentions yourself, create a separate author comment, request reviewers, or assign anyone.

If confidence is below 60, make no file changes and emit `noop` exactly once with:

- the no-documentation category used above;
- the changed files or evidence supporting that decision;
- a short explanation suitable for reviewing in the workflow run.

Then emit `notify_source_pr` exactly once with `result: "skipped"`, `docs_pr_action: "none"`, the confidence score, all three surface decisions and reasons, and a summary that clearly distinguishes "no docs needed" from "insufficient evidence."

If confidence is at least 60 but a draft PR operation cannot be requested, emit `notify_source_pr` exactly once with `result: "draft_failed"`, `docs_pr_action: "none"`, and explain the failure. Never report this condition as a successful `noop`.
