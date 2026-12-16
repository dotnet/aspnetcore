import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, realpathSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { basename, dirname, isAbsolute, join, relative, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { createObjectCache, guidancePaths, prepareCheckout, rightSideRanges, sealObjectCache, verifyCheckout } from "./checkout.mjs";
import { auditReview, complete, reviewGroups, scoreTrials, trialsInPlan, validateCohort } from "./results.mjs";
import { collectTrials } from "./collection.mjs";
import { estimateGuidanceTokens, prepareGuidance, verifyGuidance } from "./guidance.mjs";
import { reviewProfile, reviewSpec } from "./workflow.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const repo = realpathSync(resolve(here, "../../.."));
const load = path => JSON.parse(readFileSync(path, "utf8"));
const save = (path, data) => writeFileSync(path, `${JSON.stringify(data, null, 2)}\n`, { flag: "wx" });
const jsonLines = path => readFileSync(path, "utf8").trim().split(/\r?\n/).map(line => JSON.parse(line));
const sha = path => createHash("sha256").update(readFileSync(path)).digest("hex");
const profileHash = (profile, manifest) => createHash("sha256").update(JSON.stringify({ profile, manifest })).digest("hex");
const git = (cwd, ...args) => execFileSync("git", args, { cwd, encoding: "utf8" }).trim();
const currentProfile = () => reviewProfile(readFileSync(join(repo, ".github/workflows/pull-request-review.md"), "utf8"));
const [command, requestedDir, ...selection] = process.argv.slice(2);
if (command === "cli-version") {
    console.log(currentProfile().cliVersion);
    process.exit(0);
}
assert.ok(["prepare", "review", "collect", "judge", "score"].includes(command) && requestedDir,
    "Usage: run.mjs cli-version | prepare <new-run-dir> <case-id>... [--runs N] | prepare <new-run-dir> --full | review|collect|judge|score <run-dir>");
if (["prepare", "review", "judge"].includes(command)) {
    assert.ok(["linux", "darwin"].includes(process.platform) && process.getuid() > 0, "Use Linux, WSL, or macOS as an unprivileged user");
}
const runDir = command === "prepare"
    ? join(realpathSync(dirname(resolve(requestedDir))), basename(resolve(requestedDir)))
    : realpathSync(requestedDir);
const within = relative(repo, runDir);
assert.ok(within.startsWith(`..${sep}`) || within === ".." || isAbsolute(within), "Keep run data outside the checkout");
const specDir = join(runDir, "spec");
const skillDir = join(runDir, "skills");
const skill = join(skillDir, "code-review", "SKILL.md");
const guidanceDir = join(runDir, "guidance");
const planPath = join(runDir, "plan.json");
const workspaces = join(runDir, "checkouts");
const specPath = id => join(specDir, `${id}.vally.yaml`);
const casePath = join(here, "cases.json");
const cases = load(casePath);
validateCohort(cases);
const byId = new Map(cases.map(item => [item.id, item]));
const corpusHash = sha(casePath);

const plannedCases = groups => groups.flatMap(group => group.ids.map(id => ({ group, item: byId.get(id) })));

function prepare() {
    const profile = currentProfile();
    const groups = reviewGroups(cases, selection);
    const donor = realpathSync(process.env.REVIEW_OBJECT_STORE || git(repo, "rev-parse", "--path-format=absolute", "--git-common-dir"));
    const fetchMissing = !process.env.REVIEW_OBJECT_STORE;
    if (fetchMissing) {
        assert.equal(git(repo, "rev-parse", "--is-shallow-repository"), "false", "Use a non-shallow checkout");
    }
    mkdirSync(runDir, { mode: 0o700 });
    mkdirSync(specDir);
    mkdirSync(workspaces);
    const manifest = prepareGuidance(repo, guidanceDir);
    mkdirSync(dirname(skill), { recursive: true });
    copyFileSync(join(guidanceDir, ".github/skills/code-review/SKILL.md"), skill);
    const cache = createObjectCache(runDir, donor);
    for (const { group, item } of plannedCases(groups)) {
        const { id } = item;
        console.log(`Preparing ${id}`);
        prepareCheckout(cache, join(workspaces, id), item, { fetchMissing });
        save(specPath(id), reviewSpec(group, item, profile));
    }
    sealObjectCache(cache);
    save(planPath, { groups, selection, profile, manifest, profileHash: profileHash(profile, manifest), corpusHash, skillSha256: sha(skill) });
}

function review(plan, profile) {
    const tools = process.env.VALLY_TOOLS;
    assert.ok(tools && process.env.COPILOT_CLI_PATH, "Set VALLY_TOOLS and COPILOT_CLI_PATH");
    const output = join(runDir, "reviews");
    assert.equal(sha(skill), plan.skillSha256, "Prepared skill changed");
    verifyGuidance(guidanceDir, plan.manifest);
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
            { cwd: specDir, env: { ...process.env, COPILOT_HOME: join(runDir, "review-home"),
                REVIEW_SKILL_DIR: skillDir, REVIEW_GUIDANCE_DIR: guidanceDir, REVIEW_PLAN_PATH: planPath }, stdio: "inherit" });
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
    if (!trial.findings.some(finding => finding.line !== undefined)) {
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
    const hunkKeys = new Set();
    for (const finding of trial.findings) {
        const { path, line, summaryOnly } = finding;
        const normalized = path.replaceAll("\\", "/").replace(/^\.\//, "");
        const pathRanges = ranges.get(normalized);
        const hunk = pathRanges?.findIndex(([start, end]) => line >= start && line < end) ?? -1;
        if (hunk >= 0) {
            hunkKeys.add(JSON.stringify([normalized, hunk]));
        }
        if (summaryOnly === true) {
            findings.push(finding);
            continue;
        }
        if (hunk >= 0) {
            findings.push(finding);
            continue;
        }
        anchorErrors++;
        if (pathRanges) {
            findings.push({ ...finding, summaryOnly: true });
        }
    }
    return { ...trial, ...(hunkKeys.size ? { hunkKeys: [...hunkKeys] } : {}),
        ...(anchorErrors ? { status: findings.length ? "findings" : "no-findings", findings, anchorErrors } : {}) };
}

function collect(plan, profile) {
    const { cliVersion, model, tools: reviewTools } = profile;
    const output = join(runDir, "reviews");
    assert.ok(existsSync(output), "No saved reviewer output; run review before collect");
    const manifestPaths = new Set(plan.manifest.map(({ path }) => path));
    let count;
    if (manifestPaths.size) {
        assert.ok(process.env.VALLY_TOOLS, "Set VALLY_TOOLS to estimate guidance tokens");
        const require = createRequire(resolve(process.env.VALLY_TOOLS, "package.json"));
        const tokenizer = require("js-tiktoken").getEncoding("o200k_base");
        count = text => tokenizer.encode(text, [], []).length;
    }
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
    const stagedPathsByCase = new Map();
    const stagedPathsFor = id => {
        if (!stagedPathsByCase.has(id)) {
            stagedPathsByCase.set(id, guidancePaths(join(workspaces, id), byId.get(id), plan.manifest));
        }
        return stagedPathsByCase.get(id);
    };
    const { trials, warnings } = collectTrials(plan.groups, lines, (row, group, index) => {
        const { stimulus: id, trajectory, workspacePath } = row;
        assert.equal(row.model, model, "Unexpected reviewer model");
        assert.equal(realpathSync(workspacePath ?? trajectory.workDir), realpathSync(join(workspaces, id)), "Unexpected review checkout");
        verifyCheckout(join(workspaces, id), byId.get(id));
        assert.equal(sha(skill), plan.skillSha256, "Staged skill differs from the prepared skill");
        const events = jsonLines(join(resultsByCase.get(id), group.name, id, model, String(index), "events.jsonl"));
        auditReview(events, cliVersion, reviewTools);
        return count && { guidanceTokens: estimateGuidanceTokens(events, stagedPathsFor(id), readFileSync(skill, "utf8"), count) };
    }, checkAnchors);
    const data = { cliVersion, model, trials, warnings };
    const path = join(runDir, "trials.json");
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

function readJudgments() {
    const path = join(runDir, "judgments.json");
    const partialPath = join(runDir, "catch-receipts.jsonl");
    const judgments = existsSync(path) ? load(path) : null;
    const receipts = existsSync(partialPath) ? jsonLines(partialPath) : (judgments?.receipts ?? []);
    const usage = judgments?.receipts.length === receipts.length ? judgments.usage : null;
    return { receipts, usage };
}

function score(plan) {
    const { trials: saved, cliVersion, model, warnings } = load(join(runDir, "trials.json"));
    const trials = trialsInPlan(plan.groups, saved);
    const { receipts, usage: judgeUsage } = readJudgments();
    const metrics = scoreTrials(cases, trials, receipts);
    const reviewUsage = {
        nanoAiu: trials.reduce((sum, trial) => sum + (trial.nanoAiu ?? 0), 0),
        missing: trials.filter(trial => trial.nanoAiu == null).length,
    };
    const guidanceTokens = Object.fromEntries(trials.filter(trial => trial.guidanceTokens !== undefined)
        .map(trial => [trial.id, trial.guidanceTokens]));
    const summary = { model, cliVersion, warnings, reviewUsage, judgeUsage, guidanceTokens, ...metrics };
    writeFileSync(join(runDir, "summary.json"), `${JSON.stringify(summary, null, 2)}\n`);
    const statuses = Object.entries(summary.trialStatuses).map(([status, count]) => `${count} ${status}`).join(", ");
    console.log(`${summary.completedTrials} of ${summary.plannedTrials} complete (${statuses})`);
    for (const { id, status, reason } of summary.unfinishedTrials) {
        console.log(`${id}: ${status}${reason ? `: ${reason}` : ""}`);
    }
    for (const [label, scores] of Object.entries(summary.groups)) {
        for (const { id, kind, completed, planned, caught, findings, forbidden } of scores) {
            const result = kind === "must-find" ? `${caught}/${completed} caught (${planned} planned)`
                : `${findings} findings${kind === "must-not-raise" ? `, ${forbidden} forbidden` : ""} (${completed}/${planned} complete)`;
            console.log(`${id} [${label}]: ${result}`);
        }
    }
    for (const { id, path: file, line, claim, body, forbidden } of summary.controlDetails) {
        console.log(`${id}${forbidden ? " (forbidden)" : ""} ${line === undefined ? file : `${file}:${line}`}\n${claim}\n${body}`);
    }
    const cost = usage => usage ? `${usage.nanoAiu / 1e9} AI credits${usage.missing ? ` (${usage.missing} missing)` : ""}` : "not recorded";
    console.log(`Recorded reviewer usage: ${cost(reviewUsage)}; judge usage: ${cost(judgeUsage)}`);
    if (summary.unjudgedTrials.length) {
        console.error(`${summary.unjudgedTrials.length} trial(s) lack usable judge receipts; see summary.json`);
        process.exitCode = 1;
    }
}

if (command === "prepare") {
    prepare();
} else {
    assert.equal(selection.length, 0);
    const plan = load(planPath);
    assert.equal(plan.corpusHash, corpusHash, "The corpus changed after preparation; use the original checkout for this run");
    assert.deepEqual(plan.groups, reviewGroups(cases, plan.selection), "Prepared trial groups changed");
    const { profile, manifest } = plan;
    assert.ok(profile && Array.isArray(manifest), "Prepared review profile or guidance manifest missing");
    assert.equal(profileHash(profile, manifest), plan.profileHash, "Prepared review profile or manifest changed");
    if (command === "review") {
        assert.equal(plan.profileHash, profileHash(currentProfile(), manifest), "The /review profile changed after preparation; prepare a new run");
        review(plan, profile);
    } else if (command === "collect") {
        collect(plan, profile);
    } else if (command === "judge") {
        collect(plan, profile);
        const { judge } = await import("./catch-judge.mjs");
        if (await judge(runDir, cases, profile)) {
            process.exitCode = 1;
        }
    } else {
        score(plan);
    }
}
