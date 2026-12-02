import assert from "node:assert/strict";
import { createHash, randomUUID } from "node:crypto";
import { appendFileSync, existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { ReadonlyClient } from "./readonly-executor.mjs";
import { complete, parseMatches, rubricsFor } from "./results.mjs";

const prompt = readFileSync(new URL("./rubric-matcher.txt", import.meta.url), "utf8");
const sha = value => createHash("sha256").update(value).digest("hex");
const jsonLines = path => readFileSync(path, "utf8").split(/\r?\n/).filter(Boolean).map(line => JSON.parse(line));

export async function judge(runDir, cases, baseline, { model, cliVersion }) {
    const { trials, cliVersion: reviewedCli, model: reviewedModel } = JSON.parse(readFileSync(join(runDir, "trials.json"), "utf8"));
    assert.ok(model && model === reviewedModel && cliVersion === reviewedCli, "Match the recorded reviewer model and CLI");
    const byId = new Map(cases.filter(item => !item.excluded).map(item => [item.id, item]));
    const home = join(runDir, "judge-home");
    mkdirSync(home, { mode: 0o700, recursive: true });
    const client = new ReadonlyClient({ ...process.env, COPILOT_HOME: home, REVIEW_EXPECTED_CLI_VERSION: cliVersion }, []);
    const receiptPath = join(runDir, "catch-receipts.jsonl");
    const receipts = existsSync(receiptPath) ? jsonLines(receiptPath) : [];
    const judged = new Set(receipts.map(receipt => receipt.id));
    assert.equal(judged.size, receipts.length, "Duplicate judge receipts");
    const unjudged = [];
    let started = false;
    try {
        for (const trial of trials) {
            const item = byId.get(trial.caseId);
            assert.ok(item, `Unknown or excluded case: ${trial.caseId}`);
            const rubrics = rubricsFor(item, baseline);
            if (!complete(trial) || !trial.findings.length || !rubrics.length || judged.has(trial.id)) {
                continue;
            }
            const findings = trial.findings.map(({ path, line, confidence, claim, body }) => ({
                file: path.replaceAll("\\", "/"), line, confidence,
                text: `${claim}\n\n${body}`.replace(/https?:\/\/\S+|\b[A-Z]:[\\/]\S+/gi, "external reference"),
            }));
            const packet = { reviewId: randomUUID(), findings, rubrics };
            const packetJson = JSON.stringify(packet);
            if (!started) {
                await client.start();
                started = true;
            }
            const work = join(home, packet.reviewId);
            mkdirSync(work, { mode: 0o700 });
            let receipt;
            try {
                const session = await client.createSession({
                    model, workingDirectory: work, configDirectory: home, enableConfigDiscovery: false,
                    onPermissionRequest: () => ({ kind: "denied-by-rules" }),
                });
                try {
                    const response = await session.sendAndWait(`${prompt}\n${packetJson}`, 120_000);
                    assert.ok(response?.data.content, "Judge returned no response");
                    const matches = parseMatches(response.data.content, packet);
                    receipt = { id: trial.id, sessionId: session.sessionId, packetSha256: sha(packetJson), matches };
                } finally {
                    await session.disconnect();
                }
            } catch (error) {
                const failure = { id: trial.id, reason: error.message };
                unjudged.push(failure);
                appendFileSync(join(runDir, "judge-errors.jsonl"), `${JSON.stringify(failure)}\n`, { mode: 0o600 });
                console.error(`${trial.id}: judge failed: ${failure.reason}`);
                continue;
            }
            appendFileSync(receiptPath, `${JSON.stringify(receipt)}\n`, { mode: 0o600 });
            receipts.push(receipt);
            judged.add(trial.id);
        }
    } finally {
        if (started) {
            await client.stop();
        }
    }

    const charges = new Map();
    const sessions = new Set(receipts.map(receipt => receipt.sessionId));
    for (const entry of readdirSync(home, { recursive: true, withFileTypes: true })) {
        if (entry.name !== "events.jsonl" || !entry.isFile()) {
            continue;
        }
        const events = jsonLines(join(entry.parentPath, entry.name));
        const start = events.find(event => event.type === "session.start");
        const usage = events.filter(event => ["session.usage_checkpoint", "session.shutdown"].includes(event.type))
            .map(event => event.data.totalNanoAiu).filter(Number.isSafeInteger);
        if (start) {
            sessions.add(start.data.sessionId);
            if (usage.length) {
                charges.set(start.data.sessionId, usage.at(-1));
            }
        }
    }
    const missingCharges = [...sessions].filter(id => !charges.has(id));
    if (missingCharges.length) {
        console.error(`Missing native billing receipts for ${missingCharges.length} judge session(s); total usage not recorded`);
    }
    const judgeNanoAiu = missingCharges.length ? null : [...charges.values()].reduce((sum, charge) => sum + charge, 0);
    writeFileSync(join(runDir, "judgments.json"), `${JSON.stringify({ receipts, judgeNanoAiu, unjudged }, null, 2)}\n`);
    console.log(`Judged ${receipts.length} trials; ${unjudged.length} unjudged. Judge usage: ${judgeNanoAiu === null ? "not recorded" : `${judgeNanoAiu / 1e9} AI credits`}`);
    return unjudged.length;
}
