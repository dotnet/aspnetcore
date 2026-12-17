import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

const prompt = readFileSync(new URL("./caller-prompt.md", import.meta.url), "utf8").replaceAll("\r\n", "\n").trimEnd();

export function reviewProfile(source) {
    const text = source.replaceAll("\r\n", "\n");
    const model = /^model: ([\w.-]+)$/m.exec(text)?.[1];
    const cliVersion = /^engine:\n  id: copilot\n(?:  #[^\n]*\n)*  version: "(\d+\.\d+\.\d+)"/m.exec(text)?.[1];
    const timeoutSeconds = Number(/^timeout-minutes: ([1-9]\d*)$/m.exec(text)?.[1]) * 60;
    assert.ok(model && cliVersion, "Cannot read the /review runtime profile");
    assert.ok(Number.isSafeInteger(timeoutSeconds), "Cannot read the /review step timeout");
    return { model, cliVersion, tools: ["review_git", "skill"], timeout: `${timeoutSeconds}s`, prompt };
}

export function reviewSpec({ name, runs }, { id, head, baseTip, mergeBase }, { prompt, model, cliVersion, tools, timeout }) {
    return {
        name,
        description: "Frozen code-only review corpus",
        type: "capability",
        defaults: { executor: "readonly-copilot", runs, model, timeout },
        scoring: { weights: { "tool-calls": 1 }, threshold: 1 },
        agent_environment: {
            env: { REVIEW_EXPECTED_CLI_VERSION: cliVersion, REVIEW_TOOLS: tools.join(","), REVIEW_HEAD: head,
                REVIEW_BASE_TIP: baseTip, REVIEW_MERGE_BASE: mergeBase },
        },
        stimuli: [{
            name: id,
            prompt,
            graders: [{ type: "tool-calls", config: {
                disallowed: [{ name: `^(?!(?:${tools.join("|")})$).+` }],
            } }],
        }],
    };
}
