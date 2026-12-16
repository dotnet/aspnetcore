import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const repositoryRoot = path.resolve(import.meta.dirname, '../../..');
const reviewSkill = path.join(repositoryRoot, '.github/skills/code-review/SKILL.md');
const workflowSource = path.join(repositoryRoot, '.github/workflows/pull-request-review.md');
const workflowLock = path.join(repositoryRoot, '.github/workflows/pull-request-review.lock.yml');
const stepName = 'Reject incomplete or partial publication sets';

const skill = fs.readFileSync(reviewSkill, 'utf8');
assert.match(skill, /Read any `AGENTS\.md`/);
assert.match(skill, /Do not assess vulnerabilities\./);
assert.match(skill, /present it as a question, not as a verified defect/);
assert.match(skill, /A candidate with insufficient evidence is unresolved, not a finding\./);
assert.match(skill, /Omit candidates that the evidence disproves\./);
assert.match(skill, /If the caller provides earlier feedback, do not repeat it as a new finding\./);
assert.match(skill, /Describe any feedback coverage neutrally/);

const source = fs.readFileSync(workflowSource, 'utf8');
assert.match(source, /Use the reviews, threads, and comments as the skill's earlier feedback\./);
assert.match(source, /`path` set to `"single-reviewer"` and arrays `newFindings`,\s+`existingFeedbackCoverage`, and `unresolved`\./);
assert.match(source, /one `create_pull_request_review_comment` per `newFindings` entry that is\s+not `summaryOnly`, in order, anchoring it at `path` and `line`/);
assert.match(source, /`confidence` \(`verified` or `question`\),\s+`claim`, and `body`/);
assert.match(source, /`severity` \(`P0`, `P1`, `P2`, or `P3`\)/);
assert.match(source, /anchoring it at `path` and `line` with comment `body` formatted as\s+`\*\*\[<severity>\]\*\* <claim>` on the first line, a blank line, and the finding's `body`[^.]*\.\s+Keep confidence labels in the structured result only; omit them from inline comments and review text\./);
assert.match(source, /``- \[P2\] `path\[:line\]`: claim`` \(substituting the finding's `P0`–`P3`\s+`severity`\)\./);
assert.match(source, /Encode the skill's clarifying questions as `confidence: question`\./);
assert.match(source, /Put unresolved candidates\s+only in `unresolved`, with the evidence each still needs; never publish them\./);
assert.match(source, /`NO_FINDINGS`: invoke `noop` exactly once, with no review or status-comment output\.\s+Use this path when the review completed with no publishable findings, even if `unresolved` is nonempty\./);
assert.match(source, /`BLOCKED` or `INCOMPLETE`: use the incomplete-publication path below, with no review or `noop`\.\s+Use `BLOCKED` when a required input is missing, and name it\. Otherwise use `INCOMPLETE`\s+when the review could not finish or the result failed validation\./);
assert.match(source, /create-pull-request-review-comment:\s+max: 20\s+side: RIGHT/);
assert.match(source, /safe-outputs:[\s\S]*?\n  footer: false\r?\n/);

function extractScript(filename) {
  const lines = fs.readFileSync(filename, 'utf8').split(/\r?\n/);
  const step = lines.findIndex(line => line.trim() === `- name: ${stepName}`);
  assert.notEqual(step, -1, `${filename} does not contain the publication preflight step.`);
  const marker = lines.findIndex((line, index) => index > step && line.trim() === 'script: |');
  assert.notEqual(marker, -1, `${filename} does not contain the publication preflight script.`);
  const markerIndent = lines[marker].search(/\S/);
  const firstBodyLine = lines.findIndex((line, index) =>
    index > marker && line.trim().length > 0 && line.search(/\S/) > markerIndent);
  assert.notEqual(firstBodyLine, -1, `${filename} has an empty publication preflight script.`);
  const bodyIndent = lines[firstBodyLine].search(/\S/);
  const body = [];
  for (let index = marker + 1; index < lines.length; index++) {
    const line = lines[index];
    if (line.trim().length > 0 && line.search(/\S/) <= markerIndent) {
      break;
    }
    body.push(line.length >= bodyIndent ? line.slice(bodyIndent) : '');
  }
  return body.join('\n').trimEnd();
}

function execute(script, input) {
  const temporaryRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'review-publication-preflight-'));
  try {
    const artifact = path.join(temporaryRoot, 'review-publication-gate');
    fs.mkdirSync(artifact);
    const filename = path.join(artifact, 'agent_output.json');
    fs.writeFileSync(filename,
      input?.rawJson ?? JSON.stringify(input));
    const failures = [];
    const notices = [];
    const core = {
      setFailed: message => failures.push(message),
      notice: message => notices.push(message),
    };
    let error;
    try {
      Function('require', 'process', 'core', script)(
        moduleName => moduleName === 'fs' ? fs : moduleName === 'path' ? path : undefined,
        { env: { RUNNER_TEMP: temporaryRoot, GH_AW_AGENT_OUTPUT: filename } },
        core);
    } catch (caught) {
      error = caught;
    }
    const rawOutput = fs.readFileSync(filename, 'utf8');
    return {
      failures, error, notices, rawOutput,
      output: failures.length === 0 && error === undefined ? JSON.parse(rawOutput) : undefined,
    };
  } finally {
    fs.rmSync(temporaryRoot, { recursive: true, force: true });
  }
}

const comment = () => ({ type: 'create_pull_request_review_comment' });
const review = (body = 'Review summary.') => ({ type: 'submit_pull_request_review', body });
const summary = '## Findings without an inline comment\n\n- [P2] `src/example.cs`: Retain the removed check.';
const unreadableReason = 'The review summary contains no readable finding.';
const missingTool = { type: 'missing_tool', reason: 'A separate tool is unavailable.' };
const rawJson = value => ({ rawJson: value });
const stopped = (type, reason = 'The review could not complete.', status = 'INCOMPLETE') => ({
  items: [
    { type, reason },
    {
      type: 'add_comment',
      body: `Review not published (${status}): ${reason}\n\nNo partial findings were published.`,
    },
  ],
  errors: [],
});
const findings = (count, body) => ({
  items: [...Array.from({ length: count }, comment), review(body)],
  errors: [],
});
const cases = [
  ['one finding', findings(1), true],
  ['inline comment with non-canonical severity prefix is not hard-failed', {
    items: [{ type: 'create_pull_request_review_comment', body: '**Medium** Retain the removed check.' }, review()],
    errors: [],
  }, true],
  ['20 inline findings', findings(20), true],
  ['20 inline findings plus summary overflow', findings(20, summary), true],
  ['summary-only finding', findings(0, `Review summary.\r\n\r\n${summary.replaceAll('\n', '\r\n')}\r\n\r\n`), true],
  ['summary-only with a following section', findings(0, `${summary}\n\n### Limitations\nNo tests run.`), true],
  ['a readable bullet only in a later section does not qualify', findings(0,
    summary.replace('\n\n- ', '\n\n## Limitations\n\n- ')), false],
  ['a claim can start with an HTML comment delimiter in a code span', findings(0,
    '## Findings without an inline comment\n\n- [P1] `src/example.cs:1`: `<!--` must be preserved in code spans.'), true],
  ...Array.from({ length: 6 }, (_, index) => {
    const body = summary.replace('## Findings', `   ${'#'.repeat(index + 1)} Findings`);
    return [`indented summary heading at level ${index + 1}`, findings(0, body), true];
  }),
  ['summary ignores introduction, continuation, and trailing prose', findings(0,
    summary.replace('\n', '\n\nIntroductory text.\n') + '\n  Wrapped continuation.\n\nTrailing paragraph.'), true],
  ['mixed review leaves the summary unchanged', findings(1,
    `${summary}\n- [P3] \`src/other.cs\`: Preserve the original value.`), true],
  ['bounded summary bullet variation', findings(0,
    summary.replace('- [P', '*  [P')), true],
  ...['[P2] src/example.cs: Retain the removed check.',
    '[P2] .editorconfig: Retain the existing indentation rule.',
    '[P2] `src/Hosting/Hosting/test/testroot/wwwroot/Static Web Assets.txt`: Retain the sample asset.',
    '[P2] **src/example.cs**: Retain the removed check.',
    '**[P2]** `src/example.cs`: Retain the removed check.',
    '[P2] `src/example.cs:17` - Retain the removed check.',
    '**[P2]** src/example.cs:17: Retain the removed check.'].map(bullet =>
    [`readable variant: ${bullet}`, findings(0, `## Findings without an inline comment\n\n- ${bullet}`), true]),
  ['mixed review publishes with an unreadable bullet', findings(1,
    '## Findings without an inline comment\n\n- [P3] No path.'), true],
  ['bold paths with spaces remain unreadable', findings(0,
    '## Findings without an inline comment\n\n- [P2] **src/Static Web Assets.txt**: Retain the sample asset.'), true, true],
  ['untagged bullets do not count as findings', findings(0,
    summary.replace('[P2] ', '')), false],
  ['summary-only review with a readable finding leaves the summary unchanged', findings(0,
    `${summary}\n- [P3] \`src/other.cs\`: Preserve the original value.`), true],
  ['summary-only review with readable and unreadable bullets leaves the body unchanged', findings(0,
    `${summary}\n- [P3] No path.`), true],
  // The sanitizer can retain this comment; shape validation does not check visibility.
  ['a summary inside a retained HTML comment qualifies', findings(0,
    'The `Foo method is unchanged.\n\n<!--\n' + summary + '\n-->'), true],
  // Image alt text satisfies the claim shape even when GitHub only displays the image.
  ['image alt text qualifies as claim text', findings(0,
    '## Findings without an inline comment\n\n- [P1] `a.cs:1`: ![hidden claim](https://github.com/fluidicon.png)'), true],
  // A literal comment delimiter in prose does not affect the section shape.
  ['an opening comment delimiter in an intro code span does not affect the summary', findings(0,
    'The parser mishandles `<!--` tokens.\n\n' + summary), true],
  ['clean noop without errors property', { items: [{ type: 'noop' }] }, true],
  ['clean noop with empty errors', { items: [{ type: 'noop' }], errors: [] }, true],
  ['clean noop with separate missing-tool diagnostic', { items: [{ type: 'noop' }, missingTool] }, true],
  ['findings with separate missing-tool diagnostic', { items: [...findings(2).items, missingTool] }, true],
  ['report incomplete', stopped('report_incomplete', 'The review could not complete.', 'BLOCKED'), true],
  ['missing data', stopped('missing_data'), true],
  ...['report_incomplete', 'missing_data'].map(type => [
    `${type} with separate missing-tool diagnostic`,
    { items: [missingTool, ...stopped(type).items.toReversed()] },
    true,
  ]),
  ['missing tool as the sole matching stop signal', { items: stopped('missing_tool').items.toReversed() }, true],
  ['mismatched missing tool as sole stop signal', { items: [stopped('missing_tool').items[1], missingTool] }, false],
  ['missing tool cannot replace an explicit stop with a mismatched reason', {
    items: [...stopped('missing_tool').items, { type: 'missing_data', reason: 'Different reason.' }],
  }, false],
  ['duplicate missing-tool stop signal', { items: [...stopped('missing_tool').items, missingTool] }, false],
  ['missing-tool diagnostic without publication', { items: [missingTool] }, false],
  ['clean noop with explicit stop and separate missing-tool diagnostic', {
    items: [{ type: 'noop' }, { type: 'report_incomplete', reason: 'Reason' }, missingTool],
  }, false],
  ['empty items without errors property', { items: [] }, false],
  ['empty items with empty errors', { items: [], errors: [] }, false],
  ['collector errors with otherwise valid item',
    { items: [{ type: 'noop' }], errors: ["Line 2: Unexpected output type 'unknown'"] }, false],
  ['collector errors with no retained items',
    { items: [], errors: ["Line 1: Unexpected output type 'unknown'"] }, false],
  ['unknown only', { items: [{ type: 'unknown' }], errors: [] }, false],
  ['unknown extra', { items: [{ type: 'noop' }, { type: 'unknown' }], errors: [] }, false],
  ['duplicate noop', { items: [{ type: 'noop' }, { type: 'noop' }], errors: [] }, false],
  ['duplicate reviews', { items: [comment(), review(), review()], errors: [] }, false],
  ['mixed outputs', { items: [{ type: 'noop' }, comment(), review()], errors: [] }, false],
  ['comment only', { items: [comment()], errors: [] }, false],
  ['zero inline items with no summary findings', findings(0), false],
  ['zero inline items with a blank summary section', findings(0,
    '## Findings without an inline comment\n\n  '), false],
  ['zero inline items with unreadable summary findings are incomplete', findings(0,
    '## Findings without an inline comment\n\n- [P2] `src/example.cs`:'), true, true],
  ['a bare path line number is not a claim', findings(0,
    '## Findings without an inline comment\n\n- [P2] src/example.cs:17'), true, true],
  ['a pathless location is not a readable finding', findings(0,
    summary.replace('src/example.cs', 'somewhere')), true, true],
  ['a punctuation-only claim is not a readable finding', findings(0,
    summary.replace('Retain the removed check.', '?!')), true, true],
  // Collapsed findings are readable after expanding details.
  ['findings inside collapsed details qualify', findings(0,
    `<details><summary>Review notes</summary>\n\n${summary}\n\n</details>`), true],
  // A fenced example can satisfy the shape because the check does not track fences.
  ['findings inside a fenced example qualify', findings(0, `\`\`\`markdown\n${summary}\n\`\`\``), true],
  // The example heading ends the findings section even though it is fenced.
  ['a fenced heading ends the findings section', findings(0,
    summary.replace('\n\n- ', '\n\n```markdown\n## Example\n```\n\n- ')), false],
  ['21 inline calls', findings(21, summary), false],
  ['non-string review body', findings(1, {}), false],
  ['review body at the size limit', findings(1, 'x'.repeat(65536)), true],
  ['review body over the size limit', findings(1, 'x'.repeat(65537)), false],
  ['signal only', { items: [{ type: 'report_incomplete', reason: 'Reason' }], errors: [] }, false],
  ['status only', {
    items: [{
      type: 'add_comment',
      body: 'Review not published (BLOCKED): Reason\n\nNo partial findings were published.',
    }],
    errors: [],
  }, false],
  ['duplicate signal', {
    items: [
      { type: 'report_incomplete', reason: 'Reason' },
      { type: 'missing_data', reason: 'Reason' },
      {
        type: 'add_comment',
        body: 'Review not published (BLOCKED): Reason\n\nNo partial findings were published.',
      },
    ],
    errors: [],
  }, false],
  ['duplicate status', {
    items: [
      { type: 'report_incomplete', reason: 'Reason' },
      {
        type: 'add_comment',
        body: 'Review not published (BLOCKED): Reason\n\nNo partial findings were published.',
      },
      {
        type: 'add_comment',
        body: 'Review not published (BLOCKED): Reason\n\nNo partial findings were published.',
      },
    ],
    errors: [],
  }, false],
  ['reason mismatch', {
    items: [
      { type: 'report_incomplete', reason: 'First' },
      {
        type: 'add_comment',
        body: 'Review not published (BLOCKED): Second\n\nNo partial findings were published.',
      },
    ],
    errors: [],
  }, false],
  ['malformed reason', {
    items: [
      { type: 'report_incomplete', reason: 42 },
      {
        type: 'add_comment',
        body: 'Review not published (BLOCKED): 42\n\nNo partial findings were published.',
      },
    ],
    errors: [],
  }, false],
  ['empty reason', stopped('report_incomplete', ''), false],
  ['long reason', stopped('report_incomplete', 'x'.repeat(241)), false],
  ['multiline reason', stopped('report_incomplete', 'First\nSecond'), false],
  ['status trailing newline', {
    items: [
      { type: 'report_incomplete', reason: 'Reason' },
      {
        type: 'add_comment',
        body: 'Review not published (BLOCKED): Reason\n\nNo partial findings were published.\n',
      },
    ],
    errors: [],
  }, false],
  ['invalid json', rawJson('{'), false],
  ['null root', null, false],
  ['array root', [], false],
  ['string root', 'root', false],
  ['missing items', {}, false],
  ['null items', { items: null }, false],
  ['object items', { items: {} }, false],
  ['null item', { items: [null] }, false],
  ['array item', { items: [[]] }, false],
  ['string item', { items: ['noop'] }, false],
  ['missing item type', { items: [{}] }, false],
  ['null item type', { items: [{ type: null }] }, false],
  ['object item type', { items: [{ type: {} }] }, false],
  ['null errors', { items: [{ type: 'noop' }], errors: null }, false],
  ['object errors', { items: [{ type: 'noop' }], errors: {} }, false],
  ['string errors', { items: [{ type: 'noop' }], errors: 'error' }, false],
  ['nonstring error item', { items: [{ type: 'noop' }], errors: [null] }, false],
];

const mismatches = [];
for (const filename of [workflowSource, workflowLock]) {
  const script = extractScript(filename);
  for (const [name, input, accepted, becomesIncomplete = false] of cases) {
    const result = execute(script, input);
    if (result.error !== undefined) {
      mismatches.push(`${path.basename(filename)} ${name} threw instead of failing through core.setFailed: ${result.error}`);
    } else if ((result.failures.length === 0) !== accepted) {
      mismatches.push(
        `${path.basename(filename)} ${name} was ${result.failures.length === 0 ? 'accepted' : 'rejected'}: ${result.failures.join('; ')}`);
    } else if (accepted) {
      try {
        if (becomesIncomplete) {
          assert.deepEqual(result.output, stopped('report_incomplete', unreadableReason));
        } else {
          assert.deepEqual(result.output, input);
        }
        assert.equal(result.notices.length, becomesIncomplete ? 1 : 0);
      } catch (error) {
        mismatches.push(`${path.basename(filename)} ${name} published the wrong items: ${error.message}`);
      }
    } else {
      assert.equal(result.rawOutput, input?.rawJson ?? JSON.stringify(input),
        `${name} must not rewrite a rejected publication set.`);
    }
  }
}

assert.equal(extractScript(workflowSource), extractScript(workflowLock),
  'The source and compiled workflow publication preflight scripts differ.');
assert.deepEqual(mismatches, [], mismatches.join('\n'));

const compiledSafeOutputs = fs.readFileSync(workflowLock, 'utf8')
  .match(/^  safe_outputs:\r?\n([\s\S]*?)(?=^  [a-z_]+:)/m)?.[1];
assert.ok(compiledSafeOutputs, 'The compiled safe-outputs job must be extractable.');
const downloadIndex = compiledSafeOutputs.indexOf('name: Download agent output artifact');
const preflightIndex = compiledSafeOutputs.indexOf(`name: ${stepName}`);
const publishIndex = compiledSafeOutputs.indexOf('name: Process Safe Outputs');
assert.ok(downloadIndex >= 0 && downloadIndex < preflightIndex && preflightIndex < publishIndex,
  'Publication preflight must validate the downloaded payload inside safe outputs before processing.');
assert.equal(compiledSafeOutputs.split(
  'GH_AW_AGENT_OUTPUT: ${{ steps.setup-agent-output-env.outputs.GH_AW_AGENT_OUTPUT }}').length - 1, 2,
  'Preflight and the publisher must consume the same agent output file.');
const handlerConfig = JSON.parse(JSON.parse(
  compiledSafeOutputs.match(/GH_AW_SAFE_OUTPUTS_HANDLER_CONFIG: ("[^\r\n]+")/)?.[1]));
const messages = JSON.parse(JSON.parse(
  compiledSafeOutputs.match(/GH_AW_SAFE_OUTPUT_MESSAGES: ("[^\r\n]+")/)?.[1]));
assert.equal(handlerConfig.submit_pull_request_review.footer, 'always');
assert.equal(messages.footer,
  "React to each inline finding with 👍 if it was helpful or 👎 if it wasn't. If you give a 👎, please reply with what the review got wrong or missed so we can improve future reviews.");
assert.equal(handlerConfig.add_comment.footer, false);

console.log(`Validated ${cases.length} publication preflight cases against source and compiled lock.`);
