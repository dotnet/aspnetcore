import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { lstatSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from "node:fs";
import { dirname, join, posix } from "node:path";

const hash = data => createHash("sha256").update(data).digest("hex");
const rootInstructions = new Set([".github/copilot-instructions.md", "AGENTS.md"]);
const scopedInstruction = path => /^\.github\/instructions\/(?:[^/]+\/)*[^/]+\.instructions\.md$/.test(path);
const nestedAgents = path => path.endsWith("/AGENTS.md");
const reviewSkill = ".github/skills/code-review/SKILL.md";

const docsDocumentation = path => path.startsWith("docs/") && path.endsWith(".md");
const rootDocumentation = path => !path.includes("/") && path.endsWith(".md");
const sourceDocumentation = path => path.startsWith("src/") && path.endsWith(".md");
const linkedDocumentation = path => sourceDocumentation(path) || docsDocumentation(path) || rootDocumentation(path);

function localDocumentationTarget(from, raw) {
    const cleaned = raw.startsWith("<") && raw.endsWith(">") ? raw.slice(1, -1) : raw;
    const target = cleaned.split(/[?#]/)[0];
    if (!target || /^[a-z][a-z0-9+.-]*:/i.test(target) || target.startsWith("//") || target.includes("*")) {
        return null;
    }
    const normalized = target.startsWith("/")
        ? posix.normalize(target.slice(1))
        : posix.normalize(posix.join(posix.dirname(from), target));
    return normalized && normalized !== "." && normalized !== ".." && !normalized.startsWith("../") ? normalized : null;
}

function documentationReferences(path, content) {
    const targets = [
        ...[...content.matchAll(/\]\(([^)\s]+)(?:\s+"[^"]*")?\)/g)].map(([, target]) => localDocumentationTarget(path, target)),
        ...[...content.matchAll(/`(docs\/[^`]+)`/g)].map(([, target]) => localDocumentationTarget(path, `/${target}`)),
    ];
    return targets.filter(target => target && linkedDocumentation(target));
}

export function prepareGuidance(repo, directory) {
    const git = (...args) => execFileSync("git", ["--no-pager", ...args], { cwd: repo, maxBuffer: 32 * 1024 * 1024 });
    const revision = git("rev-parse", "HEAD").toString().trim();
    const tree = new Map(git("ls-tree", "-r", "-z", revision).toString().split("\0").filter(Boolean).map(record => {
        const [mode, type, id, path] = /^(\d+) (\w+) ([a-f0-9]+)\t([\s\S]+)$/.exec(record).slice(1);
        return [path, { mode, type, id }];
    }));
    const contents = new Map();
    const read = path => {
        if (!contents.has(path)) {
            const entry = tree.get(path);
            assert.ok(entry?.type === "blob" && /^100[67]\d\d$/.test(entry.mode), `Expected a regular guidance file: ${path}`);
            contents.set(path, git("cat-file", "blob", entry.id));
        }
        return contents.get(path);
    };
    const paths = new Set([...tree.keys()].filter(path =>
        path.startsWith(".agents/") || path.startsWith(".github/") || path === "AGENTS.md" || nestedAgents(path)));
    paths.delete(".github/mcp.json");
    for (const path of paths) {
        const isInstruction = rootInstructions.has(path) || scopedInstruction(path) || nestedAgents(path) || path === reviewSkill ||
            (path.startsWith(".agents/") && path.endsWith(".md"));
        if (isInstruction || linkedDocumentation(path)) {
            for (const target of documentationReferences(path, read(path).toString("utf8"))) {
                paths.add(target);
            }
        }
    }
    assert.ok(paths.has(reviewSkill), "Candidate review skill is missing");
    mkdirSync(directory);
    return [...paths].sort().map(path => {
        const bytes = read(path);
        const output = join(directory, path);
        mkdirSync(dirname(output), { recursive: true });
        writeFileSync(output, bytes, { flag: "wx" });
        return { path, sha256: hash(bytes) };
    });
}

export function verifyGuidance(directory, manifest) {
    const paths = new Set();
    function walk(dir, prefix) {
        for (const entry of readdirSync(dir, { withFileTypes: true })) {
            const path = `${prefix}${entry.name}`;
            if (entry.isDirectory()) {
                walk(join(dir, entry.name), `${path}/`);
            } else {
                assert.ok(entry.isFile(), `Not a regular guidance file: ${path}`);
                paths.add(path);
            }
        }
    }
    assert.ok(lstatSync(directory).isDirectory(), "Expected an instruction-only working directory");
    walk(directory, "");
    assert.deepEqual([...paths].sort(), manifest.map(({ path }) => path), "Guidance directory differs from the manifest");
    for (const { path, sha256 } of manifest) {
        assert.equal(hash(readFileSync(join(directory, path))), sha256, `Prepared guidance changed: ${path}`);
    }
}

export function assertInstructionSources(sources, manifest, directory) {
    const paths = manifest.map(({ path }) => path);
    const expected = new Set(paths.filter(path => rootInstructions.has(path) || scopedInstruction(path)));
    const children = paths.filter(nestedAgents);
    let childIndexSeen = false;
    for (const { sourcePath, type, content, defaultDisabled } of sources) {
        assert.ok(!defaultDisabled, `Guidance source is disabled: ${sourcePath}`);
        if (type === "child-instructions" && sourcePath === "child instruction files") {
            assert.ok(!childIndexSeen, "Duplicate child instruction index");
            childIndexSeen = true;
            const indexed = [...content.matchAll(/^\| '([^']+)' \|$/gm)].map(([, path]) => path.replaceAll("\\", "/"));
            assert.ok(indexed.length && new Set(indexed).size === indexed.length &&
                indexed.every(path => children.includes(path)), "Unexpected child instruction index");
            continue;
        }
        const path = sourcePath.replaceAll("\\", "/");
        assert.ok(expected.delete(path), `Unexpected instruction source: ${path}`);
        assert.equal(content.replaceAll("\r\n", "\n").trim(), readFileSync(join(directory, path), "utf8").replaceAll("\r\n", "\n").trim(),
            `Loaded instruction differs from staged guidance: ${path}`);
    }
    assert.deepEqual([...expected], [], "Missing instruction sources");
}

export function estimateGuidanceTokens(events, stagedPaths, skill, count) {
    const system = events.find(event => event.type === "system.message")?.data.content;
    if (typeof system !== "string") {
        return null;
    }
    const automatic = [...system.matchAll(/<custom_instruction>([\s\S]*?)<\/custom_instruction>/g)]
        .reduce((sum, [, text]) => sum + count(text), 0);
    const reads = new Set(events.filter(({ type, data }) => type === "tool.execution_start" &&
        data.toolName === "review_git" && data.arguments.operation === "read" &&
        data.arguments.revision === undefined && stagedPaths.has(data.arguments.path))
        .map(event => event.data.toolCallId));
    const explicit = events.filter(({ type, data }) => type === "tool.execution_complete" &&
        data.success && reads.has(data.toolCallId))
        .reduce((sum, event) => sum + count(event.data.result.content), 0);
    return { skill: count(skill), automatic, explicit };
}
