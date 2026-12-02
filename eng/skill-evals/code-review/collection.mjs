import assert from "node:assert/strict";
import { parseReview, plannedTrials } from "./results.mjs";

export function collectTrials(groups, lines, audit, checkAnchors = trial => trial) {
    const expected = new Map(plannedTrials(groups).map(trial => [trial.id, trial]));
    const rows = new Map();
    const warnings = [];
    for (const [index, line] of lines.entries()) {
        if (!line.trim()) {
            continue;
        }
        let row;
        try {
            row = JSON.parse(line);
        } catch {
            warnings.push(`Invalid JSON on Vally results line ${index + 1}`);
            continue;
        }
        if (row?.type !== "trial-result") {
            continue;
        }
        const trialIndex = Number(/::trial-(\d+)$/.exec(row.itemId)?.[1]);
        const id = `${row.stimulus}/${trialIndex + 1}`;
        if (!expected.has(id)) {
            warnings.push(`Unexpected Vally trial: ${id}`);
            continue;
        }
        const records = rows.get(id) ?? [];
        records.push(row);
        rows.set(id, records);
    }

    const trials = [...expected].map(([id, { group, caseId, index }]) => {
        const records = rows.get(id) ?? [];
        const trial = { id, caseId };
        if (!records.length) {
            return { ...trial, nanoAiu: null, status: "missing", reason: "Missing Vally trial", findings: [] };
        }
        let nanoAiu = null;
        try {
            assert.equal(records.length, 1, "Duplicate Vally trial");
            const [row] = records;
            const cost = row.trajectory?.metrics?.tokenUsage?.cost;
            if (cost?.unit === "nano-aiu" && Number.isSafeInteger(cost.amount)) {
                nanoAiu = cost.amount;
            }
            assert.equal(row.evalName, group.name, "Unexpected Vally eval");
            assert.equal(row.status, "success", `Vally trial status: ${row.status}`);
            assert.equal(row.trajectory?.endReason, "completed", "Review trajectory did not complete");
            const parsed = parseReview(row.trajectory.output);
            if (["blocked", "incomplete", "malformed"].includes(parsed.status)) {
                return { ...trial, nanoAiu, ...parsed };
            }
            const warning = audit(row, group, index);
            if (warning) {
                warnings.push(warning);
            }
            const result = { ...trial, nanoAiu, ...parsed };
            return parsed.status === "findings" ? checkAnchors(result) : result;
        } catch (error) {
            return { ...trial, nanoAiu, status: "error", reason: error.message, findings: [] };
        }
    });
    return { trials, warnings };
}
