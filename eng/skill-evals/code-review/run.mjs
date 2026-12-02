import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, realpathSync, writeFileSync } from "node:fs";
import { basename, dirname, isAbsolute, join, relative, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { createObjectCache, prepareCheckout, rightSideRanges, verifyCheckout } from "./checkout.mjs";
import { auditReview, complete, reviewGroups, scoreTrials, trialsInPlan, validateCohort } from "./results.mjs";
import { collectTrials } from "./collection.mjs";
import { reviewProfile, reviewSpec } from "./workflow.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const repo = realpathSync(resolve(here, "../../.."));
const load = path => JSON.parse(readFileSync(path, "utf8"));
const save = (path, data) => writeFileSync(path, `${JSON.stringify(data, null, 2)}\n`, { flag: "wx" });
const jsonLines = path => readFileSync(path, "utf8").trim().split(/\r?\n/).map(line => JSON.parse(line));
const sha = path => createHash("sha256").update(readFileSync(path)).digest("hex");
const profileHash = profile => createHash("sha256").update(JSON.stringify(profile)).digest("hex");
const git = (cwd, ...args) => execFileSync("git", args, { cwd, encoding: "utf8" }).trim();
const currentProfile = () => reviewProfile(readFileSync(join(repo, ".github/workflows/pull-request-review.md"), "utf8"));
const [command, requestedDir, ...selection] = process.argv.slice(2);
if (command === "cli-version") {
    console.log(currentProfile().cliVersion);
    process.exit(0);
}
assert.ok(["prepare", "review", "collect", "judge", "retry", "score"].includes(command) && requestedDir,
    "Usage: run.mjs cli-version | prepare <new-run-dir> <case-id>... | prepare <new-run-dir> --quick|--full|--replay <case-id> | review|collect|judge|retry|score <run-dir>");
if (["prepare", "review", "judge", "retry"].includes(command)) {
    assert.ok(process.platform === "linux" && process.getuid() > 0, "Use Linux or WSL as an unprivileged user");
}
const runDir = command === "prepare"
    ? join(realpathSync(dirname(resolve(requestedDir))), basename(resolve(requestedDir)))
    : realpathSync(requestedDir);
const within = relative(repo, runDir);
assert.ok(within.startsWith(`..${sep}`) || within === ".." || isAbsolute(within), "Keep run data outside the checkout");
const specDir = join(runDir, "spec");
const skillDir = join(runDir, "skills");
const skill = join(skillDir, "code-review", "SKILL.md");
const workspaces = join(runDir, "checkouts");
const specPath = id => join(specDir, `${id}.vally.yaml`);
const casePath = join(here, "cases.json");
const baselinePath = join(here, "baseline.json");
const cases = load(casePath);
const baseline = load(baselinePath);
validateCohort(cases);
const byId = new Map(cases.map(item => [item.id, item]));
const corpusHash = createHash("sha256").update(sha(casePath)).update(sha(baselinePath)).digest("hex");

const plannedCases = groups => groups.flatMap(group => group.ids.map(id => ({ group, item: byId.get(id) })));

function prepare() {
    const profile = currentProfile();
    const groups = reviewGroups(cases, baseline, selection);
    const donor = realpathSync(process.env.REVIEW_OBJECT_STORE || git(repo, "rev-parse", "--path-format=absolute", "--git-common-dir"));
    const fetchMissing = !process.env.REVIEW_OBJECT_STORE;
    if (fetchMissing) {
        assert.equal(git(repo, "rev-parse", "--is-shallow-repository"), "false", "Use a non-shallow checkout");
    }
    mkdirSync(runDir, { mode: 0o700 });
    mkdirSync(specDir);
    mkdirSync(workspaces);
    mkdirSync(dirname(skill), { recursive: true });
    copyFileSync(join(repo, ".github/skills/code-review/SKILL.md"), skill);
    const cache = createObjectCache(runDir, donor);
    for (const { group, item } of plannedCases(groups)) {
        const { id } = item;
        console.log(`Preparing ${id}`);
        prepareCheckout(cache, join(workspaces, id), item, { fetchMissing });
        save(specPath(id), reviewSpec(group, item, profile));
    }
    save(join(runDir, "plan.json"), { groups, selection, profile, profileHash: profileHash(profile), corpusHash, skillSha256: sha(skill) });
}

function review(plan, profile, attemptDir = runDir) {
    const tools = process.env.VALLY_TOOLS;
    assert.ok(tools && process.env.COPILOT_CLI_PATH, "Set VALLY_TOOLS and COPILOT_CLI_PATH");
    const output = join(attemptDir, "reviews");
    assert.equal(sha(skill), plan.skillSha256, "Prepared skill changed");
    const selected = plannedCases(plan.groups);
    for (const { group, item } of selected) {
        assert.deepEqual(load(specPath(item.id)), reviewSpec(group, item, profile), `Prepared eval spec changed: ${item.id}`);
        verifyCheckout(join(workspaces, item.id), item);
    }
    mkdirSync(output);
    for (const { item: { id } } of selected) {
        const caseOutput = join(output, id);
        mkdirSync(caseOutput);
        const result = spawnSync(join(tools, "node_modules/.bin/vally"), ["eval", "-e", specPath(id),
            "--executor-plugin", join(here, "readonly-executor.mjs"), "--backend", "local", "--workers", "1",
            "--max-retries", "0", "--in-place", "--workspace", join(workspaces, id), "--output-dir", caseOutput],
            { cwd: specDir, env: { ...process.env, COPILOT_HOME: join(attemptDir, "review-home"), REVIEW_SKILL_DIR: skillDir }, stdio: "inherit" });
        if (result.error) {
            throw result.error;
        }
        if (result.signal) {
            throw new Error(`${id}: Vally interrupted by ${result.signal}; use collect to recover saved trials`);
        }
        if (result.status !== 0) {
            console.error(`${id}: Vally exited with ${result.status}; use collect to recover saved trials without rerunning`);
            process.exitCode = 1;
        }
    }
}

const anchorRanges = new Map();
function checkAnchors(trial) {
    if (!trial.findings.some(finding => finding.summaryOnly !== true)) {
        return trial;
    }
    if (!anchorRanges.has(trial.caseId)) {
        const directory = join(workspaces, trial.caseId);
        const item = byId.get(trial.caseId);
        anchorRanges.set(trial.caseId, rightSideRanges(directory, item));
    }
    const ranges = anchorRanges.get(trial.caseId);
    let anchorErrors = 0;
    const findings = [];
    for (const finding of trial.findings) {
        const { path, line, summaryOnly } = finding;
        if (summaryOnly === true) {
            findings.push(finding);
            continue;
        }
        const pathRanges = ranges.get(path.replaceAll("\\", "/").replace(/^\.\//, ""));
        if (pathRanges?.some(([start, end]) => line >= start && line < end)) {
            findings.push(finding);
            continue;
        }
        anchorErrors++;
        if (pathRanges) {
            findings.push({ ...finding, summaryOnly: true });
        }
    }
    return anchorErrors ? { ...trial, status: findings.length ? "findings" : "no-findings", findings, anchorErrors } : trial;
}

function collect(plan, profile, attemptDir = runDir) {
    const { cliVersion, model, tools: reviewTools } = profile;
    const output = join(attemptDir, "reviews");
    assert.ok(existsSync(output), "No saved reviewer output; run review before collect");
    const resultsByCase = new Map();
    const lines = plannedCases(plan.groups).flatMap(({ item: { id } }) => {
        const caseOutput = join(output, id);
        const dirs = existsSync(caseOutput) ? readdirSync(caseOutput, { withFileTypes: true }).filter(entry => entry.isDirectory()) : [];
        assert.ok(dirs.length <= 1, `${id}: expected at most one Vally result directory`);
        const results = dirs.length ? join(caseOutput, dirs[0].name) : caseOutput;
        resultsByCase.set(id, results);
        const raw = join(results, "results.jsonl");
        return existsSync(raw) ? readFileSync(raw, "utf8").split(/\r?\n/) : [];
    });
    const { trials, warnings } = collectTrials(plan.groups, lines, (row, group, index) => {
        const { stimulus: id, trajectory, workspacePath } = row;
        assert.equal(row.model, model, "Unexpected reviewer model");
        assert.equal(realpathSync(workspacePath ?? trajectory.workDir), realpathSync(join(workspaces, id)), "Unexpected review checkout");
        verifyCheckout(join(workspaces, id), byId.get(id));
        assert.equal(sha(skill), plan.skillSha256, "Staged skill differs from the prepared skill");
        const events = jsonLines(join(resultsByCase.get(id), group.name, id, model, String(index), "events.jsonl"));
        const nanoAiu = auditReview(events, cliVersion, reviewTools);
        const cost = trajectory.metrics.tokenUsage.cost;
        assert.equal(cost.unit, "nano-aiu");
        assert.ok(Number.isSafeInteger(cost.amount), "Invalid Vally usage");
        if (cost.amount !== nanoAiu) {
            return `${id}/${index + 1}: native reviewer usage (${nanoAiu}) differs from Vally (${cost.amount}) nano-aiu; retaining Vally usage`;
        }
    }, checkAnchors);
    const data = { cliVersion, model, trials, warnings };
    const path = join(attemptDir, "trials.json");
    if (existsSync(path)) {
        assert.deepEqual(load(path), data, "Saved reviewer data changed; do not score using stale judge receipts");
    } else {
        save(path, data);
    }
    for (const warning of warnings) {
        console.error(warning);
    }
    const missingCosts = trials.filter(trial => trial.nanoAiu === null).length;
    const unfinished = trials.filter(trial => !complete(trial));
    for (const { id, status, reason } of unfinished) {
        console.error(`${id}: ${status}${reason ? `: ${reason}` : ""}`);
    }
    console.log(`Collected ${trials.length} trials (${unfinished.length} unfinished); ${missingCosts} without a Vally usage receipt`);
    return trials;
}

function readJudgments(attemptDir) {
    const path = join(attemptDir, "judgments.json");
    const partialPath = join(attemptDir, "catch-receipts.jsonl");
    const judgments = existsSync(path) ? load(path) : null;
    const receipts = existsSync(partialPath) ? jsonLines(partialPath) : (judgments?.receipts ?? []);
    const judgeNanoAiu = judgments?.receipts.length === receipts.length ? judgments.judgeNanoAiu : null;
    return { receipts, judgeNanoAiu };
}

const retryDir = join(runDir, "retry");
const retrySelection = join(retryDir, "cases.json");
const isQuick = plan => plan.selection[0] === "--quick";
const retryableCaseIds = trials => trials.filter(trial => !complete(trial)).map(trial => trial.caseId);
const retryPlan = (plan, ids) => ({ ...plan,
    groups: plan.groups.map(group => ({ ...group, ids: group.ids.filter(id => ids.has(id)) })) });

function readAttempts(plan) {
    const { trials: saved, cliVersion, model, warnings } = load(join(runDir, "trials.json"));
    const initial = trialsInPlan(plan.groups, saved);
    const first = readJudgments(runDir);
    if (!existsSync(retrySelection)) {
        return { trials: initial, attempts: initial, cliVersion, model, warnings, ...first, retriedTrials: 0 };
    }

    assert.ok(isQuick(plan), "Only quick trials can be retried");
    const selected = load(retrySelection);
    const ids = new Set(selected);
    const retryable = new Set(retryableCaseIds(initial));
    assert.ok(ids.size && ids.size === selected.length && [...ids].every(id => retryable.has(id)),
        "Retry selection must contain distinct cases with failed quick reviews");
    const groups = retryPlan(plan, ids).groups;
    const path = join(retryDir, "trials.json");
    const retry = existsSync(path) ? load(path) : { trials: [], warnings: [] };
    const second = readJudgments(retryDir);
    const replacements = trialsInPlan(groups, retry.trials);
    const byId = new Map(replacements.map(trial => [trial.id, trial]));
    return {
        trials: initial.map(trial => byId.get(trial.id) ?? trial),
        attempts: [...initial, ...replacements], cliVersion, model, warnings: [...warnings, ...retry.warnings],
        receipts: [...first.receipts.filter(receipt => !byId.has(receipt.id)), ...second.receipts],
        judgeNanoAiu: [first, second].some(attempt => attempt.judgeNanoAiu === null) ? null : first.judgeNanoAiu + second.judgeNanoAiu,
        retriedTrials: replacements.length, retryIds: new Set(replacements.map(trial => trial.id)),
    };
}

async function retryUnfinished(plan, profile) {
    assert.ok(isQuick(plan), "Only quick trials can be retried");
    assert.ok(!existsSync(retryDir), "The quick retry was already started; use score to read the saved attempts");
    const ids = retryableCaseIds(collect(plan, profile));
    if (!ids.length) {
        console.log("No quick reviews eligible for retry.");
        return;
    }
    mkdirSync(retryDir, { mode: 0o700 });
    save(retrySelection, ids);
    const selected = retryPlan(plan, new Set(ids));
    review(selected, profile, retryDir);
    collect(selected, profile, retryDir);
    const { judge } = await import("./catch-judge.mjs");
    if (await judge(retryDir, cases, baseline, profile)) {
        process.exitCode = 1;
    }
}

function score(plan) {
    const { trials, attempts, cliVersion, model, warnings, receipts, judgeNanoAiu, retriedTrials, retryIds } = readAttempts(plan);
    const metrics = scoreTrials(cases, baseline, trials, receipts, isQuick(plan));
    const reviewNanoAiu = attempts.reduce((sum, trial) => sum + (trial.nanoAiu ?? 0), 0);
    const malformedTrials = attempts.filter(trial => trial.status === "malformed").length;
    const full = plan.selection[0] === "--full";
    const failureThreshold = isQuick(plan) ? 2 : full ? 4 : undefined;
    const count = metrics.trialStatuses.malformed ?? 0;
    const malformedGate = failureThreshold === undefined ? undefined
        : { count, plannedTrials: metrics.plannedTrials, failureThreshold, passed: count < failureThreshold };
    const unfinished = metrics.unfinishedTrials.length;
    const fullCompleteness = full
        ? { status: unfinished ? "incomplete" : "complete", plannedTrials: metrics.plannedTrials, unfinished, advisory: true }
        : undefined;
    const retryCompletedTrials = retriedTrials - metrics.unfinishedTrials.filter(trial => retryIds?.has(trial.id)).length;
    const summary = { model, cliVersion, baseline: baseline.configuration, reviewNanoAiu, judgeNanoAiu, warnings,
        retriedTrials, retryCompletedTrials, malformedTrials, malformedGate, fullCompleteness, ...metrics };
    writeFileSync(join(runDir, "summary.json"), `${JSON.stringify(summary, null, 2)}\n`);
    for (const { id, path: file, line, claim, body } of summary.newControlFindings) {
        console.log(`${id} ${line === undefined ? file : `${file}:${line}`}\n${claim}\n${body}`);
    }
    console.log(`Recorded reviewer usage: ${reviewNanoAiu / 1e9} AI credits; judge usage: ${judgeNanoAiu === null ? "not recorded" : `${judgeNanoAiu / 1e9} AI credits`}`);
    if (!summary.mustFindComplete) {
        console.log("Must-find review coverage is incomplete; unfinished cases cannot establish a loss.");
    }
    if (fullCompleteness) {
        const statuses = Object.entries(summary.trialStatuses).map(([status, count]) => `${status}: ${count}`).join(", ");
        console.log(`Advisory full completeness: ${fullCompleteness.status} (${unfinished}/${fullCompleteness.plannedTrials} unfinished; ${statuses})`);
    }
    if (malformedGate) {
        console.log(`Malformed-trial check: ${malformedGate.passed ? "met" : "not met"} (${count}/${malformedGate.plannedTrials} malformed; fails at ${failureThreshold})`);
    }
    if (summary.quickGate) {
        const { passed, catches, pairedFindings, controlLimit, unpairedControls } = summary.quickGate;
        console.log(`Advisory quick check: ${passed ? "met" : "not met"} (${catches}/7 catches, ${pairedFindings}/${controlLimit} paired control findings, ${summary.unfinishedTrials.length} unfinished, ${retriedTrials} retried)`);
        for (const { id, baselineStatus, statuses, findings } of unpairedControls) {
            const candidate = Object.entries(statuses).map(([status, count]) => `${status}: ${count}`).join(", ");
            console.log(`Unpaired control ${id}: baseline ${baselineStatus}; candidate ${candidate}; ${findings} ordinary findings (not compared)`);
        }
    }
    if (summary.unjudgedTrials.length) {
        console.error(`${summary.unjudgedTrials.length} trial(s) lack usable judge receipts; see summary.json`);
    }
    if (summary.unjudgedTrials.length) {
        process.exitCode = 1;
    }
}

if (command === "prepare") {
    prepare();
} else {
    assert.equal(selection.length, 0);
    const plan = load(join(runDir, "plan.json"));
    assert.equal(plan.corpusHash, corpusHash, "The corpus changed after preparation; use the original checkout for this run");
    assert.deepEqual(plan.groups, reviewGroups(cases, baseline, plan.selection), "Prepared trial groups changed");
    const { profile } = plan;
    assert.ok(profile, "Prepared review profile missing");
    assert.equal(profileHash(profile), plan.profileHash, "Prepared review profile changed");
    if (command === "review" || command === "retry") {
        assert.equal(plan.profileHash, profileHash(currentProfile()), "The /review profile changed after preparation; prepare a new run");
        if (command === "retry") {
            await retryUnfinished(plan, profile);
        } else {
            review(plan, profile);
        }
    } else if (command === "collect") {
        collect(plan, profile);
    } else if (command === "judge") {
        collect(plan, profile);
        const { judge } = await import("./catch-judge.mjs");
        let unjudged = await judge(runDir, cases, baseline, profile);
        if (existsSync(join(retryDir, "trials.json"))) {
            unjudged += await judge(retryDir, cases, baseline, profile);
        }
        if (unjudged) {
            process.exitCode = 1;
        }
    } else {
        score(plan);
    }
}
