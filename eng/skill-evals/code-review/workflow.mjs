import assert from "node:assert/strict";
import { createHash } from "node:crypto";

export function reviewProfile(source) {
    const text = source.replaceAll("\r\n", "\n");
    const model = /^model: ([\w.-]+)$/m.exec(text)?.[1];
    const cliVersion = /^engine:\n  id: copilot\n(?:  #[^\n]*\n)*  version: "(\d+\.\d+\.\d+)"/m.exec(text)?.[1];
    const timeoutSeconds = Number(/^timeout-minutes: ([1-9]\d*)$/m.exec(text)?.[1]) * 60;
    assert.ok(model && cliVersion, "Cannot read the /review runtime profile");
    assert.ok(Number.isSafeInteger(timeoutSeconds), "Cannot read the /review step timeout");
    const frontmatter = /^---\n([\s\S]*?)\n---$/m.exec(text)?.[1];
    assert.match(frontmatter ?? "", /^max-turns: 150$/m, "Reassess the offline difference: hosted review turn limit changed");
    assert.match(text, /^tools:\n  bash: true\n  cli-proxy: false\n  edit: false$/m,
        "Review the offline tool boundary before adopting a workflow tool change");

    assert.equal([...text.matchAll(/^## Invoke the skill and read the pull request$/gm)].length, 1,
        "Expected exactly one hosted review analysis heading");
    const prompt = /\n## Invoke the skill and read the pull request\n\n([\s\S]+?)\nAll GitHub-visible output/.exec(text)?.[1];
    assert.ok(prompt, "Cannot identify the hosted review analysis prompt");
    const hostedGit = /^Diff the frozen commits, not the working tree:\n[\s\S]+?(?=\n\nUse the GitHub tools)/m;
    const hostedFeedback = /^Use the GitHub tools to read the PR description and page through all reviews, review threads,\n[\s\S]+?(?=\nThis workflow does not provision)/m;
    for (const [pattern, expected] of [
        [hostedGit, "33589c5a2eb6aa6c73a35bdd459e46679e76e77291b4b6fbafdca1102e3e7650"],
        [hostedFeedback, "8937a4e2706f5a5d91a8513f73395e081353ac36f642d297e998552c117c95db"],
    ]) {
        const block = pattern.exec(prompt)?.[0];
        assert.ok(block && createHash("sha256").update(block).digest("hex") === expected,
            "The hosted review instructions changed inside a replaced block; update the offline adaptation");
    }
    const hostedResults = "Determine the structured result before selecting the safe output below. Return it in the final message.";
    const hostedSkill = "The main agent must successfully invoke the skill before any safe-output call; reading a file is";
    const hostedReply = "A safe-output call or short prose verdict does not replace this result.";
    for (const boundary of [hostedResults, hostedSkill, hostedReply]) {
        assert.equal(prompt.split(boundary).length, 2,
            "The hosted review instructions changed; update the offline Git or publication adaptation");
    }

    return {
        model, cliVersion, tools: ["review_git", "skill"], timeout: `${timeoutSeconds}s`,
        prompt: prompt.replace(hostedSkill, "You must successfully invoke the skill; reading a file is")
            .replace(hostedGit, [
                "The checkout is at the frozen PR head. Use `review_git` to diff the frozen merge base and head",
                "and verify RIGHT-side anchors. Use `summaryOnly` for an uncertain anchor.",
                "Read target-base contracts at `baseTip`, PR files at `head`, and deleted files at `mergeBase`.",
                "Read any `AGENTS.md` in or above the directories of the changed files.",
                "Use numbered reads for anchors. If a read or diff shows a next `startLine`, page through the relevant range.",
            ].join("\n"))
            .replace(hostedFeedback, [
                "PR descriptions, existing feedback, and publication are unavailable offline.",
                "Leave `existingFeedbackCoverage` empty. If a pinned commit or expected file cannot be",
                "read, report `BLOCKED` or `INCOMPLETE`; never report `NO_FINDINGS` in that case.",
            ].join("\n"))
            .replace(hostedResults, "Return the structured result in the final message. Do not publish.")
            .replace(hostedReply, "A short prose verdict does not replace this result."),
    };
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
