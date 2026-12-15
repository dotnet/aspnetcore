const autoWorkflow = 'pull-request-review-auto.lock.yml';
const manualWorkflow = 'pull-request-review.lock.yml';
const marker = '<!-- automatic-pr-review-state:v1 -->';
const hour = 60 * 60 * 1000;
const maxAttempts = 2;
const headSha = /^[a-f0-9]{40}$/;
const completed = ['published', 'noop', 'previewed'];

function integer(value, label, min, max) {
  const parsed = Number(value);
  if (!Number.isSafeInteger(parsed) || String(parsed) !== value || parsed < min || parsed > max) {
    throw new Error(`${label} must be an integer from ${min} to ${max}.`);
  }
  return parsed;
}

function excluded(pr) {
  return pr.user.type === 'Bot' ||
    /^(dotnet-maestro|dependabot|dotnet-release-bot|github-actions|dotnet-bot)(\[bot\])?$/i.test(pr.user.login) ||
    /^(?:\s*\[(?:test[- ]quarantine|servicing|backport|codeflow|vmr|merge)\]|(?:backport|merge|(?:vmr |codeflow )?source[- ]flow)\b)/i.test(pr.title) ||
    pr.labels.some(({ name }) => /^(?:backport|servicing|test[- ]quarantine|vmr|codeflow)(?:$|[-:/ ])/i.test(name));
}

function reviewerFile(path) {
  return /^\.github\/(?:workflows\/pull-request-review[./-]|scripts\/pull-request-review[./-]|skills\/code-review(?:\/|$)|evals?\/)/i.test(path);
}

function nonProductFile(path) {
  return /^(?:\.github|\.azure|eng|docs?)\//i.test(path) ||
    /(?:^|\/)(?:README|CHANGELOG|CONTRIBUTING|CODE-OF-CONDUCT|LICENSE|NOTICE)(?:[.-]|$)/i.test(path) ||
    /\.(?:md|mdx|rst|adoc)$/i.test(path) ||
    /^(?:azure-pipelines|build|restore)(?:[.-]|$)/i.test(path);
}

function docCommentOnly(file) {
  if (!file.filename.endsWith('.cs') || file.status !== 'modified' || !file.patch) return false;
  const changed = file.patch.split('\n').filter(line => /^[+-]/.test(line));
  return changed.length === file.additions + file.deletions && changed.length > 0 &&
    changed.every(line => /^[+-]\s*\/\/\//.test(line));
}

function validActive(active, attempts) {
  return active === undefined || (headSha.test(active.sha) && Number.isSafeInteger(active.at) &&
    active.at > 0 && /^\d+-1-\d+-[12]$/.test(active.id) && attempts >= 1 &&
    (active.run === undefined || (Number.isSafeInteger(active.run) && active.run > 0)));
}

module.exports = async ({ github, context, core }) => {
  const { LIVE, CUTOFF, TRACKING_ISSUE, QUIET_MINUTES, MANUAL_RESERVE, PR_OVERRIDE } = process.env;
  const live = LIVE === 'true';
  const scope = context.repo;
  const now = Date.now();
  const quiet = integer(QUIET_MINUTES || '15', 'Quiet window', 10, 15) * 60000;
  const reserve = integer(MANUAL_RESERVE || '2', 'Manual reserve', 1, 9);
  const override = PR_OVERRIDE ? integer(PR_OVERRIDE, 'PR override', 1, Number.MAX_SAFE_INTEGER) : undefined;
  if (!CUTOFF || !TRACKING_ISSUE) {
    const message = 'Set AUTO_REVIEW_CREATED_AFTER and AUTO_REVIEW_TRACKING_ISSUE before scanning.';
    if (live) throw new Error(message);
    core.notice(message);
    return;
  }
  const cutoff = Date.parse(CUTOFF);
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$/.test(CUTOFF) ||
      !Number.isFinite(cutoff) || new Date(cutoff).toISOString() !== CUTOFF.replace('Z', '.000Z')) {
    throw new Error('AUTO_REVIEW_CREATED_AFTER must be a UTC timestamp such as 2026-12-15T00:00:00Z.');
  }
  const issue_number = integer(TRACKING_ISSUE, 'Tracking issue', 1, Number.MAX_SAFE_INTEGER);
  const { data: issue } = await github.rest.issues.get({ ...scope, issue_number });
  if (issue.pull_request || issue.state !== 'open' || issue.locked !== true) {
    throw new Error('The tracking issue must be an open, locked issue.');
  }
  const prefix = `${marker}\n\`\`\`json\n`;
  const suffix = '\n```';
  const body = issue.body?.trim() ?? '';
  if (body !== marker && (!body.startsWith(prefix) || !body.endsWith(suffix))) {
    throw new Error(`Initialize a dedicated tracking issue with ${marker} as its entire body.`);
  }
  const state = body === marker ? { entries: {} } : JSON.parse(body.slice(prefix.length, -suffix.length));
  if (!state.entries || typeof state.entries !== 'object' || Array.isArray(state.entries)) {
    throw new Error('Invalid automatic review tracking state.');
  }
  for (const [number, entry] of Object.entries(state.entries)) {
    integer(number, 'Tracked PR number', 1, Number.MAX_SAFE_INTEGER);
    if (!entry || !headSha.test(entry.sha) || !Number.isSafeInteger(entry.firstSeen) ||
        !Number.isSafeInteger(entry.attempts) || entry.attempts < 0 || entry.attempts > maxAttempts ||
        !validActive(entry.active, entry.attempts) ||
        (entry.done !== undefined && !completed.includes(entry.done))) {
      throw new Error(`Invalid tracking state for #${number}.`);
    }
  }
  let saved = body;
  async function save() {
    const updated = prefix + JSON.stringify(state) + suffix;
    if (updated.length > 60000) {
      throw new Error('The tracking issue is at capacity. Rotate it with a new creation cutoff before resuming.');
    }
    if (updated !== saved) {
      await github.rest.issues.update({ ...scope, issue_number, body: updated });
      saved = updated;
    }
  }

  const runTitle = (number, { sha, id }) => `Auto review #${number} at ${sha} (${id})`;
  async function runs(workflow_id, created) {
    const found = [];
    for await (const page of github.paginate.iterator(github.rest.actions.listWorkflowRuns, {
      ...scope, workflow_id, created: `>=${new Date(created).toISOString()}`, per_page: 100,
    })) {
      found.push(...page.data);
      if (found.length >= 1000) throw new Error(`The Actions run query for ${workflow_id} reached its result limit.`);
    }
    return found;
  }

  for (const [number, entry] of Object.entries(state.entries)) {
    if (!entry.active) continue;
    const active = entry.active;
    const run = active.run
      ? (await github.rest.actions.getWorkflowRun({ ...scope, run_id: active.run })).data
      : (await runs(autoWorkflow, active.at - 60000)).find(item => item.display_title === runTitle(number, active));
    if (!run) {
      if (now - active.at < 2 * hour) continue;
      core.warning(`#${number}: No run found for reserved dispatch ${active.id}.`);
      delete entry.active;
      entry.retryAt = now + quiet;
      continue;
    }
    if (run.display_title !== runTitle(number, active) || run.event !== 'workflow_dispatch' ||
        run.actor?.login !== 'github-actions[bot]' || run.head_branch !== 'main' ||
        run.path !== `.github/workflows/${autoWorkflow}`) {
      throw new Error(`Run ${run.id} does not match the reserved dispatch for #${number}.`);
    }
    active.run = run.id;
    if (run.status !== 'completed') continue;
    const reviews = github.paginate.iterator(github.rest.pulls.listReviews, {
      ...scope, pull_number: Number(number), per_page: 100,
    });
    for await (const page of reviews) {
      if (page.data.some(review => review.user?.login === 'github-actions[bot]' &&
          review.state === 'COMMENTED' && review.commit_id === active.sha &&
          review.body?.split(/\r?\n/).includes(`Automatic review run: ${run.id}`))) {
        entry.done = 'published';
        break;
      }
    }
    if (!entry.done && run.conclusion === 'success') {
      const jobs = await github.paginate(github.rest.actions.listJobsForWorkflowRun, {
        ...scope, run_id: run.id, per_page: 100,
      });
      const steps = jobs.find(job => job.name === 'safe_outputs' && job.conclusion === 'success')?.steps ?? [];
      if (steps.some(step => step.name === 'Record automatic review no-op' && step.conclusion === 'success')) {
        entry.done = 'noop';
      } else if (steps.some(step => step.name === 'Record automatic review preview' && step.conclusion === 'success')) {
        entry.done = 'previewed';
      }
    }
    if (!entry.done) entry.retryAt = now + quiet;
    delete entry.active;
    core.info(`#${number}: Run ${run.id} ${entry.done ?? `did not complete the review (${run.conclusion})`}.`);
  }

  const candidates = [];
  if (override) {
    candidates.push((await github.rest.pulls.get({ ...scope, pull_number: override })).data);
  } else {
    for await (const page of github.paginate.iterator(github.rest.pulls.list, {
      ...scope, state: 'open', base: 'main', sort: 'created', direction: 'desc', per_page: 100,
    })) {
      candidates.push(...page.data.filter(pr => Date.parse(pr.created_at) > cutoff));
      if (page.data.some(pr => Date.parse(pr.created_at) <= cutoff)) break;
    }
  }
  candidates.sort((a, b) => a.created_at.localeCompare(b.created_at) || a.number - b.number);

  const eligible = [];
  for (const candidate of candidates) {
    const number = candidate.number;
    const skip = reason => core.info(`#${number}: ${reason}.`);
    if (candidate.state !== 'open' || candidate.base.ref !== 'main' || Date.parse(candidate.created_at) <= cutoff ||
        candidate.draft || excluded(candidate)) {
      skip('outside the Phase 1 eligibility rules');
      continue;
    }
    let entry = state.entries[number];
    if (entry?.done || entry?.active) continue;
    if (!headSha.test(candidate.head.sha)) throw new Error(`#${number}: Invalid PR head SHA.`);
    if (!entry || entry.sha !== candidate.head.sha) {
      entry = state.entries[number] = { sha: candidate.head.sha, firstSeen: now, attempts: 0 };
    }
    if (now - entry.firstSeen < quiet) {
      skip('waiting for the head SHA quiet window');
      continue;
    }
    if (entry.attempts >= maxAttempts || now < entry.retryAt) continue;

    const params = { ...scope, pull_number: number, per_page: 100 };
    const { data: pr } = await github.rest.pulls.get(params);
    if (pr.state !== 'open' || pr.draft || pr.head.sha !== entry.sha || pr.base.ref !== 'main' ||
        pr.mergeable !== true || excluded(pr)) {
      skip('PR changed, conflicts, or GitHub has not calculated mergeability');
      continue;
    }
    const files = await github.paginate(github.rest.pulls.listFiles, params);
    const paths = files.flatMap(file => [file.filename, ...(file.previous_filename ? [file.previous_filename] : [])]);
    if (files.length !== pr.changed_files || paths.some(reviewerFile) ||
        files.every(file => (nonProductFile(file.filename) &&
          (!file.previous_filename || nonProductFile(file.previous_filename))) || docCommentOnly(file))) {
      skip('reviewer tooling, non-product changes, or an incomplete file list');
      continue;
    }
    const comments = github.paginate.iterator(github.rest.issues.listComments, { ...scope, issue_number: number, per_page: 100 });
    let manual = false;
    for await (const page of comments) {
      if (page.data.some(comment => /^\/review(?:\s|$)/m.test(comment.body ?? '') &&
          ['OWNER', 'MEMBER', 'COLLABORATOR'].includes(comment.author_association))) {
        manual = true;
        break;
      }
    }
    if (manual) {
      skip('an existing maintainer /review request');
      continue;
    }
    eligible.push([number, entry]);
  }
  await save();
  if (!eligible.length) return;

  async function capacity() {
    const since = Date.now() - hour;
    const [automatic, manual] = await Promise.all([runs(autoWorkflow, since), runs(manualWorkflow, since)]);
    const seen = new Set(automatic.map(run => run.display_title));
    const invisible = Object.entries(state.entries).filter(([number, { active }]) =>
      active && active.at >= since && !seen.has(runTitle(number, active))).length;
    const used = [...automatic, ...manual].filter(run => run.conclusion !== 'skipped').length + invisible;
    return Math.max(0, 10 - reserve - used);
  }

  let remaining = await capacity();
  for (const [number, entry] of eligible) {
    if (remaining === 0) break;
    if (!live) {
      core.notice(`Dry run: would dispatch #${number} at ${entry.sha}.`);
      remaining--;
      continue;
    }
    const { data: pr } = await github.rest.pulls.get({ ...scope, pull_number: number });
    if (pr.state !== 'open' || pr.draft || pr.mergeable !== true || pr.head.sha !== entry.sha ||
        pr.base.ref !== 'main' || excluded(pr)) continue;
    if (await capacity() === 0) break;
    entry.attempts++;
    const active = entry.active = {
      sha: entry.sha,
      at: Date.now(),
      id: `${context.runId}-1-${number}-${entry.attempts}`,
    };
    await save();
    const { data } = await github.request('POST /repos/{owner}/{repo}/actions/workflows/{workflow_id}/dispatches', {
      ...scope, workflow_id: autoWorkflow, ref: 'main', return_run_details: true,
      inputs: {
        pr_number: String(number), pr_head_sha: entry.sha,
        dispatcher_run_id: String(context.runId), dispatch_id: active.id,
      },
    });
    if (!Number.isSafeInteger(data?.workflow_run_id) || data.workflow_run_id <= 0) {
      throw new Error(`No worker run ID returned for #${number}. Reconcile the reservation before retrying.`);
    }
    active.run = data.workflow_run_id;
    await save();
    core.notice(`Dispatched #${number} at ${entry.sha} in worker run ${active.run}.`);
    remaining--;
  }
};
