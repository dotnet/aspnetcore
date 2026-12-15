import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { guidanceView, readCheckout, readOnlyPermission, verifyCheckout } from "./checkout.mjs";
import { assertInstructionSources } from "./guidance.mjs";

assert.ok(process.env.VALLY_TOOLS, "Set VALLY_TOOLS to the evaluation-tools directory");
const require = createRequire(resolve(process.env.VALLY_TOOLS, "package.json"));
const load = name => import(pathToFileURL(require.resolve(name)));
const { CopilotClient, defineTool } = await load("@github/copilot-sdk");
const { CopilotSdkExecutor } = await load("@microsoft/vally/executor");

export class ReadonlyClient extends CopilotClient {
    constructor(env, tools, telemetry, traceContext, review) {
        assert.ok(process.getuid?.() > 0, "Run this eval as an unprivileged user");
        const { REVIEW_EXPECTED_CLI_VERSION, REVIEW_TOOLS, REVIEW_HEAD, REVIEW_BASE_TIP, REVIEW_MERGE_BASE,
            REVIEW_SKILL_DIR, REVIEW_GUIDANCE_DIR, REVIEW_PLAN_PATH, ...runtimeEnv } = env;
        super({ env: runtimeEnv, workingDirectory: review?.guidanceDir, telemetry, onGetTraceContext: traceContext });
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
            skipCustomInstructions: !this.review,
            requestExtensions: false,
            onPermissionRequest: request => readOnlyPermission(request, this.review !== undefined),
        });
        try {
            await session.rpc.tools.initializeAndValidate();
            const { tools } = await session.rpc.tools.getCurrentMetadata();
            assert.deepEqual(tools.map(tool => tool.name).sort(), this.tools.toSorted(),
                "Unexpected runtime tool set");
            if (this.review) {
                const { sources } = await session.rpc.instructions.getSources();
                assertInstructionSources(sources, this.review.manifest, this.review.guidanceDir);
                const { skills } = await session.rpc.skills.list();
                assert.deepEqual(skills.filter(skill => skill.enabled).map(skill => skill.name), ["code-review"],
                    "Unexpected enabled reviewer skills");
            }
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
        const { pins, skillDir, guidanceDir, manifest } = this.review;
        verifyCheckout(directory, pins);
        const guidance = guidanceView(directory, pins, guidanceDir, manifest);
        return {
            workingDirectory: guidanceDir,
            skillDirectories: [skillDir],
            includedBuiltinSkills: [],
            mcpServers: {},
            tools: [defineTool("review_git", {
                description: "Read frozen Git objects and staged guidance. Use files for changed paths, diff for the merge-base-to-head patch, list for frozen directory entries, read for a file, or search for a literal string in frozen source. Use read without a revision for instruction files, nested AGENTS.md, and their referenced docs; use this instead of view. If the PR changes the file, the default read uses PR head. Use an explicit revision for frozen source.",
                parameters: {
                    type: "object",
                    properties: {
                        operation: { type: "string", enum: ["files", "diff", "list", "read", "search"] },
                        revision: { type: "string", enum: ["head", "baseTip", "mergeBase"] },
                        path: { type: "string", description: "Repository-relative path with forward slashes, even if an instruction index displays backslashes. Optional for list, diff, files, and search." },
                        query: { type: "string", description: "Literal string for search; results include two context lines." },
                        startLine: { type: "integer", minimum: 1, description: "First source, diff, or search output line to return (default: 1)." },
                        endLine: { type: "integer", minimum: 1, description: "Last source, diff, or search output line to return, inclusive." },
                        ignoreCase: { type: "boolean", description: "Make the literal search case-insensitive." },
                    },
                    required: ["operation"],
                    additionalProperties: false,
                },
                handler: args => readCheckout(directory, pins, args, guidance),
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
            const { REVIEW_HEAD: head, REVIEW_BASE_TIP: baseTip, REVIEW_MERGE_BASE: mergeBase,
                REVIEW_SKILL_DIR: skillDir, REVIEW_GUIDANCE_DIR: guidanceDir, REVIEW_PLAN_PATH: planPath } = env;
            assert.ok(skillDir && guidanceDir && planPath, "Set the prepared guidance and review skill paths");
            const { manifest } = JSON.parse(readFileSync(planPath, "utf8"));
            return new ReadonlyClient(env, tools, telemetry, traceContext, { pins: { head, baseTip, mergeBase }, skillDir, guidanceDir, manifest });
        },
    });
    executor.name = "readonly-copilot";
    registry.register(executor);
}
