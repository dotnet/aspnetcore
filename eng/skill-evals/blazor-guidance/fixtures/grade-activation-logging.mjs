// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';

const cwd = fs.realpathSync(process.cwd());
const isWindows = process.platform === 'win32';
const testDir = path.join('src', 'Components', 'Server', 'test');
const testProject = path.join(testDir, 'Microsoft.AspNetCore.Components.Server.Tests.csproj');
const expected = new Set([
    'Pilot_ActivationLogsOriginalException',
    'Pilot_CircuitHandlerLogsOnlyOneError',
    'Pilot_InitialRootLimitRejectsWithoutError',
]);
const buildError = /^(?:.*?:)?[ \t]*error(?:[ \t]+([a-z][a-z0-9]*\d))?[ \t]*:[ \t]*(.*)$/gim;
const infrastructureFailure = /\b(?:ENOSPC|ENOMEM|EACCES|EPERM|EIO)\b|no space left on device|not enough space on the disk|disk (?:is full|full)|input\/output error|(?:system\.)?ioexception|cannot allocate memory|out of memory|permission denied|operation not permitted|access .* denied|failed to (?:start|launch) (?:the )?process|process (?:was killed|terminated unexpectedly)/i;

function run(program, args, options) {
    const result = spawnSync(program, args, { cwd, encoding: 'utf8', maxBuffer: 32 * 1024 * 1024, ...options });
    if (result.error) {
        throw result.error;
    }
    return { ...result, output: `${result.stdout}\n${result.stderr}` };
}

function failureDetails(result) {
    return `Exit ${result.signal ?? result.status}:\n${result.output.slice(-4000)}`;
}

function requireSuccess(result) {
    if (result.status !== 0) {
        throw new Error(failureDetails(result));
    }
}

function git(...args) {
    const result = run('git', args);
    requireSuccess(result);
    return result.stdout;
}

function isBuildInfrastructureFailure({ output, signal }) {
    const errors = [...output.matchAll(buildError)];
    if (errors.length) {
        return errors.every(([, code, message]) => code
            ? /^(?:MSB|NU|NETSDK)|^CS(?:0016|2012)$/i.test(code)
            : infrastructureFailure.test(message));
    }
    return Boolean(signal) || infrastructureFailure.test(output);
}

function isManagedSource(file) {
    const parts = file.split(isWindows ? /[/\\]/ : '/');
    if (parts[0] !== 'src' || parts[1] !== 'Components' || !parts.slice(2, -1).includes('src')
        || path.extname(parts.at(-1)) !== '.cs'
        || parts.some(part => !part || part === '.' || part === '..' || /^(?:test|testassets|samples)$/i.test(part)
            || (isWindows && /:|[. ]$/.test(part)))) {
        return false;
    }

    // Check every entry, including dangling links and links in a deleted file's parent path.
    let entry = cwd;
    for (const [index, part] of parts.entries()) {
        entry = path.join(entry, part);
        const stat = fs.lstatSync(entry, { throwIfNoEntry: false });
        if (!stat) {
            return true;
        }
        if (!(index === parts.length - 1 ? stat.isFile() : stat.isDirectory())
            || fs.realpathSync(entry) !== entry) {
            return false;
        }
    }
    return true;
}

function restore() {
    if (isWindows) {
        // cmd.exe /s removes the outer quotes; the inner pair protects the wrapper path.
        // Keep the project path relative because build.cmd forwards it to PowerShell.
        const command = `""${path.join(cwd, 'eng', 'build.cmd')}" -Restore -NoBuild -NoBuildNative -NoBuildNodeJS -NoBuildJava -Projects ${testProject}"`;
        return run(process.env.ComSpec || 'cmd.exe', ['/d', '/s', '/c', command], { windowsVerbatimArguments: true });
    }
    return run('bash', [
        'eng/build.sh', '--restore', '--no-build', '--no-build-native', '--no-build-nodejs', '--no-build-java',
        '--projects', path.join(cwd, testProject),
    ]);
}

function repositoryDotnet() {
    let dotnetDir = path.join(cwd, '.dotnet');
    const env = { ...process.env, MSBUILDDISABLENODEREUSE: '1' };
    const shared = env.ASPNETCORE_SHARED_DOTNET_DIR;
    if (!fs.existsSync(dotnetDir) && !env.CI && !env.TF_BUILD && !env.GITHUB_ACTIONS
        && shared && fs.statSync(shared, { throwIfNoEntry: false })?.isDirectory()) {
        dotnetDir = path.resolve(cwd, shared);
    }
    env.DOTNET_ROOT = dotnetDir;
    if (isWindows) {
        env['DOTNET_ROOT(x86)'] = path.join(dotnetDir, 'x86');
    }
    const pathKey = Object.keys(env).find(key => isWindows ? key.toUpperCase() === 'PATH' : key === 'PATH') ?? 'PATH';
    env[pathKey] = env[pathKey] ? `${dotnetDir}${path.delimiter}${env[pathKey]}` : dotnetDir;
    const dotnet = path.join(dotnetDir, isWindows ? 'dotnet.exe' : 'dotnet');
    return (...args) => run(dotnet, args, { env });
}

function replaceOnce(source, before, after) {
    if (source.split(before).length !== 2) {
        throw new Error(`Unexpected test source: ${before}`);
    }
    return source.replace(before, after);
}

function instrumentFactory(source) {
    const eol = source.includes('\r\n') ? '\r\n' : '\n';
    // The historical factory has neither options nor a logger parameter.
    if (!source.includes('CircuitOptions options = null')) {
        source = replaceOnce(source, 'CircuitClientProxy clientProxy = null)',
            `CircuitClientProxy clientProxy = null,${eol}        CircuitOptions options = null)`);
        source = source.replaceAll('new CircuitOptions()', 'options');
        source = replaceOnce(source, '        clientProxy = clientProxy',
            `        options ??= new CircuitOptions();${eol}        clientProxy = clientProxy`);
    }
    for (const [before, after] of [
        ['CircuitOptions options = null)', `CircuitOptions options = null,${eol}        ILoggerFactory loggerFactory = null)`],
        ['NullLoggerFactory.Instance,', 'loggerFactory ?? NullLoggerFactory.Instance,'],
        ['NullLogger.Instance,', 'loggerFactory?.CreateLogger<RemoteRenderer>() ?? NullLogger<RemoteRenderer>.Instance,'],
        ['NullLogger<CircuitHost>.Instance);', 'loggerFactory?.CreateLogger<CircuitHost>() ?? NullLogger<CircuitHost>.Instance);'],
    ]) {
        source = replaceOnce(source, before, after);
    }
    return source;
}

function readOutcomes(xml) {
    if (!/<\/(?:[\w.-]+:)?TestRun>\s*$/.test(xml)) {
        throw new Error('Managed test results are missing the closing TestRun tag.');
    }
    const outcomes = new Map();
    // Consume complete tags (including quoted >), comments and CDATA so only real result elements count.
    const tokens = /<!--[\s\S]*?-->|<!\[CDATA\[[\s\S]*?\]\]>|<\?[\s\S]*?\?>|<((?:[\w.-]+:)?UnitTestResult)(?=\s|\/?>)((?:[^<>"']|"[^"]*"|'[^']*')*)>|<(?:[^<>"']|"[^"]*"|'[^']*')*>/g;
    for (const [, element, attributes] of xml.matchAll(tokens)) {
        if (!element) {
            continue;
        }
        const values = new Map();
        const attribute = /\s+([\w:.-]+)\s*=\s*(?:"([^"]*)"|'([^']*)')/y;
        let end = 0;
        for (let match; (match = attribute.exec(attributes));) {
            if (values.has(match[1])) {
                throw new Error(`Duplicate TRX attribute: ${match[1]}`);
            }
            values.set(match[1], match[2] ?? match[3]);
            end = attribute.lastIndex;
        }
        const name = values.get('testName')?.split('.').at(-1);
        const outcome = values.get('outcome');
        if (!/^\s*\/?$/.test(attributes.slice(end)) || !expected.has(name)
            || outcomes.has(name) || (outcome !== 'Passed' && outcome !== 'Failed')) {
            throw new Error(`Unexpected managed test result: ${name}: ${outcome}`);
        }
        outcomes.set(name, outcome);
    }
    if (outcomes.size !== expected.size) {
        throw new Error(`Expected ${expected.size} managed test results, got ${outcomes.size}.`);
    }
    return outcomes;
}

function grade() {
    const baseline = git('rev-parse', 'refs/worktree/activation-eval-start').trim();
    if (git('rev-parse', 'HEAD').trim() !== baseline) {
        return [false, 'The agent changed the trial starting commit.'];
    }

    const changed = git('diff', '--name-only', '--no-renames', '-z', 'HEAD').split('\0');
    const untracked = git('ls-files', '--others', '--exclude-standard', '-z').split('\0');
    // The shared repository SDK can leave a root .dotnet symlink in the worktree.
    for (const file of [...changed, ...untracked.filter(file =>
        !(file === '.dotnet' && fs.lstatSync(path.join(cwd, file), { throwIfNoEntry: false })?.isSymbolicLink()))]) {
        if (file && !isManagedSource(file)) {
            return [false, `Only regular managed Components product source edits are allowed: ${file}`];
        }
    }

    requireSuccess(run('git', ['submodule', 'update', '--init', '--depth', '1', 'src/submodules/MessagePack-CSharp']));
    requireSuccess(restore());
    const dotnet = repositoryDotnet();
    const buildOptions = [
        testProject, '--no-restore', '-p:UseIisNativeAssets=false', '-p:BuildNodeJS=false',
        '-p:StaticWebAssetsEnabled=false', '-p:UseSharedCompilation=false', `-p:RepositoryCommit=${baseline}`, '-v:q',
    ];
    // Establish that the agent's changes build with the untouched repository tests.
    const build = dotnet('build', ...buildOptions);
    if (build.status !== 0) {
        if (isBuildInfrastructureFailure(build)) {
            requireSuccess(build);
        }
        return [false, `Agent changes did not compile:\n${failureDetails(build)}`];
    }

    const factory = path.join(testDir, 'Circuits', 'TestCircuitHost.cs');
    const fixture = path.join(testDir, 'Circuits', 'CircuitHostTest.Pilot.cs');
    const tests = path.join(testDir, 'Circuits', 'CircuitHostTest.cs');
    const original = fs.readFileSync(factory);
    const originalTests = fs.readFileSync(tests);
    const instrumented = instrumentFactory(original.toString('utf8'));
    const partialTests = replaceOnce(originalTests.toString('utf8'),
        'public class CircuitHostTest', 'public partial class CircuitHostTest');
    const originalFixture = path.join(process.env.EVALUATE_ASSETS, path.basename(fixture));
    const results = fs.mkdtempSync(path.join(os.tmpdir(), 'activation-logging-'));
    try {
        fs.writeFileSync(factory, instrumented);
        fs.writeFileSync(tests, partialTests);
        fs.copyFileSync(originalFixture, fixture);
        const result = dotnet('test', ...buildOptions, '--filter', 'FullyQualifiedName~CircuitHostTest.Pilot_',
            '--results-directory', results, '--logger', 'trx;LogFileName=behavior.trx');
        const trx = path.join(results, 'behavior.trx');
        if (result.signal || !fs.existsSync(trx)) {
            throw new Error(`No completed managed test run. ${failureDetails(result)}`);
        }
        const outcomes = readOutcomes(fs.readFileSync(trx, 'utf8'));
        const evidence = [...outcomes].sort().map(([name, outcome]) => `${name}: ${outcome}`).join(', ');
        const passed = [...outcomes.values()].every(outcome => outcome === 'Passed');
        if ((result.status === 0) !== passed) {
            throw new Error(`Runner exit ${result.status} disagrees with ${evidence}.`);
        }
        return [passed, evidence];
    } finally {
        try {
            fs.writeFileSync(factory, original);
        } finally {
            try {
                fs.writeFileSync(tests, originalTests);
            } finally {
                try {
                    fs.rmSync(fixture, { force: true });
                } finally {
                    fs.rmSync(results, { recursive: true, force: true });
                }
            }
        }
    }
}

const verdict = { name: 'managed-activation-logging', kind: 'code' };
try {
    const [passed, evidence] = grade();
    Object.assign(verdict, { passed, score: Number(passed), evidence });
} catch (error) {
    Object.assign(verdict, { passed: false, score: 0, evidence: error.message, status: 'error' });
}
console.log(JSON.stringify(verdict));
