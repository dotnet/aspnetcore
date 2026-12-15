// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { buildSpec, selectCases, summarize } from './replay.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const cases = JSON.parse(readFileSync(join(here, 'cases.json'), 'utf8'));
const prompt = readFileSync(join(here, 'replay-prompt.md'), 'utf8');
const sha = character => character.repeat(40);

test('builds one pinned stimulus per case and guidance commit', () =>
{
  const bug = { id: 'bug', pr: 1, head: sha('1'), baseTip: sha('2'), mergeBase: sha('3'), rubrics: ['catch it'] };
  const control = { id: 'control', pr: 2, head: sha('4'), baseTip: sha('5'), mergeBase: sha('6'), rubrics: [] };
  const guidance = [{ sha: sha('a') }, { sha: sha('b') }];
  const spec = buildSpec({ cases: [bug, control], guidance, source: '/repo', runs: 2, model: 'm', prompt });

  assert.deepEqual(spec.stimuli.map(item => item.name), [
    `bug-pr1-${sha('a').slice(0, 12)}`, `bug-pr1-${sha('b').slice(0, 12)}`,
    `control-pr2-${sha('a').slice(0, 12)}`, `control-pr2-${sha('b').slice(0, 12)}`,
  ]);
  const [first] = spec.stimuli;
  assert.equal(first.agent_environment.git.ref, sha('1'));
  const commands = first.agent_environment.commands;
  assert.match(commands[0], /^rm -rf \.github \.agents docs && git ls-files -z -- ':\(glob\)\*\*\/AGENTS\.md' \| xargs -0 rm -f$/);
  assert.match(commands[1], new RegExp(`^git checkout ${sha('a')} -- \\.github docs `));
  assert.equal(commands[2], `git diff --quiet ${sha('a')} -- .github .agents docs ':(glob)**/AGENTS.md'`);
  assert.match(commands[3], new RegExp(`git rev-parse ${sha('a')}:\\.github/skills/code-review/SKILL\\.md`));
  assert.match(first.prompt, new RegExp(`git diff ${sha('3')} ${sha('1')}`));
  assert.doesNotMatch(first.prompt, /\{\{/);
  assert.deepEqual(first.rubric, ['catch it']);
  assert.deepEqual(first.graders.map(grader => grader.type), ['skill-invocation', 'prompt']);

  const controlStimulus = spec.stimuli[2];
  assert.equal(controlStimulus.rubric, undefined);
  assert.deepEqual(controlStimulus.graders.map(grader => grader.type), ['skill-invocation']);
});

test('rejects guidance and pins that are not full SHAs', () =>
{
  const item = { id: 'bug', pr: 1, head: sha('1'), baseTip: sha('2'), mergeBase: sha('3'), rubrics: [] };
  assert.throws(() => buildSpec({ cases: [item], guidance: [{ sha: 'main' }], source: '/repo', runs: 1, model: 'm', prompt }), /not a full SHA/);
  assert.throws(() => buildSpec({ cases: [{ ...item, head: 'abc' }], guidance: [{ sha: sha('a') }], source: '/repo', runs: 1, model: 'm', prompt }), /no full head SHA/);
});

test('every selectable corpus case builds', () =>
{
  const selected = selectCases(cases, 'all');
  assert.ok(selected.length > 0);
  assert.ok(selected.every(item => !item.excluded));
  buildSpec({ cases: selected, guidance: [{ sha: sha('a') }], source: '/repo', runs: 1, model: 'm', prompt });
});

test('refuses unknown and excluded cases', () =>
{
  const excluded = cases.find(item => item.excluded);
  assert.throws(() => selectCases(cases, 'case-missing'), /Unknown case/);
  assert.throws(() => selectCases(cases, excluded.id), /excluded/);
});

test('summarizes a trial and keeps a malformed result distinct from a clean review', () =>
{
  const call = (id, toolName, args) => ({ type: 'tool_call', data: { toolCallId: id, toolName, arguments: args } });
  const result = (id, success) => ({ type: 'tool_result', data: { toolCallId: id, success } });
  const record = {
    type: 'trial-result',
    stimulus: 'bug-pr1',
    status: 'success',
    workspacePath: '/w',
    trajectory: {
      metrics: { tokenUsage: { cost: { amount: 2_500_000_000 } } },
      events: [
        call('1', 'skill', { skill: 'code-review' }), result('1', true),
        call('2', 'view', { path: '/w/docs/BlazorComponentsGuidance.md' }), result('2', true),
        call('3', 'view', { path: '/w/src/Components/AGENTS.md' }), result('3', false),
        call('4', 'bash', { command: 'b=abc; git show "$b:src/Components/AGENTS.md"; rg -n x .github/instructions/components.instructions.md' }), result('4', true),
        call('5', 'bash', { command: 'cat docs/CrossCuttingGuidance.md' }), result('5', false),
        { type: 'assistant_message', data: { content: 'STATUS: FINDINGS\n{"path":"single-reviewer","newFindings":[{"path":"a.cs","line":3,"claim":"c"}],"unresolved":[]}' } },
      ],
    },
    gradeResult: { details: [{ graderType: 'prompt', passed: true }] },
  };
  const trial = summarize(record);
  assert.equal(trial.stimulus, 'bug-pr1');
  assert.equal(trial.trialStatus, 'success');
  assert.equal(trial.credits, 2.5);
  assert.deepEqual(trial.skills, ['code-review']);
  assert.deepEqual(trial.guidanceViewed, ['docs/BlazorComponentsGuidance.md']);
  assert.deepEqual(trial.guidanceMentioned, ['.github/instructions/components.instructions.md']);
  assert.deepEqual(trial.guidanceAtCommit, ['$b:src/Components/AGENTS.md']);
  assert.equal(trial.status, 'FINDINGS');
  assert.equal(trial.findings.length, 1);
  assert.deepEqual(trial.grades, [{ grader: 'prompt', passed: true }]);

  const malformed = summarize({ trajectory: { events: [{ type: 'assistant_message', data: { content: 'STATUS: NO_FINDINGS\nnot json' } }] } });
  assert.equal(malformed.status, 'NO_FINDINGS');
  assert.equal(malformed.findings, null);
});

test('reports a trial that never ran instead of dropping it', () =>
{
  const trial = summarize({ type: 'trial-result', stimulus: 'bug-pr1', status: 'error', error: 'setup command failed', gradeResult: null, trajectory: null });
  assert.equal(trial.trialStatus, 'error');
  assert.equal(trial.error, 'setup command failed');
  assert.equal(trial.status, null);
  assert.equal(trial.findings, null);
});
