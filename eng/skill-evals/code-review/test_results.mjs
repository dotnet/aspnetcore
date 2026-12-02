import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { cpSync, mkdirSync, mkdtempSync, readFileSync, renameSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { fileURLToPath, pathToFileURL } from "node:url";
import { collectTrials } from "./collection.mjs";
import { createObjectCache, prepareCheckout, readCheckout, rightSideRanges, verifyCheckout } from "./checkout.mjs";
import { auditReview, parseMatches, parseReview, plannedTrials, reviewGroups, rubricsFor, scoreTrials, validateCohort } from "./results.mjs";
import { reviewProfile, reviewSpec } from "./workflow.mjs";

const cases = JSON.parse(readFileSync(new URL("./cases.json", import.meta.url), "utf8"));
const baseline = JSON.parse(readFileSync(new URL("./baseline.json", import.meta.url), "utf8"));
const finding = { path: "src/Example.cs", line: 42, severity: "medium", confidence: "verified", claim: "A distinct claim", body: "The complete supporting text." };
const payload = findings => JSON.stringify({
    path: "single-reviewer", newFindings: findings, existingFeedbackCoverage: [], unresolved: [],
});
const workflow = readFileSync(new URL("../../../.github/workflows/pull-request-review.md", import.meta.url), "utf8")
    .replaceAll("\r\n", "\n");

test("offline review preserves the hosted analysis and adapts Git, feedback and publication", () => {
    const profile = reviewProfile(workflow);
    const [item] = cases;
    const spec = reviewSpec({ name: "test", runs: 1 }, item, profile);
    const { model } = spec.defaults;
    const { REVIEW_EXPECTED_CLI_VERSION: cliVersion, REVIEW_TOOLS, REVIEW_HEAD, REVIEW_BASE_TIP, REVIEW_MERGE_BASE } = spec.agent_environment.env;
    const [{ prompt }] = spec.stimuli;
    assert.ok(workflow.includes(`\nmodel: ${model}\n`));
    assert.ok(workflow.includes(`\n  version: "${cliVersion}"\n`));
    assert.equal(REVIEW_TOOLS, "review_git,skill");
    assert.deepEqual([REVIEW_HEAD, REVIEW_BASE_TIP, REVIEW_MERGE_BASE], [item.head, item.baseTip, item.mergeBase]);
    const [grader] = spec.stimuli[0].graders;
    const disallowed = new RegExp(grader.config.disallowed[0].name);
    assert.equal(disallowed.test("review_git"), false);
    assert.equal(disallowed.test("skill"), false);
    assert.equal(disallowed.test("bash"), true);
    const shared = [
        ["Review the pull request with:", 'skill(skill="code-review")'],
        ["First line: exactly", "Omit candidates that evidence disproves from both the final JSON and all PR output."],
    ];
    for (const [first, last] of shared) {
        const start = workflow.indexOf(first);
        const end = workflow.indexOf(last, start);
        assert.ok(start >= 0 && end > start);
        assert.ok(prompt.includes(workflow.slice(start, end + last.length)));
    }
    assert.match(prompt, /Use `review_git` to diff the frozen merge base and head/);
    assert.doesNotMatch(prompt, /Use the GitHub tools|All GitHub-visible output|safeoutputs-|\$\{\{/);
    assert.throws(() => reviewProfile(workflow.replace("  bash: true", "  bash: false")),
        /offline tool boundary/);
});

test("the shared eval lockfile pins the same CLI as /review", () => {
    const { packages } = JSON.parse(readFileSync(new URL("../evaluation-tools/package-lock.json", import.meta.url), "utf8"));
    const { cliVersion } = reviewProfile(workflow);
    assert.equal(packages["node_modules/@github/copilot"].version, cliVersion);
    for (const arch of ["x64", "arm64"]) {
        assert.equal(packages[`node_modules/@github/copilot-linux-${arch}`].version, cliVersion);
    }
});

test("changing the hosted review step timeout changes the eval timeout and plan hash", () => {
    const [setting, minutes] = /^timeout-minutes: (\d+)$/m.exec(workflow);
    const changedMinutes = Number(minutes) + 1;
    const profile = reviewProfile(workflow);
    const changedProfile = reviewProfile(workflow.replace(setting, `timeout-minutes: ${changedMinutes}`));
    const group = { name: "test", runs: 1 };
    const hash = value => createHash("sha256").update(JSON.stringify(value)).digest("hex");

    assert.equal(reviewSpec(group, cases[0], profile).defaults.timeout, `${Number(minutes) * 60}s`);
    assert.equal(reviewSpec(group, cases[0], changedProfile).defaults.timeout, `${changedMinutes * 60}s`);
    assert.notEqual(hash(profile), hash(changedProfile));
    assert.throws(() => reviewProfile(workflow.replace(setting, "")), /timeout/i);
});

test("offline adaptation rejects edits inside the discarded hosted prompt blocks", () => {
    const heading = "## Invoke the skill and read the pull request";
    const changes = [
        ["Read target-base contracts", "Additional hosted Git guidance.\nRead target-base contracts"],
        ["\nUse the GitHub tools", "\nAn added hosted paragraph.\n\nUse the GitHub tools"],
        ["and conversation comments.", "and conversation comments. Additional feedback guidance."],
        [heading, `${heading}\n\n${heading}`],
    ];
    for (const [before, after] of changes) {
        assert.ok(workflow.includes(before));
        assert.throws(() => reviewProfile(workflow.replace(before, after)), /hosted review/i);
    }
});

test("the eval detects changes to the hosted turn limit it cannot enforce", () => {
    const changed = workflow.replace("\nmax-turns: 150\n", "\nmax-turns: 120\n");
    assert.throws(() => reviewProfile(changed), /hosted review turn limit/i);
});

test("the Run A cohort keeps both exclusions out of every tier", () => {
    validateCohort(cases);
    assert.throws(() => validateCohort([...cases, cases[0]]));
    assert.throws(() => validateCohort([{ ...cases[0], label: undefined }, ...cases.slice(1)]), /Invalid label/);
    const [quickGroup] = reviewGroups(cases, baseline, ["--quick"]);
    assert.equal(quickGroup.runs, 1);
    const [mustFind, controls] = reviewGroups(cases, baseline, ["--full"]);
    assert.deepEqual(quickGroup.ids, ["case-01", "case-03", "case-07", "case-09", "case-20", "case-21", "case-34", ...controls.ids]);
    assert.equal(mustFind.runs, 3);
    assert.equal(controls.runs, 1);
    assert.deepEqual(mustFind.ids.filter(id => id in baseline.catches), Object.keys(baseline.catches));
    assert.deepEqual(controls.ids.filter(id => id in baseline.controls), Object.keys(baseline.controls));
    assert.deepEqual(cases.filter(item => item.excluded).map(item => item.id), ["case-25", "case-27"]);
    for (const id of Object.keys(baseline.excluded)) {
        assert.ok(!quickGroup.ids.includes(id) && !mustFind.ids.includes(id) && !controls.ids.includes(id));
        assert.throws(() => reviewGroups(cases, baseline, [id]), /excluded case/);
        assert.throws(() => reviewGroups(cases, baseline, ["--replay", id]), /active must-find case/);
    }
    assert.deepEqual(reviewGroups(cases, baseline, ["--replay", "case-01"])[0].runs, 3);
    const freshBatch = [...mustFind.ids.slice(0, 15), ...controls.ids.slice(0, 5)];
    assert.deepEqual(reviewGroups(cases, baseline, freshBatch), [{ name: "code-review-sample", runs: 1, ids: freshBatch }]);
    assert.throws(() => reviewGroups(cases, baseline, []), /explicitly opt in/);
});

test("the same PR can have separate cases at different commits", () => {
    const original = cases.find(item => item.id === "case-01");
    const later = { ...original, id: "case-99", head: original.fixCommit, rubrics: [], mustNotRaise: original.rubrics[0] };
    validateCohort([...cases, later]);
    assert.throws(() => validateCohort([...cases, { ...later, head: original.head }]), /Duplicate PR and head pair/);
    assert.throws(() => validateCohort([{ ...original, fixCommit: undefined }, cases[1]]), /missing fix commit/);
});

test("saved Vally output preserves completed trials alongside failed and missing trials", () => {
    const group = { name: "test", runs: 1, ids: cases.slice(0, 9).map(item => item.id) };
    const row = (stimulus, output, status = "success") => JSON.stringify({
        type: "trial-result", evalName: group.name, stimulus, itemId: `${stimulus}::trial-0`, status,
        trajectory: { output, endReason: "completed", metrics: { tokenUsage: { cost: { unit: "nano-aiu", amount: 123 } } } },
    });
    const duplicate = row("case-08", `STATUS: NO_FINDINGS\n${payload([])}`);
    const lines = [
        row("case-01", `STATUS: FINDINGS\n${payload([finding])}`),
        row("case-02", "STATUS: BLOCKED\nMissing pinned commit"),
        row("case-03", "STATUS: INCOMPLETE\nCould not finish"),
        row("case-04", "STATUS: NO_FINDINGS\nnot json"),
        row("case-05", `STATUS: NO_FINDINGS\n${payload([])}`, "error"),
        "{truncated",
        row("case-07", `STATUS: NO_FINDINGS\n${payload([])}`),
        duplicate, duplicate,
        row("case-09", `STATUS: NO_FINDINGS\n${payload([])}`),
    ];
    const audit = result => assert.notEqual(result.stimulus, "case-09", "Missing native trace");
    const { trials, warnings } = collectTrials([group], lines, audit);
    assert.deepEqual(trials.map(trial => trial.status),
        ["findings", "blocked", "incomplete", "malformed", "error", "missing", "no-findings", "error", "error"]);
    assert.deepEqual(trials[0].findings, [finding]);
    assert.equal(trials[1].reason, "Missing pinned commit");
    assert.equal(trials[2].reason, "Could not finish");
    for (const [index, reason] of [[4, "Vally trial status"], [5, "Missing Vally trial"], [7, "Duplicate Vally trial"], [8, "Missing native trace"]]) {
        assert.ok(trials[index].reason.includes(reason));
    }
    assert.equal(trials[4].nanoAiu, 123);
    assert.equal(trials[5].nanoAiu, null);
    assert.deepEqual(warnings, ["Invalid JSON on Vally results line 6"]);
    assert.deepEqual(collectTrials([group], lines, audit), { trials, warnings });
    const failedAnchorCheck = collectTrials([group], lines, audit, trial => {
        if (trial.caseId === "case-01") {
            throw new Error("Cannot read frozen diff");
        }
        return trial;
    }).trials;
    assert.deepEqual(failedAnchorCheck[0], {
        id: "case-01/1", caseId: "case-01", nanoAiu: 123, status: "error", reason: "Cannot read frozen diff", findings: [],
    });
    assert.deepEqual(failedAnchorCheck.slice(1), trials.slice(1));
    assert.equal(parseReview("missing status").status, "malformed");
    assert.equal(parseReview(`STATUS: NO_FINDINGS\n${payload([finding])}`).status, "malformed");
});

test("checkout-based review accepts summary-only findings but requires inline anchors", () => {
    const { line, ...unanchored } = finding;
    const summary = { ...unanchored, summaryOnly: true };
    const findings = [summary, ...Array.from({ length: 5 }, (_, i) => ({ ...finding, line: line + i }))];
    assert.deepEqual(parseReview(`STATUS: FINDINGS\n${payload(findings)}`).findings, findings);
    assert.equal(parseReview(`STATUS: FINDINGS\n${payload([unanchored])}`).status, "malformed");
});

test("quick gate applies both thresholds, names new findings, and rejects an unfinished control", () => {
    const [{ ids }] = reviewGroups(cases, baseline, ["--quick"]);
    const trials = ids.map(id => ({ id: `${id}/1`, caseId: id, status: "no-findings", findings: [] }));
    const receipts = [];
    function report(id, findings, matches) {
        const trial = trials.find(row => row.caseId === id);
        Object.assign(trial, { status: "findings", findings });
        if (matches) {
            receipts.push({ id: trial.id, matches });
        }
    }
    for (const id of ids.slice(0, 6)) {
        const item = cases.find(item => item.id === id);
        report(id, [finding], rubricsFor(item, baseline).map(() => [1]));
    }
    report("case-02", [finding], [[1]]);
    report("case-17", [finding], [[1]]);
    report("case-04", [finding]);
    const score = () => scoreTrials(cases, baseline, trials, receipts, true);
    const summary = score();
    assert.deepEqual(summary.quickGate, { catches: 6, controlLimit: 3, pairedFindings: 3, advisory: true, passed: true, noNewControlFindings: false,
        unpairedControls: [{ id: "case-05", baselineStatus: "blocked", statuses: { "no-findings": 1 }, findings: 0 }] });
    assert.deepEqual(summary.newControlFindings, [{ id: "case-04", trial: "case-04/1", ...finding }]);
    report("case-04", [finding, finding]);
    assert.equal(score().quickGate.passed, false);
    Object.assign(trials.find(row => row.caseId === "case-04"), { status: "no-findings", findings: [] });
    assert.equal(score().quickGate.noNewControlFindings, true);
    Object.assign(trials.find(row => row.caseId === "case-05"), { status: "blocked" });
    assert.equal(score().quickGate.passed, false);
    assert.equal(score().quickGate.noNewControlFindings, false);
    assert.deepEqual(score().groups["fresh batch"].find(item => item.id === "case-05").statuses, { blocked: 1 });
    report("case-05", [finding, finding, finding, finding]);
    const unpaired = score();
    assert.equal(unpaired.controlFindings, 6);
    assert.equal(unpaired.quickGate.pairedFindings, 2);
    assert.equal(unpaired.quickGate.passed, true);
    assert.equal(unpaired.quickGate.noNewControlFindings, false);
    assert.deepEqual(unpaired.quickGate.unpairedControls, [
        { id: "case-05", baselineStatus: "blocked", statuses: { findings: 1 }, findings: 4 },
    ]);
    assert.deepEqual(unpaired.newControlFindings.map(item => item.id), Array(4).fill("case-05"));
    const formerlyComplete = trials.find(row => row.caseId === "case-02");
    Object.assign(formerlyComplete, { status: "incomplete", findings: [] });
    const incompletePair = score().quickGate;
    assert.equal(incompletePair.pairedFindings, 1);
    assert.equal(incompletePair.controlLimit, 2);
    assert.equal(incompletePair.passed, false);
    Object.assign(formerlyComplete, { status: "findings", findings: [finding] });
    Object.assign(trials[0], { status: "incomplete", findings: [] });
    assert.equal(score().quickGate.catches, 5);
    assert.equal(score().quickGate.passed, false);
});

test("the quick check separates a real miss from unfinished must-find trials", () => {
    const [{ ids }] = reviewGroups(cases, baseline, ["--quick"]);
    const trials = ids.map(id => ({ id: `${id}/1`, caseId: id, status: "no-findings", findings: [] }));
    const receipts = [];
    for (const trial of trials.slice(0, 6)) {
        Object.assign(trial, { status: "findings", findings: [finding] });
        const item = cases.find(item => item.id === trial.caseId);
        receipts.push({ id: trial.id, matches: item.rubrics.map(() => [1]) });
    }
    const score = () => scoreTrials(cases, baseline, trials, receipts, true);
    assert.equal(score().quickGate.passed, true);
    assert.equal(score().unfinishedTrials.length, 0);
    for (const status of ["blocked", "incomplete", "malformed", "missing", "unjudged"]) {
        Object.assign(trials[6], { status: status === "unjudged" ? "findings" : status,
            findings: status === "unjudged" ? [finding] : [] });
        const summary = score();
        assert.equal(summary.quickGate.catches, 6);
        assert.equal(summary.quickGate.passed, false);
        assert.equal(summary.mustFindComplete, false);
        assert.deepEqual(summary.unfinishedTrials, [{ id: trials[6].id, status }]);
        assert.equal(summary.trialStatuses[status], 1);
        assert.equal(Object.values(summary.trialStatuses).reduce((sum, count) => sum + count, 0), 18);
    }
});

test("scoring separates labels, reports loss after three trials, and gates any forbidden match", () => {
    const mustFind = cases.find(item => item.id === "case-01");
    const control = { id: "case-99", label: "added for a rule", rubrics: [], mustNotRaise: "A forbidden claim" };
    const trials = [
        { id: "case-01/1", caseId: "case-01", status: "findings", findings: [finding] },
        { id: "case-01/2", caseId: "case-01", status: "no-findings", findings: [] },
        { id: "case-01/3", caseId: "case-01", status: "no-findings", findings: [] },
        { id: "case-99/1", caseId: "case-99", status: "findings", findings: [finding] },
        { id: "case-99/2", caseId: "case-99", status: "findings", findings: [finding, finding] },
    ];
    const receipts = [
        { id: "case-01/1", matches: mustFind.rubrics.map(() => [1]) },
        { id: "case-99/1", matches: [[]] },
        { id: "case-99/2", matches: [[2]] },
    ];
    const score = results => scoreTrials([mustFind, control], baseline, trials, results, false);
    const summary = score(receipts);
    assert.deepEqual(summary.groups["fresh batch"].map(item => [item.caught, item.lost]), [[1, true]]);
    assert.equal(summary.mustFindComplete, true);
    assert.deepEqual(summary.groups["added for a rule"].map(item => [item.findings, item.forbidden]), [[2, 1]]);
    assert.equal(summary.mustNotRaisePassed, false);
    assert.equal(summary.controlFindings, 2);
    assert.equal(summary.newControlFindings.length, 3);
    const partial = score(receipts.slice(1));
    assert.deepEqual(partial.unjudgedTrials, [{ id: "case-01/1", reason: "Missing judge receipt" }]);
    assert.equal(partial.groups["fresh batch"][0].lost, undefined);
    assert.equal(partial.mustFindComplete, false);
    assert.equal(partial.controlFindings, 2);
    const unfinishedControl = { ...trials[3], status: "incomplete", findings: [] };
    assert.equal(scoreTrials([control], baseline, [unfinishedControl], [], false).mustNotRaisePassed, false);
});

test("unfinished must-find trials cannot establish a loss", () => {
    const item = cases.find(entry => entry.id === "case-01");
    const trials = ["error", "blocked", "malformed"].map((status, i) => ({
        id: `${item.id}/${i + 1}`, caseId: item.id, status, findings: [],
    }));
    const summary = scoreTrials([item], baseline, trials, [], false);
    const [score] = summary.groups["fresh batch"];
    assert.deepEqual([score.bucket, score.lost], [undefined, undefined]);
    assert.equal(summary.mustFindComplete, false);
});

function gitFixture(t, { withDirectories = false, baseFiles = {}, extraFiles = {} } = {}) {
    const root = mkdtempSync(join(tmpdir(), "aspnetcore-review-checkout-"));
    t.after(() => rmSync(root, { recursive: true, force: true }));
    const donor = join(root, "donor");
    mkdirSync(donor);
    const git = (...args) => execFileSync("git", args, { cwd: donor, encoding: "utf8" }).trim();
    git("init", "--quiet", "--initial-branch=main");
    git("config", "core.autocrlf", "false");
    const commit = (contents, removed) => {
        writeFileSync(join(donor, "example.txt"), `${contents}\n`);
        if (removed) rmSync(join(donor, "removed.txt"));
        git("add", "-A");
        git("-c", "user.name=Review Fixture", "-c", "user.email=fixture@example.invalid", "commit", "-qm", contents);
        return git("rev-parse", "HEAD");
    };
    writeFileSync(join(donor, "removed.txt"), "old content\n");
    for (const [path, content] of Object.entries(baseFiles)) {
        writeFileSync(join(donor, path), content);
    }
    const mergeBase = commit("merge base");
    git("switch", "-qc", "candidate");
    if (withDirectories) {
        mkdirSync(join(donor, "tests"));
        writeFileSync(join(donor, "tests", "HeadTests.txt"), "head fixture\n");
    }
    for (const [path, content] of Object.entries(extraFiles)) {
        writeFileSync(join(donor, path), content);
    }
    const head = commit("candidate head", true);
    git("switch", "-q", "main");
    if (withDirectories) {
        mkdirSync(join(donor, "tests"));
        writeFileSync(join(donor, "tests", "BaseTests.txt"), "base fixture\n");
    }
    const baseTip = commit("target base tip");
    return { root, donor: join(donor, ".git"), pins: { head, baseTip, mergeBase } };
}

test("the prepared checkout reads the head, target base, and merge base independently", t => {
    const { root, donor, pins } = gitFixture(t);
    const directory = join(root, "workspace");
    prepareCheckout(createObjectCache(root, donor), directory, pins, { fetchMissing: false });
    writeFileSync(join(directory, "example.txt"), "local change\n");
    assert.match(readCheckout(directory, pins, { operation: "diff" }), /^\+candidate head$/m);
    assert.match(readCheckout(directory, pins, { operation: "files" }), /^D\s+removed\.txt$/m);
    assert.equal(readCheckout(directory, pins, { operation: "read", path: "example.txt" }).trim(), "1: candidate head");
    assert.equal(readCheckout(directory, pins, { operation: "read", path: "example.txt", revision: "baseTip" }).trim(), "1: target base tip");
    assert.equal(readCheckout(directory, pins, { operation: "read", path: "removed.txt", revision: "mergeBase" }).trim(), "1: old content");
    assert.equal(readCheckout(directory, pins, { operation: "search", query: "target base", revision: "baseTip" }).trim(), "example.txt:1:target base tip");
    assert.throws(() => readCheckout(directory, pins, { operation: "read", path: "../outside" }), /repository-relative/);
    assert.throws(() => verifyCheckout(directory, { ...pins, head: pins.baseTip }), /Checkout HEAD differs/);
});

test("the Git tool pages numbered reads and raw diffs and bounds search output", t => {
    const { root, donor, pins } = gitFixture(t, { extraFiles: {
        "anchors.txt": "first\nbefore\nNeedle here\nafter\nlast\n",
        "large.txt": `${"match\n".repeat(205)}${`line ${"x".repeat(260)}\n`.repeat(100)}`,
    } });
    const directory = join(root, "workspace");
    prepareCheckout(createObjectCache(root, donor), directory, pins, { fetchMissing: false });
    const git = args => readCheckout(directory, pins, args);
    assert.equal(git({ operation: "read", path: "anchors.txt", startLine: 2, endLine: 4 }).trim(),
        "2: before\n3: Needle here\n4: after");
    assert.throws(() => git({ operation: "read", path: "anchors.txt", startLine: 4, endLine: 2 }), /line range/i);
    const context = git({ operation: "search", path: "anchors.txt", query: "needle", ignoreCase: true });
    assert.equal(context.trim(), "anchors.txt-1-first\nanchors.txt-2-before\nanchors.txt:3:Needle here\nanchors.txt-4-after\nanchors.txt-5-last");
    assert.throws(() => git({ operation: "search", path: "missing", query: "needle" }), /path does not exist/i);
    const search = git({ operation: "search", path: "large.txt", query: "match" });
    assert.match(search, /5 more matches; narrow the path/);
    assert.equal(search.trim().split("\n").filter(line => line.endsWith(":match")).length, 200);
    const tail = git({ operation: "search", path: "large.txt", query: "match", startLine: 201 });
    assert.equal(tail.trim().split("\n").filter(line => line.endsWith(":match")).length, 5);
    assert.match(tail, /^large\.txt:201:match$/m);
    for (const operation of ["read", "diff"]) {
        const args = { operation, path: "large.txt", startLine: 201 };
        const first = git(args);
        assert.ok(Buffer.byteLength(first) < 20_000);
        const nextLine = Number(/startLine: (\d+)/.exec(first)?.[1]);
        assert.ok(nextLine > args.startLine);
        const second = git({ ...args, startLine: nextLine, endLine: nextLine });
        assert.match(second, operation === "read" ? new RegExp(`^${nextLine}: line x`) : /^\+line x/);
    }
});

test("the Git tool lists root and nested entries from the selected frozen revision", t => {
    const { root, donor, pins } = gitFixture(t, { withDirectories: true, extraFiles: {
        "tests/notes[1].txt": "Literal path\n",
        "release-gabcdef123456": "Release notes\n",
        "abcdef123456": "Hex-named file\n",
    } });
    const directory = join(root, "workspace");
    prepareCheckout(createObjectCache(root, donor), directory, pins, { fetchMissing: false });
    writeFileSync(join(directory, "worktree-only.txt"), "not tracked");

    assert.deepEqual(readCheckout(directory, pins, { operation: "list" }).trim().split(/\r?\n/),
        ["abcdef123456", "example.txt", "release-gabcdef123456", "tests"]);
    assert.deepEqual(readCheckout(directory, pins, { operation: "list", path: "tests" }).trim().split(/\r?\n/),
        ["HeadTests.txt", "notes[1].txt"]);
    assert.equal(readCheckout(directory, pins, { operation: "read", path: "tests/notes[1].txt" }).trim(), "1: Literal path");
    assert.equal(readCheckout(directory, pins, { operation: "list", path: "tests", revision: "baseTip" }).trim(), "BaseTests.txt");
    assert.throws(() => readCheckout(directory, pins, { operation: "list", path: "../outside" }), /repository-relative/);
    assert.throws(() => readCheckout(directory, pins, { operation: "list", path: "example.txt" }), /Expected a tree at head/);
    assert.throws(() => readCheckout(directory, pins, { operation: "read", path: "tests" }), /Expected a blob at head/);
    for (const [path, content] of [["release-gabcdef123456", "Release notes"], ["abcdef123456", "Hex-named file"]]) {
        assert.equal(readCheckout(directory, pins, { operation: "read", path }).trim(), `1: ${content}`);
        assert.equal(readCheckout(directory, pins, { operation: "search", path, query: content }).trim(), `${path}:1:${content}`);
        assert.throws(() => readCheckout(directory, pins, { operation: "list", path }), /Expected a tree at head/);
        for (const operation of ["read", "list", "search"]) {
            assert.throws(() => readCheckout(directory, pins, { operation, revision: "mergeBase", path, query: content }),
                /[Pp]ath does not exist at mergeBase/);
        }
    }
    for (const operation of ["diff", "files"]) {
        assert.equal(readCheckout(directory, pins, { operation, path: "worktree-only.txt" }), "No changes at this path.");
    }
});

test("the pinned Git tool treats object-like names as literal paths", t => {
    const { root, donor, pins } = gitFixture(t);
    const git = (...args) => execFileSync("git", args, { cwd: join(donor, ".."), encoding: "utf8" }).trim();
    const contents = "unpinned fixture";
    writeFileSync(join(donor, "..", "unpinned.txt"), `${contents}\n`);
    git("add", "--", "unpinned.txt");
    const tree = git("write-tree");
    const commit = git("-c", "user.name=Review Fixture", "-c", "user.email=fixture@example.invalid",
        "commit-tree", tree, "-m", "Unpinned fixture");
    const blob = git("rev-parse", `${commit}:unpinned.txt`);
    const reachable = new Set(git("rev-list", "--objects", ...Object.values(pins)).split("\n").map(line => line.split(" ", 1)[0]));
    const directory = join(root, "workspace");
    prepareCheckout(createObjectCache(root, donor), directory, pins, { fetchMissing: false });
    for (const [object, type] of [[blob, "blob"], [commit, "commit"]]) {
        assert.ok(!reachable.has(object));
        assert.equal(execFileSync("git", ["cat-file", "-t", object], { cwd: directory, encoding: "utf8" }).trim(), type);
        const prefix = object.slice(0, 12);
        for (const path of [prefix, `x-g${prefix}`]) {
            for (const revision of Object.keys(pins)) {
                for (const operation of ["read", "list", "search"]) {
                    assert.throws(() => readCheckout(directory, pins, { operation, revision, path, query: contents }),
                        /[Pp]ath does not exist/, `${operation} at ${revision} must reject the literal path ${path}`);
                }
            }
        }
    }
});

test("a broad search returns its first page even when Git output reaches the buffer limit", t => {
    const contents = `needle\n`.repeat(1_000_000);
    const { root, donor, pins } = gitFixture(t, { extraFiles: { "broad.txt": contents } });
    const output = readCheckout(donor, pins, { operation: "search", query: "needle" });
    assert.match(output, /^broad\.txt:1:needle$/m);
    assert.match(output, /result limit reached.*narrow the path/i);
    assert.ok(Buffer.byteLength(output) < 16 * 1024);
});

test("frozen RIGHT-side ranges include context and type changes but exclude gaps and removed files", t => {
    const path = "source[1].txt";
    const base = Array.from({ length: 20 }, (_, i) => `Line ${i + 1}`);
    const head = base.with(2, "New third line").with(17, "New eighteenth line");
    const { root, donor, pins } = gitFixture(t, {
        baseFiles: { [path]: base.join("\n") + "\n", "source1.txt": "Unchanged\n", "a-type.txt": "Regular file\n" },
        extraFiles: { [path]: head.join("\n") + "\n" },
    });
    const git = (...args) => execFileSync("git", args, { cwd: join(donor, ".."), encoding: "utf8" }).trim();
    git("switch", "-q", "candidate");
    const blob = git("rev-parse", "HEAD:example.txt");
    git("update-index", "--cacheinfo", `120000,${blob},a-type.txt`);
    git("-c", "user.name=Review Fixture", "-c", "user.email=fixture@example.invalid", "commit", "-qm", "Change entry type");
    pins.head = git("rev-parse", "HEAD");
    const directory = join(root, "workspace");
    prepareCheckout(createObjectCache(root, donor), directory, pins, { fetchMissing: false });
    const ranges = rightSideRanges(directory, pins);
    assert.deepEqual(ranges.get("a-type.txt"), [[1, 2]]);
    assert.deepEqual(ranges.get(path), [[1, 7], [15, 21]]);
    assert.equal(ranges.has("source1.txt"), false);
    assert.deepEqual(ranges.get("removed.txt"), []);
});

test("collect keeps bad line anchors as summary-only, drops unknown inline paths, and scores without a checkout", t => {
    const { root, donor, pins } = gitFixture(t, { withDirectories: true });
    const runDir = join(root, "run");
    mkdirSync(runDir);
    const sha = value => createHash("sha256").update(value).digest("hex");
    const write = (path, data) => writeFileSync(path, `${JSON.stringify(data)}\n`);
    const profile = reviewProfile(workflow);
    const selection = ["--quick"];
    const groups = reviewGroups(cases, baseline, selection);
    const [{ name }] = groups;
    const fixtureRepo = join(root, "runner");
    const fixtureHarness = join(fixtureRepo, "eng", "skill-evals", "code-review");
    mkdirSync(fixtureHarness, { recursive: true });
    cpSync(new URL(".", import.meta.url), fixtureHarness, { recursive: true });
    const fixtureCases = cases.map(item => item.id === "case-04" ? { ...item, ...pins } : item);
    write(join(fixtureHarness, "cases.json"), fixtureCases);
    const hashFile = name => sha(readFileSync(join(fixtureHarness, name)));
    const fixtureWorkflow = join(fixtureRepo, ".github", "workflows");
    mkdirSync(fixtureWorkflow, { recursive: true });
    writeFileSync(join(fixtureWorkflow, "pull-request-review.md"), workflow);
    const skill = join(runDir, "skills", "code-review", "SKILL.md");
    mkdirSync(join(runDir, "skills", "code-review"), { recursive: true });
    writeFileSync(skill, readFileSync(new URL("../../../.github/skills/code-review/SKILL.md", import.meta.url)));
    write(join(runDir, "plan.json"), { selection, groups, profile, profileHash: sha(JSON.stringify(profile)),
        corpusHash: sha(hashFile("./cases.json") + hashFile("./baseline.json")), skillSha256: sha(readFileSync(skill)) });

    const workspacePath = join(runDir, "checkouts", "case-04");
    mkdirSync(join(runDir, "checkouts"));
    prepareCheckout(createObjectCache(runDir, donor), workspacePath, pins, { fetchMissing: false });
    const results = join(runDir, "reviews", "case-04", "saved");
    const trace = join(results, name, "case-04", profile.model, "0");
    mkdirSync(trace, { recursive: true });
    writeFileSync(join(trace, "events.jsonl"), [
        { type: "session.start", data: { copilotVersion: profile.cliVersion } },
        { type: "tool.execution_start", data: { toolName: "skill", toolCallId: "load", arguments: { skill: "code-review" } } },
        { type: "tool.execution_complete", data: { toolCallId: "load", success: true } },
        { type: "session.shutdown", data: { totalNanoAiu: 124 } },
    ].map(event => JSON.stringify(event)).join("\n"));
    const inline = { ...finding, path: "./example.txt", line: 1 };
    const windowsPath = { ...finding, path: "tests\\HeadTests.txt", line: 1 };
    const badLine = { ...inline, line: 2 };
    const removed = { ...inline, path: "removed.txt" };
    const unknown = { ...inline, path: "unknown.txt" };
    const summaryOnly = { ...finding, summaryOnly: true };
    const findings = [inline, windowsPath, badLine, removed, unknown, summaryOnly];
    const resultPath = join(results, "results.jsonl");
    const savedResult = {
        type: "trial-result", stimulus: "case-04", itemId: "item::trial-0", evalName: name,
        model: profile.model, workspacePath, status: "success",
        trajectory: { output: `STATUS: FINDINGS\n${payload(findings)}`, endReason: "completed",
            metrics: { tokenUsage: { cost: { unit: "nano-aiu", amount: 123 } } } },
    };
    write(resultPath, savedResult);

    const currentWorkflow = join(fixtureWorkflow, "pull-request-review.md");
    writeFileSync(currentWorkflow, workflow.replace("## Invoke the skill and read the pull request", "## Renamed hosted section"));
    for (const command of ["collect", "score", "collect", "score"]) {
        const result = spawnSync(process.execPath, [join(fixtureHarness, "run.mjs"), command, runDir],
            { encoding: "utf8" });
        assert.equal(result.status, 0, result.stderr);
        if (command === "score") {
            assert.ok(result.stdout.includes(`${finding.claim}\n${finding.body}`));
            assert.match(result.stdout, /Must-find review coverage is incomplete/);
        }
    }
    const readSummary = () => JSON.parse(readFileSync(join(runDir, "summary.json"), "utf8"));
    const summary = readSummary();
    assert.equal(summary.controlsComplete, false);
    assert.equal(summary.quickGate.passed, false);
    assert.equal(summary.groups["fresh batch"].length, 18);
    assert.deepEqual(summary.groups["fresh batch"].filter(item => ["case-04", "case-05"].includes(item.id)).map(item => item.statuses),
        [{ findings: 1 }, { missing: 1 }]);
    assert.equal(summary.controlFindings, 5);
    assert.equal(summary.anchorErrors, 3);
    assert.equal(summary.groups["fresh batch"].find(item => item.id === "case-04").anchorErrors, 3);
    assert.equal(summary.reviewNanoAiu, 123);
    assert.deepEqual(summary.warnings, ["case-04/1: native reviewer usage (124) differs from Vally (123) nano-aiu; retaining Vally usage"]);
    assert.equal(summary.mustFindComplete, false);

    const planFile = join(runDir, "plan.json");
    const { profile: _, ...planWithoutProfile } = JSON.parse(readFileSync(planFile, "utf8"));
    write(planFile, planWithoutProfile);
    const missing = spawnSync(process.execPath, [join(fixtureHarness, "run.mjs"), "collect", runDir], { encoding: "utf8" });
    assert.notEqual(missing.status, 0);
    assert.match(missing.stderr, /Prepared review profile missing/);
    write(planFile, { ...planWithoutProfile, profile: { ...profile, timeout: "1s" } });
    const altered = spawnSync(process.execPath, [join(fixtureHarness, "run.mjs"), "score", runDir], { encoding: "utf8" });
    assert.notEqual(altered.status, 0);
    assert.match(altered.stderr, /Prepared review profile changed/);

    write(planFile, { ...planWithoutProfile, profile });
    const trialsFile = join(runDir, "trials.json");
    const collected = JSON.parse(readFileSync(trialsFile, "utf8"));
    const revised = collected.trials.find(trial => trial.caseId === "case-04");
    assert.equal(revised.status, "findings");
    assert.deepEqual(revised.findings, [inline, windowsPath, { ...badLine, summaryOnly: true }, { ...removed, summaryOnly: true }, summaryOnly]);
    assert.equal(revised.nanoAiu, 123);
    assert.equal(revised.anchorErrors, 3);
    renameSync(workspacePath, join(runDir, "parked-case-04"));
    const rescore = spawnSync(process.execPath, [join(fixtureHarness, "run.mjs"), "score", runDir], { encoding: "utf8" });
    assert.equal(rescore.status, 0, rescore.stderr);
    assert.deepEqual(readSummary(), summary);

    // Restore the checkout before collecting a review with no publishable findings.
    renameSync(join(runDir, "parked-case-04"), workspacePath);
    rmSync(trialsFile);
    write(resultPath, { ...savedResult, trajectory: { ...savedResult.trajectory, output: `STATUS: FINDINGS\n${payload([unknown])}` } });
    const dropped = spawnSync(process.execPath, [join(fixtureHarness, "run.mjs"), "collect", runDir], { encoding: "utf8" });
    assert.equal(dropped.status, 0, dropped.stderr);
    assert.deepEqual(JSON.parse(readFileSync(trialsFile, "utf8")).trials.find(trial => trial.caseId === "case-04"), {
        id: "case-04/1", caseId: "case-04", nanoAiu: 123, status: "no-findings", findings: [], anchorErrors: 1,
    });

    const initial = JSON.parse(readFileSync(trialsFile, "utf8"));
    const receipts = [];
    for (const [index, trial] of initial.trials.entries()) {
        if (["case-04", "case-05"].includes(trial.caseId)) {
            continue;
        }
        Object.assign(trial, { status: "no-findings" });
        if (index < 6) {
            Object.assign(trial, { status: "findings", findings: [summaryOnly] });
            receipts.push({ id: trial.id, matches: fixtureCases.find(item => item.id === trial.caseId).rubrics.map(() => [1]) });
        }
    }
    write(join(runDir, "judgments.json"), { receipts, judgeNanoAiu: 10 });
    Object.assign(initial.trials.find(trial => trial.caseId === "case-04"), { status: "malformed", anchorErrors: 0 });
    Object.assign(initial.trials.find(trial => trial.caseId === "case-05"), { status: "error", reason: "Vally trajectory did not complete" });
    write(trialsFile, initial);
    const retry = join(runDir, "retry");
    mkdirSync(retry);
    write(join(retry, "cases.json"), ["case-04", "case-05"]);
    const replacements = { ...initial, warnings: [], trials: [
        { id: "case-04/1", caseId: "case-04", status: "no-findings", findings: [], nanoAiu: 100 },
        { id: "case-05/1", caseId: "case-05", status: "blocked", findings: [], nanoAiu: 200 },
    ] };
    const scoreRetry = (expectedStatus = 0) => {
        write(join(retry, "trials.json"), replacements);
        const replay = spawnSync(process.execPath, [join(fixtureHarness, "run.mjs"), "score", runDir], { encoding: "utf8" });
        assert.equal(replay.status, expectedStatus, replay.stderr);
        return replay;
    };
    scoreRetry();
    const retried = readSummary();
    assert.deepEqual(retried.trialStatuses, { findings: 6, "no-findings": 11, blocked: 1 });
    assert.equal(retried.malformedTrials, 1);
    assert.deepEqual(retried.malformedGate, { count: 0, plannedTrials: 18, failureThreshold: 2, passed: true });
    assert.equal(retried.retriedTrials, 2);
    assert.equal(retried.retryCompletedTrials, 1);
    assert.equal(retried.reviewNanoAiu, 423);
    assert.equal(retried.quickGate.passed, false);
    replacements.trials[1].status = "no-findings";

    const [remaining, ...readyReceipts] = receipts;
    write(join(runDir, "judgments.json"), { receipts: readyReceipts, judgeNanoAiu: 10 });
    scoreRetry(1);
    assert.deepEqual(readSummary().unfinishedTrials, [{ id: remaining.id, status: "unjudged" }]);
    assert.equal(readSummary().quickGate.passed, false);

    write(join(retry, "cases.json"), ["case-04", "case-05", remaining.id.split("/")[0]]);
    assert.match(scoreRetry(1).stderr, /Retry selection must contain distinct cases with failed quick reviews/);
    write(join(retry, "cases.json"), ["case-04", "case-05"]);
    writeFileSync(join(runDir, "catch-receipts.jsonl"), receipts.map(receipt => JSON.stringify(receipt)).join("\n") + "\n");
    write(join(runDir, "judgments.json"), { receipts, judgeNanoAiu: 11 });
    scoreRetry();
    assert.equal(readSummary().retryCompletedTrials, 2);
    assert.equal(readSummary().quickGate.passed, true);

    for (const [tier, planned, threshold] of [["--quick", 18, 2], ["--full", 80, 4]]) {
        const gateDir = join(root, tier);
        mkdirSync(gateDir);
        const groups = reviewGroups(fixtureCases, baseline, [tier]);
        write(join(gateDir, "plan.json"), { ...planWithoutProfile, groups, selection: [tier], profile });
        for (const count of [threshold - 1, threshold]) {
            const trials = plannedTrials(groups).map(({ id, caseId }, index) => ({
                id, caseId, status: index < count ? "malformed" : "no-findings", findings: [],
            }));
            write(join(gateDir, "trials.json"), { ...initial, warnings: [], trials });
            const replay = spawnSync(process.execPath, [join(fixtureHarness, "run.mjs"), "score", gateDir], { encoding: "utf8" });
            assert.equal(replay.status, 0, replay.stderr);
            const { malformedGate } = JSON.parse(readFileSync(join(gateDir, "summary.json"), "utf8"));
            assert.deepEqual(malformedGate, { count, plannedTrials: planned, failureThreshold: threshold, passed: count < threshold });
        }
    }
});

test("full scoring distinguishes blocked, judged, and unjudged runs", async t => {
    const root = mkdtempSync(join(tmpdir(), "aspnetcore-review-full-"));
    t.after(() => rmSync(root, { recursive: true, force: true }));
    const write = (file, data) => writeFileSync(join(root, file), JSON.stringify(data));
    const sha = data => createHash("sha256").update(data).digest("hex");
    const hashFile = name => sha(readFileSync(new URL(name, import.meta.url)));
    const selection = ["--full"];
    const groups = reviewGroups(cases, baseline, selection);
    const profile = reviewProfile(workflow);
    write("plan.json", {
        groups, selection, profile, profileHash: sha(JSON.stringify(profile)),
        corpusHash: sha(hashFile("./cases.json") + hashFile("./baseline.json")),
    });
    const planned = plannedTrials(groups);
    const { id, caseId } = planned[0];
    const matches = cases.find(item => item.id === caseId).rubrics.map(() => [1]);

    for (const [label, reviewStatus, status, unfinished, trialStatuses, receipts, exitCode] of [
        ["all blocked", "blocked", "incomplete", 80, { blocked: 80 }, [], 0],
        ["complete with a judge receipt", "no-findings", "complete", 0, { findings: 1, "no-findings": 79 }, [{ id, matches }], 0],
        ["complete reviews with no judge receipt", "no-findings", "incomplete", 1, { unjudged: 1, "no-findings": 79 }, [], 1],
    ]) {
        await t.test(label, () => {
            const trials = planned.map(({ id, caseId }) => ({
                id, caseId, status: reviewStatus, findings: [],
            }));
            if (reviewStatus === "no-findings") {
                Object.assign(trials[0], { status: "findings", findings: [finding] });
            }
            write("trials.json", { trials, model: profile.model, cliVersion: profile.cliVersion, warnings: [] });
            write("judgments.json", { receipts, judgeNanoAiu: 0 });
            const result = spawnSync(process.execPath, [fileURLToPath(new URL("./run.mjs", import.meta.url)), "score", root],
                { encoding: "utf8" });
            assert.equal(result.status, exitCode, result.stderr);
            const summary = JSON.parse(readFileSync(join(root, "summary.json"), "utf8"));
            assert.deepEqual(summary.fullCompleteness, { status, plannedTrials: 80, unfinished, advisory: true });
            assert.deepEqual(summary.trialStatuses, trialStatuses);
            assert.equal(summary.malformedGate.passed, true);
            const counts = Object.entries(trialStatuses).map(([name, count]) => `${name}: ${count}`).join(", ");
            assert.ok(result.stdout.includes(`Advisory full completeness: ${status} (${unfinished}/80 unfinished; ${counts})\nMalformed-trial check:`));
        });
    }
});

test("a reviewer must load the skill successfully and use only read tools", () => {
    const start = { type: "session.start", data: { copilotVersion: "1.2.3" } };
    const load = { type: "tool.execution_start", data: { toolName: "skill", toolCallId: "skill-call", arguments: { skill: "code-review" } } };
    const done = { type: "tool.execution_complete", data: { toolCallId: "skill-call", success: true } };
    const usage = { type: "session.shutdown", data: { totalNanoAiu: 123 } };
    const tools = ["review_git", "skill"];
    assert.equal(auditReview([start, load, done, usage], "1.2.3", tools), 123);
    const read = { type: "tool.execution_start", data: { toolName: "review_git" } };
    assert.equal(auditReview([start, load, done, read, usage], "1.2.3", tools), 123);
    assert.throws(() => auditReview([start, load, usage], "1.2.3", tools), /Skill did not load/);
    const unexpected = { type: "tool.execution_start", data: { toolName: "edit" } };
    assert.throws(() => auditReview([start, load, done, unexpected, usage], "1.2.3", tools), /Unexpected executed tool/);
});

test("the catch judge must return valid finding positions for the assigned review", () => {
    const packet = { reviewId: "review", rubrics: ["first", "second"], findings: [{}] };
    assert.deepEqual(parseMatches('{"reviewId":"review","matches":[[1],[]]}', packet), [[1], []]);
    assert.throws(() => parseMatches('{"reviewId":"review","matches":[[2],[]]}', packet));
    assert.throws(() => parseMatches('{"reviewId":"other","matches":[[1],[]]}', packet));
});

test("judge keeps later receipts when a reply is malformed and retries only missing receipts", async t => {
    const root = mkdtempSync(join(tmpdir(), "aspnetcore-review-judge-"));
    t.after(() => rmSync(root, { recursive: true, force: true }));
    for (const name of ["catch-judge.mjs", "results.mjs", "rubric-matcher.txt"]) {
        cpSync(new URL(name, import.meta.url), join(root, name));
    }
    const run = join(root, "run");
    mkdirSync(run);
    writeFileSync(join(root, "readonly-executor.mjs"), `
        import { existsSync, writeFileSync } from "node:fs";
        import { join } from "node:path";
        export class ReadonlyClient {
            constructor(env) { this.home = env.COPILOT_HOME; }
            async start() {}
            async stop() {}
            async createSession({ workingDirectory }) {
                const sessionId = workingDirectory.split(/[\\\\/]/).at(-1);
                let omitUsage = false;
                return {
                    sessionId,
                    sendAndWait: async prompt => {
                        const { reviewId, findings } = JSON.parse(prompt.slice(prompt.lastIndexOf("\\n") + 1));
                        const marker = join(this.home, "failed-once");
                        if (findings[0].text.includes("Fail once") && !existsSync(marker)) {
                            writeFileSync(marker, "");
                            return { data: { content: "not JSON" } };
                        }
                        omitUsage = findings[0].text.includes("Fail once");
                        return { data: { content: JSON.stringify({ reviewId, matches: [[1]] }) } };
                    },
                    disconnect: async () => {
                        writeFileSync(join(workingDirectory, "events.jsonl"), [
                            { type: "session.start", data: { sessionId } },
                            ...(omitUsage ? [] : [{ type: "session.shutdown", data: { totalNanoAiu: 123 } }]),
                        ].map(event => JSON.stringify(event)).join("\\n"));
                    },
                };
            }
        }
    `);
    const ids = ["case-01", "case-03"];
    const profile = { model: "fixture", cliVersion: "1.2.3" };
    writeFileSync(join(run, "trials.json"), JSON.stringify({ ...profile, trials: ids.map((caseId, i) => ({
        id: `${caseId}/1`, caseId, status: "findings", findings: [{ ...finding, claim: i ? finding.claim : "Fail once" }],
    })) }));
    const { judge } = await import(pathToFileURL(join(root, "catch-judge.mjs")));
    const read = () => JSON.parse(readFileSync(join(run, "judgments.json"), "utf8"));
    assert.equal(await judge(run, cases, baseline, profile), 1);
    assert.deepEqual(read().receipts.map(receipt => receipt.id), ["case-03/1"]);
    assert.equal(read().judgeNanoAiu, 246);
    assert.equal(await judge(run, cases, baseline, profile), 0);
    assert.deepEqual(read().receipts.map(receipt => receipt.id), ["case-03/1", "case-01/1"]);
    assert.equal(read().judgeNanoAiu, null);
    const jsonl = readFileSync(join(run, "catch-receipts.jsonl"), "utf8").trim().split(/\r?\n/);
    assert.equal(jsonl.length, 2);
    const [failure] = readFileSync(join(run, "judge-errors.jsonl"), "utf8").trim().split(/\r?\n/).map(JSON.parse);
    assert.equal(failure.id, "case-01/1");
});
