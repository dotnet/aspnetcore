import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, realpathSync, writeFileSync } from "node:fs";
import { basename, dirname, isAbsolute, join, relative, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { createObjectCache, prepareCheckout, rightSideRanges, verifyCheckout } from "./checkout.mjs";
import { auditReview, complete, reviewGroups, scoreTrials, validateCohort } from "./results.mjs";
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
assert.ok(["prepare", "review", "collect", "judge", "score"].includes(command) && requestedDir,
    "Usage: run.mjs cli-version | prepare <new-run-dir> <case-id>... | prepare <new-run-dir> --quick|--full|--replay <case-id> | review|collect|judge|score <run-dir>");
if (["prepare", "review", "judge"].includes(command)) {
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

function preparedProfile(plan) {
    let profile = plan.profile;
    if (profile === undefined) {
        // Earlier plans stored the hash and the same profile fields in each per-case spec.
        const spec = load(specPath(plan.groups[0].ids[0]));
        profile = {
            model: spec.defaults.model,
            cliVersion: spec.agent_environment.env.REVIEW_EXPECTED_CLI_VERSION,
            tools: spec.agent_environment.env.REVIEW_TOOLS.split(","),
            timeout: spec.defaults.timeout,
            prompt: spec.stimuli[0].prompt,
        };
    }
    assert.equal(profileHash(profile), plan.profileHash, "Prepared review profile changed");
    return profile;
}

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

function review(plan, profile) {
    const tools = process.env.VALLY_TOOLS;
    assert.ok(tools && process.env.COPILOT_CLI_PATH, "Set VALLY_TOOLS and COPILOT_CLI_PATH");
    const output = join(runDir, "reviews");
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
            { cwd: specDir, env: { ...process.env, COPILOT_HOME: join(runDir, "review-home"), REVIEW_SKILL_DIR: skillDir }, stdio: "inherit" });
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
function validateAnchors(trial) {
    if (trial.status !== "findings") {
        return trial;
    }
    const inline = trial.findings.filter(finding => finding.summaryOnly !== true);
    if (!inline.length) {
        return trial;
    }
    if (!anchorRanges.has(trial.caseId)) {
        const directory = join(workspaces, trial.caseId);
        const item = byId.get(trial.caseId);
        verifyCheckout(directory, item);
        anchorRanges.set(trial.caseId, rightSideRanges(directory, item));
    }
    const ranges = anchorRanges.get(trial.caseId);
    const invalid = inline.filter(({ path, line }) => !ranges.get(path)?.some(([start, end]) => line >= start && line < end));
    return invalid.length ? { ...trial, status: "malformed", findings: [],
        reason: `Inline findings outside frozen RIGHT-side hunks: ${invalid.map(({ path, line }) => `${path}:${line}`).join(", ")}` } : trial;
}

function collect(plan, profile) {
    const { cliVersion, model, tools: reviewTools } = profile;
    const output = join(runDir, "reviews");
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
    const { trials: collected, warnings } = collectTrials(plan.groups, lines, (row, group, index) => {
        const { stimulus: id, trajectory, workspacePath } = row;
        assert.equal(row.model, model, "Unexpected reviewer model");
        assert.equal(realpathSync(workspacePath ?? trajectory.workDir), realpathSync(join(workspaces, id)), "Unexpected review checkout");
        verifyCheckout(join(workspaces, id), byId.get(id));
        assert.equal(sha(skill), plan.skillSha256, "Staged skill differs from the prepared skill");
        const events = jsonLines(join(resultsByCase.get(id), group.name, id, model, String(index), "events.jsonl"));
        const nanoAiu = auditReview(events, cliVersion, reviewTools);
        const cost = trajectory.metrics.tokenUsage.cost;
        assert.equal(cost.unit, "nano-aiu");
        assert.equal(cost.amount, nanoAiu, "Native usage differs from Vally");
    });
    const trials = collected.map(validateAnchors);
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
}

function score(plan) {
    const { trials: collected, cliVersion, model, warnings } = load(join(runDir, "trials.json"));
    const trials = collected.map(trial => {
        const checked = validateAnchors(trial);
        if (checked !== trial) {
            console.error(`${checked.id}: ${checked.status}: ${checked.reason}`);
        }
        return checked;
    });
    const path = join(runDir, "judgments.json");
    const partialPath = join(runDir, "catch-receipts.jsonl");
    const judgments = existsSync(path) ? load(path) : null;
    const receipts = existsSync(partialPath) ? jsonLines(partialPath) : (judgments?.receipts ?? []);
    const judgeNanoAiu = judgments?.receipts.length === receipts.length ? judgments.judgeNanoAiu : null;
    const metrics = scoreTrials(cases, baseline, trials, receipts, plan.selection[0] === "--quick");
    const reviewNanoAiu = trials.reduce((sum, trial) => sum + (trial.nanoAiu ?? 0), 0);
    const summary = { model, cliVersion, baseline: baseline.configuration, reviewNanoAiu, judgeNanoAiu, warnings, ...metrics };
    writeFileSync(join(runDir, "summary.json"), `${JSON.stringify(summary, null, 2)}\n`);
    for (const { id, path: file, line, claim, body } of summary.newControlFindings) {
        console.log(`${id} ${line === undefined ? file : `${file}:${line}`}\n${claim}\n${body}`);
    }
    console.log(`Recorded reviewer usage: ${reviewNanoAiu / 1e9} AI credits; judge usage: ${judgeNanoAiu === null ? "not recorded" : `${judgeNanoAiu / 1e9} AI credits`}`);
    if (!summary.mustFindComplete) {
        console.log("Must-find review coverage is incomplete; unfinished cases cannot establish a loss.");
    }
    if (summary.quickGate) {
        const { passed, catches, pairedFindings, controlLimit, unpairedControls } = summary.quickGate;
        console.log(`Suggested quick check: ${passed ? "met" : "not met"} (${catches}/7 catches, ${pairedFindings}/${controlLimit} paired control findings)`);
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
    const profile = preparedProfile(plan);
    if (command === "review") {
        assert.equal(plan.profileHash, profileHash(currentProfile()), "The /review profile changed after preparation; prepare a new run");
        review(plan, profile);
    } else if (command === "collect") {
        collect(plan, profile);
    } else if (command === "judge") {
        collect(plan, profile);
        const { judge } = await import("./catch-judge.mjs");
        if (await judge(runDir, cases, baseline, profile)) {
            process.exitCode = 1;
        }
    } else {
        score(plan);
    }
}
