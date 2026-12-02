import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { mkdirSync, realpathSync, writeFileSync } from "node:fs";
import { join } from "node:path";

const publicRepo = "https://github.com/dotnet/aspnetcore.git";
const oid = /^[0-9a-f]{40}$/;
const outputLimit = 32 * 1024 * 1024;
const pageLines = 200;
const pageBytes = 16 * 1024 - 256;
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

function splitLines(text) {
    return text ? text.replace(/\r?\n$/, "").split(/\r?\n/) : [];
}

function frozenDiff(directory, { mergeBase, head }, options, paths = []) {
    return git(directory, "diff", "--no-ext-diff", "--no-textconv", "--no-color", "--no-relative",
        ...options, mergeBase, head, "--", ...paths);
}

export function rightSideRanges(directory, item) {
    const output = frozenDiff(directory, pinsOf(item), ["--raw", "-z", "--patch"]);
    const ranges = new Map();
    if (!output) {
        return ranges;
    }

    // Git puts the NUL-delimited raw paths before the patches, in the same file order.
    const separator = output.indexOf("\0\0");
    assert.ok(separator >= 0, "Missing frozen diff path records");
    const records = output.slice(0, separator).split("\0");
    const patches = output.slice(separator + 2).split(/^diff --git /m).slice(1);
    let file = 0;
    for (let index = 0; index < records.length;) {
        const status = / ([A-Z])\d*$/.exec(records[index++])?.[1];
        assert.ok(status, "Invalid frozen diff path record");
        const path = records[index++];
        const rightPath = status === "R" || status === "C" ? records[index++] : path;
        const patch = patches[file++];
        assert.ok(rightPath && patch !== undefined, "Missing frozen diff path or patch");
        if (status !== "D") {
            ranges.set(rightPath, [...patch.matchAll(/^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@/gm)]
                .map(([, start, count = "1"]) => [Number(start), Number(start) + Number(count)]));
        }
    }
    assert.equal(file, patches.length, "Frozen diff path and patch counts differ");
    return ranges;
}

function boundedLines(lines, startLine, endLine, format) {
    let remainingBytes = pageBytes;
    let index = startLine - 1;
    const page = [];
    for (; index < Math.min(endLine, lines.length) && page.length < pageLines; index++) {
        const line = format(lines[index], index + 1);
        const bytes = Buffer.byteLength(line) + 1;
        if (bytes > remainingBytes) {
            if (!page.length) {
                page.push(`${Buffer.from(line).subarray(0, pageBytes - 24).toString("utf8")} [line truncated]`);
                index++;
            }
            break;
        }
        page.push(line);
        remainingBytes -= bytes;
    }
    return { text: page.length ? `${page.join("\n")}\n` : "", nextLine: index + 1 };
}

function linePage(output, startLine, endLine, numbered) {
    const lines = splitLines(output);
    if (startLine > lines.length && (lines.length > 0 || startLine > 1)) {
        return `No output at startLine: ${startLine}; ${lines.length} lines available.`;
    }
    const { text, nextLine } = boundedLines(lines, startLine, endLine, (line, number) => numbered ? `${number}: ${line}` : line);
    return nextLine <= Math.min(endLine, lines.length) ? `${text}[Next page: startLine: ${nextLine}]\n` : text;
}

export function readCheckout(directory, item, { operation, revision = "head", path, query, startLine, endLine, ignoreCase }) {
    const pins = pinsOf(item);
    assert.ok(Object.hasOwn(pins, revision), "Revision must be head, baseTip, or mergeBase");
    if (path !== undefined) {
        assert.ok(typeof path === "string" && path.length && !/^[/:]|[\\\0]/.test(path) &&
            path.split("/").every(part => part && part !== "." && part !== ".."), "Expected a repository-relative Git path");
    }
    const literalPath = path === undefined ? [] : [`:(literal)${path}`];
    if (["diff", "read", "search"].includes(operation)) {
        startLine ??= 1;
        endLine ??= Number.MAX_SAFE_INTEGER;
        assert.ok(Number.isSafeInteger(startLine) && startLine > 0 && Number.isSafeInteger(endLine) && endLine >= startLine,
            "Expected a positive, inclusive line range");
    }
    if (operation === "diff" || operation === "files") {
        const output = frozenDiff(directory, pins, operation === "files" ? ["--name-status"] : [], literalPath);
        return operation === "diff" ? linePage(output, startLine, endLine, false) : output;
    }
    if (operation === "read") {
        assert.ok(path, "A file path is required");
        return linePage(git(directory, "cat-file", "blob", `${pins[revision]}:${path}`), startLine, endLine, true);
    }
    if (operation === "list") {
        const tree = path === undefined ? pins[revision] : `${pins[revision]}:${path}`;
        return git(directory, "ls-tree", "--name-only", tree);
    }
    if (operation === "search") {
        assert.ok(typeof query === "string" && query.length && !/[\0\r\n]/.test(query), "A single-line literal search query is required");
        assert.ok(ignoreCase === undefined || typeof ignoreCase === "boolean", "ignoreCase must be a boolean");
        if (path !== undefined) {
            const object = spawnSync("git", [...gitArgs, "cat-file", "-e", `${pins[revision]}:${path}`], { cwd: directory, env });
            if (object.error) {
                throw object.error;
            }
            assert.equal(object.status, 0, `Search path does not exist at ${revision}: ${path}`);
        }
        const result = spawnSync("git", [...gitArgs, "grep", "--no-textconv", "--no-color", "--no-heading",
            "-I", "-z", "-n", "--column", "-C", "2", "-F", ...(ignoreCase ? ["-i"] : []), "-e", query,
            pins[revision], "--", ...literalPath], { cwd: directory, env, maxBuffer: outputLimit, encoding: "utf8" });
        if (result.error) {
            if (result.error.code === "ENOBUFS") {
                throw new Error("Too many search results; narrow the path or query", { cause: result.error });
            }
            throw result.error;
        }
        assert.ok(result.status === 0 || (result.status === 1 && !result.stderr), result.stderr || "Git search failed");
        if (result.status === 1) {
            return "No matches.";
        }
        // With --column, only match lines have a column field; context lines do not.
        const prefix = `${pins[revision]}:`;
        const entries = [...result.stdout.matchAll(new RegExp(`^--\\r?\\n|^${prefix}([^\\0]+)\\0(\\d+)\\0(?:(\\d+)\\0)?([^\\n]*)\\n`, "gm"))]
            .map(([record, file, line, column, content]) => ({
                match: column !== undefined,
                text: file === undefined ? record.trimEnd() :
                    `${file.replaceAll("\n", "\\n")}${column ? ":" : "-"}${line}${column ? ":" : "-"}${content.replace(/\r$/, "")}`,
            }));
        if (startLine > entries.length) {
            return `No search output at startLine: ${startLine}; ${entries.length} lines available.`;
        }
        const lastLine = Math.min(endLine, entries.length);
        const { text, nextLine } = boundedLines(entries, startLine, lastLine, entry => entry.text);
        if (nextLine > lastLine) {
            return text;
        }
        const omitted = entries.slice(nextLine - 1, lastLine).filter(entry => entry.match).length;
        const notice = omitted ? `${omitted} more matches` : "More context omitted";
        return `${text}[${notice}; narrow the path or query, or use startLine: ${nextLine}]\n`;
    }
    throw new Error("Unknown Git review operation");
}
