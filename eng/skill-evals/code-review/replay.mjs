// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Replays pinned pull requests through the code-review skill with plain Vally.
// `spec` writes a Vally spec. `show` prints the findings of each trial from Vally results.

import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';

const here = dirname(fileURLToPath(import.meta.url));
const shaPattern = /^[0-9a-f]{40}$/;
const guidancePaths = ['.github', 'docs', ':(glob)**/AGENTS.md'];
const skillPath = '.github/skills/code-review/SKILL.md';
const guidanceRead = /(\.github\/(?:skills|instructions)\/[^\s"'`]+|docs\/[^\s"'`]+\.md|(?:src\/[^\s"'`]+\/)?AGENTS\.md|copilot-instructions\.md)/g;

const judgePrompt = 'Grade only the review result: the last assistant message, which starts with `STATUS:` and holds a JSON object with `newFindings`. Read the end of the trajectory first. Do not grade the intermediate tool calls.';

const usage = `Usage:
  node replay.mjs spec --source REPO --cases ID[,ID...]|all --guidance REF[,REF...] --out PATH
    [--runs N] [--model MODEL]
  node replay.mjs show RESULTS.jsonl [RESULTS.jsonl...]`;

export function selectCases(cases, selector)
{
  if (selector === 'all') return cases.filter(item => !item.excluded);
  return selector.split(',').map(id =>
  {
    const item = cases.find(candidate => candidate.id === id);
    if (!item) throw new Error(`Unknown case: ${id}`);
    if (item.excluded) throw new Error(`Case ${id} is excluded.`);
    return item;
  });
}

export function buildSpec({ cases, guidance, source, runs, model, prompt })
{
  const stimuli = [];
  for (const item of cases)
  {
    for (const role of ['head', 'baseTip', 'mergeBase'])
      if (!shaPattern.test(item[role] ?? '')) throw new Error(`Case ${item.id} has no full ${role} SHA.`);
    for (const { sha } of guidance)
    {
      if (!shaPattern.test(sha)) throw new Error(`Guidance ${sha} is not a full SHA.`);
      const graders = [{ type: 'skill-invocation', config: { required: ['code-review'] } }];
      if (item.rubrics.length > 0) graders.push({ type: 'prompt', config: { prompt: judgePrompt } });
      stimuli.push({
        name: `${item.id}-pr${item.pr}-${sha.slice(0, 12)}`,
        prompt: prompt.replace(/\{\{(\w+)\}\}/g, (_, key) => String(item[key])),
        agent_environment: {
          git: { type: 'worktree', source, ref: item.head, timeout: '15m' },
          commandTimeout: '10m',
          commands: [
            `rm -rf .github && git checkout ${sha} -- ${guidancePaths.map(path => `'${path}'`).join(' ')}`,
            `test "$(git rev-parse ${sha}:${skillPath})" = "$(git hash-object ${skillPath})"`,
          ],
        },
        ...(item.rubrics.length > 0 ? { rubric: item.rubrics } : {}),
        graders,
      });
    }
  }
  return {
    name: 'code-review-replay',
    defaults: { runs, timeout: '40m', model, judge_model: 'claude-sonnet-5.5', judge_reasoning_effort: 'low' },
    stimuli,
  };
}

export function summarize(record)
{
  const events = record.trajectory?.events ?? [];
  const skills = [];
  const guidance = new Set();
  let final = '';
  for (const { type, data = {} } of events)
  {
    if (type === 'tool_call')
    {
      const args = typeof data.arguments === 'string' ? data.arguments : JSON.stringify(data.arguments ?? '');
      if (data.toolName === 'skill') skills.push(args.match(/"skill"\s*:\s*"([^"]+)"/)?.[1] ?? args);
      for (const match of args.matchAll(guidanceRead)) guidance.add(match[0]);
    }
    if (type === 'assistant_message' && data.content) final = data.content;
  }
  const status = final.match(/STATUS: (\w+)/)?.[1] ?? null;
  let findings = null;
  let unresolved = [];
  try
  {
    const result = JSON.parse(final.slice(final.indexOf('{'), final.lastIndexOf('}') + 1));
    findings = result.newFindings ?? [];
    unresolved = result.unresolved ?? [];
  }
  catch
  {
    // A missing or malformed result stays null so it is not read as a clean review.
  }
  return {
    stimulus: typeof record.stimulus === 'object' ? record.stimulus?.name : record.stimulus,
    credits: (record.trajectory?.metrics?.tokenUsage?.cost?.amount ?? 0) / 1e9,
    skills,
    guidance: [...guidance].sort(),
    grades: (record.gradeResult?.details ?? []).map(grade => ({ grader: grade.graderType ?? grade.name, passed: grade.passed })),
    status,
    findings,
    unresolved,
  };
}

function git(source, ...args)
{
  return execFileSync('git', ['-C', source, ...args], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
}

function writeSpec(values)
{
  for (const flag of ['source', 'cases', 'guidance', 'out'])
    if (!values[flag]) throw new Error(`Missing --${flag}.`);
  const source = resolve(values.source);
  const cases = selectCases(JSON.parse(readFileSync(join(here, 'cases.json'), 'utf8')), values.cases);
  const missing = cases.flatMap(item => ['head', 'baseTip', 'mergeBase']
    .filter(role => { try { git(source, 'cat-file', '-e', `${item[role]}^{commit}`); return false; } catch { return true; } })
    .map(role => `${item.id} ${role} ${item[role]} (fetch refs/pull/${item.pr}/head)`));
  if (missing.length > 0) throw new Error(`The source repository is missing pinned commits:\n  ${missing.join('\n  ')}`);
  const guidance = values.guidance.split(',').map(ref => ({ ref, sha: git(source, 'rev-parse', '--verify', `${ref}^{commit}`) }));
  const model = values.model ?? git(source, 'show', `${guidance[0].sha}:.github/workflows/pull-request-review.md`).match(/^model:\s*(\S+)/m)?.[1];
  if (!model) throw new Error('Specify --model. The hosted workflow has no top-level model.');
  const runs = Number(values.runs ?? 3);
  if (!Number.isInteger(runs) || runs < 1) throw new Error('--runs must be a positive integer.');
  const prompt = readFileSync(join(here, 'replay-prompt.md'), 'utf8');
  const spec = buildSpec({ cases, guidance, source, runs, model, prompt });
  // JSON is valid YAML, so Vally reads this file directly.
  writeFileSync(values.out, `${JSON.stringify(spec, null, 2)}\n`);
  for (const { ref, sha } of guidance) console.log(`guidance ${ref} = ${sha}`);
  console.log(`model ${model}`);
  console.log(`wrote ${spec.stimuli.length} stimuli x ${runs} runs to ${values.out}`);
}

function showResults(paths)
{
  let total = 0;
  for (const path of paths)
  {
    for (const line of readFileSync(path, 'utf8').split(/\r?\n/))
    {
      if (!line.trim()) continue;
      const record = JSON.parse(line);
      if (!record.trajectory) continue;
      const trial = summarize(record);
      total += trial.credits;
      console.log('='.repeat(80));
      console.log(`${trial.stimulus}  status=${trial.status ?? 'NONE'}  credits=${trial.credits.toFixed(2)}`);
      console.log(`skills: ${trial.skills.join(', ') || 'none'}`);
      console.log(`guidance read: ${trial.guidance.join(', ') || 'none'}`);
      console.log(`grades: ${trial.grades.map(grade => `${grade.grader}=${grade.passed}`).join(', ') || 'none'}`);
      if (trial.findings === null) console.log('  result JSON is missing or malformed');
      for (const finding of trial.findings ?? [])
        console.log(`  - [${finding.severity}/${finding.confidence}] ${finding.path}:${finding.line ?? '?'} ${finding.claim}`);
      for (const item of trial.unresolved)
        console.log(`  ? ${typeof item === 'string' ? item : JSON.stringify(item)}`);
    }
  }
  console.log('='.repeat(80));
  console.log(`total review credits ${total.toFixed(2)} (judge cost is not included)`);
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href)
{
  try
  {
    const [verb, ...args] = process.argv.slice(2);
    if (verb === 'spec')
    {
      const flags = ['source', 'cases', 'guidance', 'out', 'runs', 'model'];
      writeSpec(parseArgs({ args, options: Object.fromEntries(flags.map(flag => [flag, { type: 'string' }])) }).values);
    }
    else if (verb === 'show' && args.length > 0) showResults(args);
    else console.log(usage);
  }
  catch (error)
  {
    console.error(error.message);
    process.exitCode = 1;
  }
}
