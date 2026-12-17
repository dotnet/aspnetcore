import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const repositoryRoot = path.resolve(import.meta.dirname, '../../..');
const workflowSource = fs.readFileSync(
  path.join(repositoryRoot, '.github/workflows/pull-request-review.md'), 'utf8');
const workflowLock = fs.readFileSync(
  path.join(repositoryRoot, '.github/workflows/pull-request-review.lock.yml'), 'utf8');
const workflowTests = fs.readFileSync(
  path.join(repositoryRoot, '.github/workflows/workflow-tests.yml'), 'utf8');
const retargetDiagnostic =
  'The PR head moved, the base branch changed, or the PR closed after review; safe outputs are blocked.';

assert.match(workflowSource, /bash:\s*true/);
assert.match(workflowSource, /edit:\s*false/);
assert.doesNotMatch(workflowSource, /memory:\s*8g/);
assert.match(workflowSource, /  roles: \[admin, maintainer, write\]/);
assert.match(workflowSource, /slash_command:\s+name: review\s+events: \[pull_request_comment\]/);
assert.match(workflowLock, /GH_AW_ALLOWED_BOTS: "github-actions\[bot\]"/);
const commentAdmission = `(contains(fromJSON('["OWNER","MEMBER","COLLABORATOR"]'), github.event.comment.author_association) || github.actor == 'github-actions[bot]')`;
const preActivationIf = workflowLock.match(/^  pre_activation:\s*\r?\n    name: pre_activation\r?\n    if: (".*")/m)?.[1];
assert.ok(preActivationIf, 'The compiled pre-activation condition must be defined');
assert.ok(JSON.parse(preActivationIf).includes(`(github.event_name != 'issue_comment' || ${commentAdmission.slice(1)}`),
  'Review concurrency must mirror the compiled pre-activation author-association and bot check');
for (const workflow of [workflowSource, workflowLock]) {
  const concurrency = workflow.match(/^concurrency:\r?\n((?:^ {2,}.*\r?\n)+)/m)?.[1];
  assert.ok(concurrency, 'Workflow-level concurrency must be defined');
  assert.match(concurrency, /cancel-in-progress: false/);
  const group = concurrency.replace(/\s+/g, ' ');
  const body = 'github.event.comment.body';
  const command = [
    `${body} == '/review'`,
    `startsWith(${body}, '/review ')`,
    `startsWith(${body}, fromJSON('"/review\\n"'))`,
    `startsWith(${body}, fromJSON('"/review\\r"'))`,
  ].join(' || ');
  const expected = [
    "(github.event_name == 'workflow_dispatch' && inputs.pr_number && format('pr-{0}', inputs.pr_number))",
    `(github.event_name == 'issue_comment' && github.event.issue.pull_request && ${commentAdmission} && (${command}) && format('pr-{0}', github.event.issue.number))`,
    "format('run-{0}', github.run_id)",
  ].join(' || ');
  assert.ok(group.includes(expected), `Dispatch and admitted /review comments must share a PR group; other comments must use a run group:\n${group}`);
}
assert.doesNotMatch(workflowSource, /user-rate-limit/);
assert.match(workflowSource, /network:\r?\n  allowed:\r?\n    - defaults\r?\n    - github\r?\n    - node/);
assert.doesNotMatch(workflowSource, /builds\.dotnet\.microsoft\.com|pkgs\.dev\.azure\.com|playwright/);
assert.doesNotMatch(workflowSource, /DOTNET_CLI_TELEMETRY_OPTOUT/);
assert.match(workflowSource, /This adapter supports publication only through the native safe-output functions/);
assert.match(workflowSource, /Do not publish through the `safeoutputs` CLI or any shell command/);
assert.match(workflowSource, /If a required native safe-output function is unavailable, do not fall back to CLI or shell publication/);
assert.match(workflowSource, /checkout:\r?\n  fetch-depth: 0/);
assert.match(workflowSource, /toolsets: \[pull_requests, repos\]\r?\n(?:    #[^\r\n]*\r?\n)*    min-integrity: none/);
assert.match(workflowSource, /name: Check the checkout matches the frozen pins\s+id: check_frozen_pins\s+env:[\s\S]*?REVIEW_HEAD:[^\n]+\s+REVIEW_MERGE_BASE:[^\n]+\s+REVIEW_BASE:/);
assert.match(workflowSource, /name: Verify single review transcript\s+if: \$\{\{ always\(\) && steps\.check_frozen_pins\.outcome == 'success' \}\}/);
assert.match(workflowSource, /`summaryOnly` for any uncertain anchor/);
assert.doesNotMatch(workflowSource, /\/tmp\/gh-aw\/review-worktree/);
assert.doesNotMatch(workflowSource, /actions\/setup-dotnet/);
assert.doesNotMatch(workflowSource, /review_execution|review-execution|execution\.json/);
assert.equal(workflowSource.split(retargetDiagnostic).length - 1, 2);
assert.doesNotMatch(workflowSource, /The PR head moved or closed after review; safe outputs are blocked\./);

assert.match(workflowLock, /--allow-tool shell/);
assert.doesNotMatch(workflowLock, /--allow-tool write/);
assert.doesNotMatch(workflowLock, /--memory-limit 8g/);
assert.match(workflowLock, /GH_AW_TOOL_TIMEOUT: "?120"?/);
const agentJob = workflowLock.match(/^  agent:\r?\n([\s\S]*?)(?=^  \w+:)/m)?.[1];
assert.match(agentJob, /^    timeout-minutes: 60\r?$/m);
const executionStep = agentJob.match(/^        id: agentic_execution\r?\n([\s\S]*?)(?=^      - name:)/m)?.[1];
assert.match(executionStep, /^        timeout-minutes: 45\r?$/m);
assert.match(executionStep, /^          GH_AW_TIMEOUT_MINUTES: 45\r?$/m);
assert.match(executionStep, /^          GH_AW_MAX_TURNS: 150\r?$/m);
assert.doesNotMatch(workflowLock, /check_rate_limit|GH_AW_RATE_LIMIT|rate_limit_ok/);
assert.doesNotMatch(workflowLock, /builds\.dotnet\.microsoft\.com|pkgs\.dev\.azure\.com/);
assert.doesNotMatch(workflowLock, /\/tmp\/gh-aw\/review-worktree/);
assert.doesNotMatch(workflowLock, /review_execution|review-execution|review-build-sandbox/);
assert.equal(workflowLock.split(retargetDiagnostic).length - 1, 2);
assert.doesNotMatch(workflowLock, /The PR head moved or closed after review; safe outputs are blocked\./);
for (const job of ['verify_live_head', 'safe_outputs']) {
  const definition = workflowLock.match(new RegExp(`^  ${job}:\\r?\\n([\\s\\S]*?)(?=^  \\w+:|(?![\\s\\S]))`, 'm'))?.[1];
  assert.match(definition, /^    permissions:\r?\n(?:^ {6}[^\r\n]+\r?\n)*?^      contents: read\r?$/m);
}

const executeFreeze = async (workflow, eventName, payload, headRepo = 'dotnet/aspnetcore') => {
  const script = workflow.match(
    /name: Freeze the triggering pull request head\r?\n[\s\S]*?script: \|\r?\n((?: {12}[^\r\n]*\r?\n|\r?\n)+)/)?.[1];
  assert.ok(script, 'The freeze script must be extractable');
  const repo = { owner: 'dotnet', repo: 'aspnetcore' };
  const [head, base, mergeBase] = ['a', 'b', 'c'].map(value => value.repeat(40));
  const calls = [];
  const outputs = {};
  const failures = [];
  const AsyncFunction = Object.getPrototypeOf(async function () {}).constructor;
  await new AsyncFunction('github', 'context', 'core', script)({
    rest: {
      pulls: { get: async args => {
        calls.push('pull');
        assert.deepEqual(args, { ...repo, pull_number: 42 });
        return { data: {
          number: 42, state: 'open', head: { sha: head, repo: { full_name: headRepo } },
          base: { ref: 'main', repo: { full_name: 'dotnet/aspnetcore' } }, user: { login: 'author' },
        } };
      } },
      git: { getRef: async () => ({ data: { object: { sha: base } } }) },
      repos: {
        compareCommits: async () => ({ data: {
          base_commit: { sha: base }, merge_base_commit: { sha: mergeBase },
        } }),
      },
    },
  }, { eventName, payload, repo }, {
    setFailed: reason => failures.push(reason),
    setOutput: (key, value) => { outputs[key] = value; },
  });
  return { calls, failures, outputs };
};
for (const workflow of [workflowSource, workflowLock]) {
  const dispatch = { inputs: { pr_number: '42' } };
  const frozen = await executeFreeze(workflow, 'workflow_dispatch', dispatch);
  assert.deepEqual(frozen.calls, ['pull']);
  assert.deepEqual(frozen.failures, []);
  assert.deepEqual(frozen.outputs, {
    pr_number: '42', head_sha: 'a'.repeat(40), base_tip: 'b'.repeat(40), merge_base: 'c'.repeat(40), base_ref: 'main',
  });
  const slash = await executeFreeze(workflow, 'issue_comment',
    { issue: { number: 42, pull_request: {} } }, 'contributor/aspnetcore');
  assert.deepEqual(slash, { calls: ['pull'], failures: [], outputs: frozen.outputs });
  assert.deepEqual(await executeFreeze(workflow, 'workflow_dispatch', dispatch, 'contributor/aspnetcore'), slash);
  for (const inputs of [{}, { pr_number: '4.2' }, { pr_number: '42', aw_context: '{}' }]) {
    const invalid = await executeFreeze(workflow, 'workflow_dispatch', { inputs });
    assert.deepEqual(invalid.calls, []);
    assert.equal(invalid.failures.length, 1);
    assert.deepEqual(invalid.outputs, {});
  }
}

const checkoutScript = workflowSource.match(
  /name: Check out the frozen dispatched pull request[\s\S]*?run: \|\r?\n((?: {6}[^\r\n]*\r?\n|\r?\n)+)/)?.[1];
assert.ok(checkoutScript, 'The dispatch checkout script must be extractable');
const checkoutFixture = fs.mkdtempSync(path.join(os.tmpdir(), 'review-dispatch-'));
try {
  const git = (...args) => {
    const result = spawnSync('git', args, { cwd: checkoutFixture, encoding: 'utf8' });
    assert.equal(result.status, 0, result.stderr);
    return result.stdout.trim();
  };
  git('init', '--quiet');
  git('config', 'user.name', 'Review fixture');
  git('config', 'user.email', 'review@example.invalid');
  fs.mkdirSync(path.join(checkoutFixture, '.github'));
  fs.writeFileSync(path.join(checkoutFixture, '.github', 'instructions.md'), 'trusted');
  git('add', '.');
  git('-c', 'commit.gpgsign=false', 'commit', '-qm', 'Trusted workflow revision');
  const trusted = git('rev-parse', 'HEAD');
  fs.writeFileSync(path.join(checkoutFixture, '.github', 'instructions.md'), 'reviewed');
  fs.writeFileSync(path.join(checkoutFixture, '.github', 'injected.md'), 'PR-only config');
  fs.writeFileSync(path.join(checkoutFixture, 'AGENTS.md'), 'PR-only instructions');
  fs.writeFileSync(path.join(checkoutFixture, 'product.txt'), 'PR product change');
  git('add', '.');
  git('-c', 'commit.gpgsign=false', 'commit', '-qm', 'Fixture pull request');
  const head = git('rev-parse', 'HEAD');
  git('update-ref', 'refs/pull/42/head', head);
  git('remote', 'add', 'origin', '.');
  git('checkout', '--quiet', '--detach', trusted);
  fs.writeFileSync(path.join(checkoutFixture, '.github', 'instructions.md'), 'prepared by activation');

  const checkout = expected => spawnSync('bash', ['-s'], {
    cwd: checkoutFixture, encoding: 'utf8', input: checkoutScript.replace(/\r\n/g, '\n'),
    env: { ...process.env, GITHUB_SHA: trusted, REVIEW_PR: '42', REVIEW_HEAD: expected, REVIEW_BASE: trusted },
  });
  const moved = checkout(trusted);
  assert.equal(moved.status, 1, moved.error?.message ?? moved.stderr);
  assert.match(moved.stdout, /dispatched pull request moved/);
  assert.equal(git('rev-parse', 'HEAD'), trusted);
  const checkedOut = checkout(head);
  assert.equal(checkedOut.status, 0, checkedOut.error?.message ?? checkedOut.stderr);
  assert.equal(git('rev-parse', 'HEAD'), head);
  assert.equal(fs.readFileSync(path.join(checkoutFixture, '.github', 'instructions.md'), 'utf8'), 'trusted');
  assert.equal(fs.existsSync(path.join(checkoutFixture, '.github', 'injected.md')), false);
  assert.equal(fs.existsSync(path.join(checkoutFixture, 'AGENTS.md')), false);
  assert.equal(fs.readFileSync(path.join(checkoutFixture, 'product.txt'), 'utf8'), 'PR product change');
} finally {
  fs.rmSync(checkoutFixture, { recursive: true, force: true });
}

const executeGuard = async (workflow, position, comparison) => {
  const step = workflow.match(new RegExp(
    `name: Reject a moved pull request ${position} safe outputs\\r?\\n([\\s\\S]*?)script: \\|\\r?\\n((?: {12}[^\\r\\n]*\\r?\\n|\\r?\\n)+)`));
  assert.ok(step, `${position} publication guard must be extractable`);
  assert.match(step[1], /REVIEW_MERGE_BASE: \$\{\{ needs\.freeze_pr_head\.outputs\.merge_base \}\}/);
  const head = 'a'.repeat(40);
  const failures = [];
  const repository = { owner: 'dotnet', repo: 'aspnetcore' };
  const script = step[2]
    .replace('${{ needs.freeze_pr_head.outputs.pr_number }}', '42')
    .replace('${{ needs.freeze_pr_head.outputs.head_sha }}', head);
  const AsyncFunction = Object.getPrototypeOf(async function () {}).constructor;
  await new AsyncFunction('github', 'context', 'core', 'process', script)({
    rest: {
      pulls: { get: async () => ({ data: {
        number: 42, state: 'open', head: { sha: head },
        base: { ref: 'release/test', repo: { full_name: 'dotnet/aspnetcore' } },
      } }) },
      repos: { compareCommits: async args => {
        assert.deepEqual(args, { ...repository, base: 'release/test', head });
        if (comparison instanceof Error) {
          throw comparison;
        }
        return { data: comparison };
      } },
    },
  }, { repo: repository }, { setFailed: reason => failures.push(reason) },
  { env: { REVIEW_BASE_REF: 'release/test', REVIEW_MERGE_BASE: 'b'.repeat(40) } });
  return failures;
};
for (const workflow of [workflowSource, workflowLock]) {
  const frozen = 'b'.repeat(40);
  const same = { base_commit: { sha: 'c'.repeat(40) }, merge_base_commit: { sha: frozen } };
  const moved = { ...same, merge_base_commit: { sha: 'd'.repeat(40) } };
  const retry = /merge base changed or could not be verified.*Run \/review again/;
  for (const position of ['before', 'inside']) {
    assert.deepEqual(await executeGuard(workflow, position, same), []);
    assert.match((await executeGuard(workflow, position, moved)).join('\n'), retry);
    const error = (await executeGuard(workflow, position, new Error('Compare unavailable'))).join('\n');
    assert.match(error, retry);
    assert.match(error, /Compare unavailable/);
  }
  assert.deepEqual(await executeGuard(workflow, 'before', same), []);
  assert.match((await executeGuard(workflow, 'inside', moved)).join('\n'), retry);
}
console.log('Validated 4 merge-base scenarios against publication guards in source and compiled lock.');

assert.match(workflowTests, /- '\.github\/agents\/\*\*'/);

const extractTranscriptCheck = source => source.match(
  /name: Verify single review transcript[\s\S]*?node - <<'NODE'\r?\n([\s\S]*?)\r?\n      NODE/)?.[1]
  .replace(/\r\n/g, '\n').replace(/^ {6}/gm, '');
const sourceCheck = extractTranscriptCheck(workflowSource);
assert.ok(sourceCheck, 'The single-review transcript check must be extractable.');
assert.equal(extractTranscriptCheck(workflowSource.replace(/\r?\n/g, '\r\n')), sourceCheck);
assert.match(workflowSource, /skills:\r?\n  - \.github\/skills\/code-review/);
assert.match(workflowSource, /skill\(skill="code-review"\)/);
assert.doesNotMatch(workflowSource, /## agent:|expected_worker_count/);

assert.doesNotMatch(workflowSource, /--available-tools/);
const runtimeCommand = workflowLock.split(/\r?\n/).find(line => line.includes('copilot_harness.cjs'));
assert.ok(runtimeCommand);
assert.doesNotMatch(runtimeCommand, /--available-tools/);
assert.deepEqual([...runtimeCommand.matchAll(/--deny-tool[= ](\w+)/g)].map(match => match[1]), ['workflow']);
assert.match(runtimeCommand, /--allow-tool safeoutputs\b/);
const checkoutOrder = [
  'name: Checkout PR branch',
  'name: Restore agent config folders from base branch',
  'name: Check out the frozen dispatched pull request',
  'name: Check the checkout matches the frozen pins',
  'name: Clean credentials',
  runtimeCommand,
].map(step => workflowLock.indexOf(step));
assert.ok(checkoutOrder.every((index, previous) => index >= 0 &&
  (previous === 0 || index > checkoutOrder[previous - 1])), 'The pin check must run after PR checkout and before execution.');

const start = (toolName, toolCallId, args = {}) => ({
  type: 'tool.execution_start',
  data: { toolName, toolCallId, arguments: args },
});
// In the hosted transcript, parentId links neighboring events even for main-agent calls.
const skill = { ...start('skill', '1', { skill: 'code-review' }), id: 'skill-start', parentId: 'assistant-message' };
const loaded = {
  type: 'tool.execution_complete',
  parentId: 'skill-start',
  data: { toolCallId: '1', toolName: 'skill', success: true },
};
const childSkill = { ...skill, id: 'child-skill-start', agentId: 'child',
  data: { ...skill.data, toolCallId: 'child-skill', parentToolCallId: 'task' } };
const childLoaded = { ...loaded, parentId: childSkill.id, agentId: 'child',
  data: { ...loaded.data, toolCallId: childSkill.data.toolCallId, parentToolCallId: 'task' } };
const view = start('view', '2');
const glob = start('glob', '3');
const rg = start('rg', '4');
const noop = start('safeoutputs-noop', '5');
const comment = start('safeoutputs-create_pull_request_review_comment', '6');
const review = start('safeoutputs-submit_pull_request_review', '7');
const status = start('safeoutputs-add_comment', '8');
const incomplete = start('safeoutputs-report_incomplete', '9');
const cases = [
  ['findings', [skill, loaded, view, glob, rg, comment, review], null],
  ['summary-only publication', [skill, loaded, review], null],
  ['clean result', [skill, loaded, view, noop], null],
  ['stopped result', [skill, loaded, status, incomplete], null],
  ['shell and GitHub tools', [skill, loaded, start('bash', '10'), start('github-pull_request_read', '11'), noop], null],
  ['child tool calls do not invalidate main skill', [skill, loaded, childSkill, childLoaded, noop], null],
  ['child publication is rejected even when the main agent publishes', [skill, loaded,
    { ...review, agentId: 'child', data: { ...review.data, parentToolCallId: 'task' } }, noop],
    /Only the main agent may call safe-output tools/],
  ['child skill cannot replace main skill', [childSkill, childLoaded, noop],
    /must successfully invoke the code-review skill/],
  ['child completion cannot complete main skill', [skill,
    { ...loaded, data: { ...loaded.data, parentToolCallId: 'child' } }, noop],
    /must successfully invoke the code-review skill/],
  ['no skill', [view, noop], /must successfully invoke the code-review skill/],
  ['different skill', [start('skill', '1', { skill: 'different' }), loaded, noop],
    /must successfully invoke the code-review skill/],
  ['skill after read', [view, skill, loaded, noop], null],
  ['read before skill completion', [skill, view, loaded, noop], null],
  ['publication before skill start', [comment, skill, loaded, review], /before any safe-output call/],
  ['publication before skill completion', [skill, comment, loaded, review], /before any safe-output call/],
  ['missing-tool call before skill completion', [skill, start('safeoutputs-report_missing_tool', '10'), loaded, noop],
    /before any safe-output call/],
  ['skill completion before start', [loaded, skill, noop], /must successfully invoke the code-review skill/],
  ['repeated skill', [skill, loaded, start('skill', '10', { skill: 'code-review' }), noop], null],
  ['additional skill', [start('skill', '10', { skill: 'different' }), skill, loaded, noop], null],
  ['failed skill', [skill, { ...loaded, data: { ...loaded.data, success: false } }, noop],
    /must successfully invoke the code-review skill/],
  ['duplicated skill completion', [skill, loaded, loaded, noop], /must successfully invoke the code-review skill/],
  ['no native publication', [skill, loaded, view], /No native safe-output publication call/],
  ['only missing-tool', [skill, loaded, start('safeoutputs-report_missing_tool', '10')],
    /No native safe-output publication call/],
  ['missing data is a publication call', [skill, loaded, start('safeoutputs-report_missing_data', '10')], null],
  ...['missing_data', 'missing_tool'].map(tool => [
    `obsolete ${tool} is not a publication call`, [skill, loaded, start(`safeoutputs-${tool}`, '10')],
    /No native safe-output publication call/,
  ]),
];

const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'single-review-transcript-'));
try {
  const script = path.join(temp, 'verify.cjs');
  const session = path.join(temp, 'events.jsonl');
  fs.writeFileSync(script, sourceCheck);
  const execute = () => spawnSync(process.execPath, [script], {
    encoding: 'utf8',
    env: { ...process.env, REVIEW_WORKER_SESSION_PATH: session },
  });
  assert.notEqual(execute().status, 0, 'Missing transcript must fail closed.');
  fs.writeFileSync(session, '{malformed}\n');
  assert.notEqual(execute().status, 0, 'Malformed transcript must fail closed.');
  for (const [name, events, error] of cases) {
    fs.writeFileSync(session, events.map(event => JSON.stringify(event)).join('\r\n') + '\r\n');
    const result = execute();
    assert.equal(result.error, undefined, name);
    if (error) {
      assert.notEqual(result.status, 0, name);
      assert.match(result.stderr, error, name);
    } else {
      assert.equal(result.status, 0, `${name}: ${result.stderr}`);
    }
  }
} finally {
  fs.rmSync(temp, { recursive: true, force: true });
}

console.log(`Validated ${cases.length + 2} cases against the source transcript check.`);
const compiledStep = workflowLock.match(
  /name: Verify single review transcript\r?\n\s+run: ("(?:[^"\\]|\\.)*")\r?\n/)?.[1];
assert.ok(compiledStep, 'The compiled lock is stale: it has no single-review transcript step.');
const compiledCheck = JSON.parse(compiledStep).match(/node - <<'NODE'\n([\s\S]*?)\nNODE$/)?.[1];
assert.equal(compiledCheck, sourceCheck, 'The compiled single-review transcript check must match the source.');
