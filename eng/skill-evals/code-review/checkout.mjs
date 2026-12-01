import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { mkdirSync, realpathSync, writeFileSync } from "node:fs";
import { join } from "node:path";

const publicRepo = "https://github.com/dotnet/aspnetcore.git";
const oid = /^[0-9a-f]{40}$/;
const outputLimit = 32 * 1024 * 1024;
const gitNull = "/dev/null";
const env = {
    ...Object.fromEntries(Object.entries(process.env).filter(([key]) => !key.startsWith("GIT_"))),
    GIT_CONFIG_GLOBAL: gitNull,
    GIT_CONFIG_NOSYSTEM: "1",
    GIT_ATTR_NOSYSTEM: "1",
    GIT_NO_REPLACE_OBJECTS: "1",
    GIT_TERMINAL_PROMPT: "0",
};
const gitArgs = ["--no-pager", "--no-optional-locks", "-c", `core.hooksPath=${gitNull}`,
    "-c", `core.attributesFile=${gitNull}`, "-c", "core.autocrlf=false"];
const git = (cwd, ...args) => execFileSync("git", [...gitArgs, ...args], { cwd, env, maxBuffer: outputLimit, encoding: "utf8" });
const has = (cwd, pin) => spawnSync("git", [...gitArgs, "cat-file", "-e", `${pin}^{commit}`], { cwd, env, stdio: "ignore" }).status === 0;
const pinsOf = ({ head, baseTip, mergeBase }) => {
    assert.ok([head, baseTip, mergeBase].every(pin => typeof pin === "string" && oid.test(pin)), "Invalid frozen Git pins");
    return { head, baseTip, mergeBase };
};

export function createObjectCache(runDir, donor) {
    const cache = join(runDir, "objects.git");
    const objects = realpathSync(join(donor, "objects"));
    assert.doesNotMatch(objects, /[\r\n]/, "Git object store path contains a newline");
    git(runDir, "init", "--quiet", "--bare", "--initial-branch=main", "--template=", cache);
    writeFileSync(join(cache, "objects", "info", "alternates"), `${objects}\n`, { flag: "wx" });
    return cache;
}

export function verifyCheckout(directory, item) {
    const { head, baseTip, mergeBase } = pinsOf(item);
    assert.equal(git(directory, "rev-parse", "HEAD").trim(), head, "Checkout HEAD differs from the frozen review head");
    for (const pin of [head, baseTip, mergeBase]) {
        assert.ok(has(directory, pin), `Checkout cannot read frozen commit ${pin}`);
        git(directory, "cat-file", "-e", `${pin}^{tree}`);
    }
}

export function prepareCheckout(cache, directory, item, { fetchMissing }) {
    const { head, baseTip, mergeBase } = pinsOf(item);
    for (const pin of new Set([head, baseTip, mergeBase])) {
        if (!has(cache, pin) && fetchMissing) {
            console.log(`Fetching frozen commit ${pin}`);
            git(cache, "fetch", "--no-tags", "--no-write-fetch-head", publicRepo, pin);
        }
        assert.ok(has(cache, pin), `Object store is missing frozen commit ${pin}`);
    }
    if (fetchMissing) {
        assert.equal(git(cache, "merge-base", "--all", head, baseTip).trim(), mergeBase, "Frozen merge base changed");
    }
    mkdirSync(directory);
    git(cache, "worktree", "add", "--quiet", "--detach", directory, head);
    verifyCheckout(directory, item);
}

export function readCheckout(directory, item, { operation, revision = "head", path, query }) {
    const pins = pinsOf(item);
    assert.ok(Object.hasOwn(pins, revision), "Revision must be head, baseTip, or mergeBase");
    if (path !== undefined) {
        assert.ok(typeof path === "string" && path.length && !/^[/:]|[\\\0]/.test(path) &&
            path.split("/").every(part => part && part !== "." && part !== ".."), "Expected a repository-relative Git path");
    }
    const literalPath = path === undefined ? [] : [`:(literal)${path}`];
    if (operation === "diff" || operation === "files") {
        return git(directory, "diff", "--no-ext-diff", "--no-textconv", "--no-color", "--no-relative",
            ...(operation === "files" ? ["--name-status"] : []), pins.mergeBase, pins.head, "--", ...literalPath);
    }
    if (operation === "read") {
        assert.ok(path, "A file path is required");
        return git(directory, "cat-file", "blob", `${pins[revision]}:${path}`);
    }
    if (operation === "list") {
        const tree = path === undefined ? pins[revision] : `${pins[revision]}:${path}`;
        return git(directory, "ls-tree", "--name-only", tree);
    }
    if (operation === "search") {
        assert.ok(typeof query === "string" && query.length && !/[\0\r\n]/.test(query), "A single-line literal search query is required");
        const result = spawnSync("git", [...gitArgs, "grep", "--no-textconv", "-I", "-n", "-F", "-e", query,
            pins[revision], "--", ...literalPath], { cwd: directory, env, maxBuffer: outputLimit, encoding: "utf8" });
        if (result.error) {
            throw result.error;
        }
        assert.ok(result.status === 0 || (result.status === 1 && !result.stderr), result.stderr || "Git search failed");
        return result.stdout || "No matches.";
    }
    throw new Error("Unknown Git review operation");
}
