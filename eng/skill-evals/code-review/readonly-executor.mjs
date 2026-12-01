import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { readCheckout, verifyCheckout } from "./checkout.mjs";

assert.ok(process.env.VALLY_TOOLS, "Set VALLY_TOOLS to the evaluation-tools directory");
const require = createRequire(resolve(process.env.VALLY_TOOLS, "package.json"));
const load = name => import(pathToFileURL(require.resolve(name)));
const { CopilotClient, defineTool } = await load("@github/copilot-sdk");
const { CopilotSdkExecutor } = await load("@microsoft/vally/executor");

export class ReadonlyClient extends CopilotClient {
    constructor(env, tools, telemetry, traceContext, review) {
        assert.ok(process.getuid?.() > 0, "Run this eval as an unprivileged user");
        const { REVIEW_EXPECTED_CLI_VERSION, REVIEW_TOOLS, REVIEW_HEAD, REVIEW_BASE_TIP, REVIEW_MERGE_BASE, REVIEW_SKILL_DIR, ...runtimeEnv } = env;
        super({ env: runtimeEnv, telemetry, onGetTraceContext: traceContext });
        this.tools = tools;
        this.expectedVersion = REVIEW_EXPECTED_CLI_VERSION;
        this.review = review;
        assert.match(this.expectedVersion ?? "", /^\d+\.\d+\.\d+$/);
        assert.ok(runtimeEnv.COPILOT_CLI_PATH, "Set COPILOT_CLI_PATH to the pinned CLI binary");
    }

    async createSession(config) {
        const { version } = await this.getStatus();
        assert.equal(version, this.expectedVersion, "Unexpected Copilot CLI version");
        const extra = this.review ? this.reviewConfig(config.workingDirectory) : {};
        const session = await super.createSession({
            ...config,
            ...extra,
            availableTools: this.tools,
            enableConfigDiscovery: false,
            skipCustomInstructions: true,
            requestExtensions: false,
        });
        try {
            await session.rpc.tools.initializeAndValidate();
            const { tools } = await session.rpc.tools.getCurrentMetadata();
            assert.deepEqual(tools.map(tool => tool.name).sort(), this.tools.toSorted(),
                "Unexpected runtime tool set");
            return session;
        } catch (error) {
            await session.disconnect();
            throw error;
        }
    }

    async resumeSession() {
        throw new Error("Every trial requires a fresh session");
    }

    reviewConfig(directory) {
        const { pins, skillDir } = this.review;
        verifyCheckout(directory, pins);
        return {
            skillDirectories: [skillDir],
            tools: [defineTool("review_git", {
                description: "Read frozen, tracked Git objects only. Use files for changed paths, diff for the merge-base-to-head patch, list for directory entries, read for a file, or search for a literal string.",
                parameters: {
                    type: "object",
                    properties: {
                        operation: { type: "string", enum: ["files", "diff", "list", "read", "search"] },
                        revision: { type: "string", enum: ["head", "baseTip", "mergeBase"] },
                        path: { type: "string", description: "Repository-relative file path for read, optional directory path for list (defaults to the root), or optional path to narrow other operations." },
                        query: { type: "string", description: "Literal string for search; results include two context lines." },
                        startLine: { type: "integer", minimum: 1, description: "First source, diff, or search output line to return (default: 1)." },
                        endLine: { type: "integer", minimum: 1, description: "Last source, diff, or search output line to return, inclusive." },
                        ignoreCase: { type: "boolean", description: "Make the literal search case-insensitive." },
                    },
                    required: ["operation"],
                    additionalProperties: false,
                },
                handler: args => readCheckout(directory, pins, args),
            })],
        };
    }
}

export function registerExecutors(registry) {
    const executor = new CopilotSdkExecutor({
        createClient() {
            throw new Error("A review trial requires an isolated environment");
        },
        createEnvClient(env, telemetry, traceContext) {
            const tools = env.REVIEW_TOOLS?.split(",");
            assert.deepEqual(tools, ["review_git", "skill"], "Unexpected review tool profile");
            const { REVIEW_HEAD: head, REVIEW_BASE_TIP: baseTip, REVIEW_MERGE_BASE: mergeBase, REVIEW_SKILL_DIR: skillDir } = env;
            assert.ok(skillDir, "Set the trusted review skill directory");
            return new ReadonlyClient(env, tools, telemetry, traceContext, { pins: { head, baseTip, mergeBase }, skillDir });
        },
    });
    executor.name = "readonly-copilot";
    registry.register(executor);
}
