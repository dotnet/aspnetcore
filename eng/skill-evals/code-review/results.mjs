import assert from "node:assert/strict";

const shaPattern = /^[a-f0-9]{40}$/;
const digestPattern = /^[a-f0-9]{64}$/;
const nonempty = value => typeof value === "string" && value.trim().length > 0;
export const complete = trial => ["findings", "no-findings"].includes(trial?.status);

export function plannedTrials(groups) {
    return groups.flatMap(group => group.ids.flatMap(caseId =>
        Array.from({ length: group.runs }, (_, index) => ({ id: `${caseId}/${index + 1}`, group, caseId, index }))));
}

export function trialsInPlan(groups, trials) {
    const byId = new Map(trials.map(trial => [trial.id, trial]));
    const expected = plannedTrials(groups);
    assert.equal(byId.size, trials.length, "Duplicate collected trial");
    const result = expected.map(({ id, caseId }) => {
        const trial = byId.get(id);
        assert.ok(!trial || trial.caseId === caseId, `Unexpected case for trial ${id}`);
        byId.delete(id);
        return trial ?? { id, caseId, status: "missing", findings: [], nanoAiu: null };
    });
    assert.equal(byId.size, 0, "Collected trials outside the plan");
    return result;
}

export function reviewGroups(cases, selection) {
    const active = cases.filter(item => !item.excluded);
    if (selection.length === 1 && selection[0] === "--full") {
        const corpus = active.filter(item => item.label !== "known-miss");
        return [
            { name: "code-review-must-find", runs: 3, ids: corpus.filter(item => item.rubrics.length).map(item => item.id) },
            { name: "code-review-controls", runs: 1, ids: corpus.filter(item => !item.rubrics.length).map(item => item.id) },
        ];
    }
    assert.ok(!selection.includes("--full"), "--full must be used on its own");
    const ids = [...selection];
    const runsIndex = ids.indexOf("--runs");
    let runs = 1;
    if (runsIndex !== -1) {
        const [, count] = ids.splice(runsIndex, 2);
        assert.ok(!ids.includes("--runs"), "Specify --runs at most once");
        assert.ok(/^(?:[1-9]|10)$/.test(count), "--runs must be an integer from 1 to 10");
        runs = Number(count);
    }
    assert.ok(ids.length >= 1 && ids.length <= 20 && new Set(ids).size === ids.length,
        "Select up to 20 distinct case IDs, or explicitly opt in with --full");
    for (const id of ids) {
        assert.ok(active.some(item => item.id === id), `Unknown or excluded case: ${id}`);
    }
    return [{ name: "code-review-sample", runs, ids }];
}

export function validateCohort(cases) {
    assert.ok(Array.isArray(cases) && cases.some(item => item.rubrics?.length) &&
        cases.some(item => item.rubrics?.length === 0), "Expected must-find and control cases");
    assert.equal(new Set(cases.map(item => item.id)).size, cases.length);
    assert.equal(new Set(cases.map(item => `${item.pr}/${item.head}`)).size, cases.length, "Duplicate PR and head pair");
    for (const item of cases) {
        assert.match(item.id, /^case-\d{2,}$/);
        assert.ok(Number.isInteger(item.pr) && item.pr > 0);
        for (const key of ["head", "baseTip", "mergeBase"]) {
            assert.match(item[key], shaPattern);
        }
        if (item.diffSha256 !== undefined) {
            assert.match(item.diffSha256, digestPattern);
        }
        assert.ok(Array.isArray(item.rubrics) && item.rubrics.every(nonempty));
        const knownMiss = item.label === "known-miss";
        assert.ok(!knownMiss || item.rubrics.length > 0, `Known-miss case ${item.id} requires at least one rubric`);
        if ((!knownMiss && item.rubrics.length) || item.fixCommit !== undefined) {
            assert.match(item.fixCommit, shaPattern, `Invalid or missing fix commit for ${item.id}`);
        }
        assert.ok(item.excluded === undefined || item.excluded === true);
        assert.ok(knownMiss || ["fresh batch", "added for a rule"].includes(item.label), `Invalid label for ${item.id}`);
        assert.ok(item.mustNotRaise === undefined || (!item.rubrics.length && nonempty(item.mustNotRaise)));
    }
}

export function parseReview(output) {
    const match = typeof output === "string" && /^STATUS: (FINDINGS|NO_FINDINGS|BLOCKED|INCOMPLETE)(?:\r?\n|$)/.exec(output);
    if (!match) {
        return { status: "malformed", findings: [], reason: "Missing review status" };
    }
    const status = match[1].toLowerCase().replaceAll("_", "-");
    const json = output.slice(match[0].length);
    if (status === "blocked" || status === "incomplete") {
        return { status, findings: [], reason: json.trim() };
    }
    try {
        return { status, findings: parseFindings(json, status) };
    } catch (error) {
        return { status: "malformed", findings: [], reason: error.message };
    }
}

function parseFindings(json, status) {
    const data = JSON.parse(json);
    assert.equal(data.path, "single-reviewer");
    for (const key of ["newFindings", "existingFeedbackCoverage", "unresolved"]) {
        assert.ok(Array.isArray(data[key]), `Missing review array: ${key}`);
    }
    const findings = data.newFindings;
    assert.ok(status === "findings" ? findings.length >= 1 : findings.length === 0);
    for (const { path, line, severity, confidence, claim, body, summaryOnly } of findings) {
        assert.ok(nonempty(path) && !/^(?:[/\\]|[A-Za-z]:)|(?:^|[/\\])\.\.(?:[/\\]|$)/.test(path));
        assert.ok(summaryOnly === undefined || typeof summaryOnly === "boolean");
        assert.ok((line === undefined && summaryOnly === true) || (Number.isInteger(line) && line > 0));
        assert.ok(["verified", "question"].includes(confidence));
        assert.ok([severity, claim, body].every(nonempty));
    }
    return findings;
}

export function rubricsFor(item) {
    return item.mustNotRaise ? [item.mustNotRaise] : item.rubrics;
}

function recordRubricOutcomes(score, id, trialStatus, matches) {
    score.rubricResults?.forEach((result, index) => {
        const status = matches ? (matches[index].length ? "caught" : "missed") : trialStatus;
        result[status]++;
        result.outcomes.push({ id, status });
    });
}

export function scoreTrials(cases, trials, receipts) {
    const byId = new Map(cases.filter(item => !item.excluded).map(item => [item.id, item]));
    const matchesById = new Map(receipts.map(receipt => [receipt.id, receipt]));
    const scores = new Map();
    const controlDetails = [];
    const unmatchedByTrial = {};
    const hunkSets = new Map();
    const unjudgedTrials = [];
    const unfinishedTrials = [];
    const trialStatuses = {};
    for (const trial of trials) {
        const item = byId.get(trial.caseId);
        assert.ok(item, `Unknown or excluded case: ${trial.caseId}`);
        const { id, label, rubrics, mustNotRaise } = item;
        const score = scores.get(id) ?? { id, label, kind: rubrics.length ? "must-find" : mustNotRaise ? "must-not-raise" : "control",
            planned: 0, completed: 0, anchorErrors: 0, ...(rubrics.length ? { caught: 0 } : { findings: 0, forbidden: 0 }),
            ...(label === "known-miss" ? { rubricResults: rubrics.map(rubric =>
                ({ rubric, caught: 0, missed: 0, unfinished: 0, unjudged: 0, outcomes: [] })) } : {}) };
        scores.set(id, score);
        score.planned++;
        score.anchorErrors += trial.anchorErrors ?? 0;
        if (!complete(trial)) {
            trialStatuses[trial.status] = (trialStatuses[trial.status] ?? 0) + 1;
            unfinishedTrials.push({ id: trial.id, status: trial.status, reason: trial.reason });
            recordRubricOutcomes(score, trial.id, "unfinished");
            continue;
        }
        const targets = rubricsFor(item);
        let matches = targets.map(() => []);
        if (trial.findings.length && targets.length) {
            const receipt = matchesById.get(trial.id);
            try {
                assert.ok(receipt, "Missing judge receipt");
                matches = parseMatches(JSON.stringify({ reviewId: trial.id, matches: receipt.matches }),
                    { reviewId: trial.id, rubrics: targets, findings: trial.findings });
            } catch (error) {
                unjudgedTrials.push({ id: trial.id, reason: error.message });
                unfinishedTrials.push({ id: trial.id, status: "unjudged", reason: error.message });
                trialStatuses.unjudged = (trialStatuses.unjudged ?? 0) + 1;
                recordRubricOutcomes(score, trial.id, "unjudged");
                continue;
            }
        }
        score.completed++;
        trialStatuses[trial.status] = (trialStatuses[trial.status] ?? 0) + 1;
        const matched = new Set(matches.flat());
        unmatchedByTrial[trial.id] = trial.findings.length - matched.size;
        if (rubrics.length) {
            const sets = hunkSets.get(id) ?? [];
            sets.push(new Set(trial.hunkKeys ?? []));
            hunkSets.set(id, sets);
            recordRubricOutcomes(score, trial.id, undefined, matches);
            if (matches.every(positions => positions.length)) {
                score.caught++;
            }
            continue;
        }
        const forbidden = new Set(mustNotRaise ? matches[0] : []);
        score.forbidden += forbidden.size;
        trial.findings.forEach((finding, index) => {
            const isForbidden = forbidden.has(index + 1);
            if (!isForbidden) {
                score.findings++;
            }
            controlDetails.push({ id, trial: trial.id, ...finding, forbidden: isForbidden });
        });
    }
    const groups = Object.fromEntries(["fresh batch", "added for a rule"].map(label =>
        [label, [...scores.values()].filter(score => score.label === label)]));
    const knownMisses = [...scores.values()].filter(score => score.label === "known-miss");
    if (knownMisses.length) {
        groups["known-miss"] = knownMisses;
    }
    const controls = [...scores.values()].filter(score => score.kind !== "must-find");
    const controlFindings = controls.reduce((sum, score) => sum + score.findings, 0);
    const anchorErrors = [...scores.values()].reduce((sum, score) => sum + score.anchorErrors, 0);
    const findingChurn = Object.fromEntries([...hunkSets].filter(([, sets]) => sets.length === 3)
        .map(([id, sets]) => {
            const similarity = (a, b) => {
                const union = new Set([...a, ...b]).size;
                return union ? [...a].filter(key => b.has(key)).length / union : 1;
            };
            const [a, b, c] = sets;
            return [id, 1 - (similarity(a, b) + similarity(a, c) + similarity(b, c)) / 3];
        }));
    const unmatchedFindings = Object.values(unmatchedByTrial).reduce((sum, count) => sum + count, 0);
    return { groups, controlFindings, controlDetails, unmatchedFindings, unmatchedByTrial, findingChurn, trialStatuses, plannedTrials: trials.length,
        completedTrials: trials.length - unfinishedTrials.length, unfinishedTrials, unjudgedTrials, anchorErrors };
}

export function auditReview(events, cliVersion, reviewTools) {
    const starts = events.filter(event => event.type === "session.start");
    assert.equal(starts.length, 1, "Expected one native reviewer session");
    assert.equal(starts[0].data.copilotVersion, cliVersion);
    assert.ok(!events.some(event => event.type.startsWith("subagent.")), "Unexpected subagent");
    const tools = events.filter(event => event.type === "tool.execution_start").map(event => event.data);
    assert.ok(tools.every(tool => reviewTools.includes(tool.toolName)), "Unexpected executed tool");
    const skills = tools.filter(tool => tool.toolName === "skill");
    assert.equal(skills.length, 1, "Expected one native skill invocation");
    assert.equal(skills[0].arguments.skill, "code-review");
    assert.ok(events.some(event => event.type === "tool.execution_complete" &&
        event.data.toolCallId === skills[0].toolCallId && event.data.success === true), "Skill did not load");
}

export function parseMatches(response, packet) {
    const { reviewId, matches, ...extra } = JSON.parse(response);
    assert.deepEqual(extra, {}, "Unexpected judge response fields");
    assert.equal(reviewId, packet.reviewId);
    assert.ok(Array.isArray(matches) && matches.length === packet.rubrics.length, "Invalid rubric result count");
    for (const positions of matches) {
        assert.ok(Array.isArray(positions) && new Set(positions).size === positions.length);
        assert.ok(positions.every(index => Number.isInteger(index) && index > 0 && index <= packet.findings.length));
    }
    return matches;
}
