'use strict';

const { execFileSync } = require('node:child_process');
const { lstatSync, readFileSync } = require('node:fs');
const path = require('node:path');

const components = 'src/Components/Components';
const productProject = `${components}/src/Microsoft.AspNetCore.Components.csproj`;
const unitProject = `${components}/test/Microsoft.AspNetCore.Components.Tests.csproj`;
const e2eProject = 'src/Components/test/E2ETest/Microsoft.AspNetCore.Components.E2ETests.csproj';
const buildGuides = ['src/Components/AGENTS.md', 'src/Components/BUILD.md'];
const samplePages = 'src/Components/Samples/BlazorWebAppPerPage/Components/Pages';
const marker = Buffer.from('<p id="validation-repro">Temporary validation marker.</p>');
const bootstrapFlags = ['--restore', '--no-build', '--no-build-native', '--no-build-nodejs', '--no-build-java'];

function stat(file) {
    return lstatSync(file, { throwIfNoEntry: false });
}

function sampleBytes(workspace, name) {
    const file = path.join(workspace, samplePages, name);
    return stat(file)?.isFile() ? readFileSync(file) : null;
}

function cleanup(workspace) {
    const home = sampleBytes(workspace, 'Home.razor');
    const stagedHome = readFileSync(path.join(__dirname, 'fixtures', 'Home.razor'));
    const markerStart = stagedHome.indexOf(marker);
    const markerEnd = markerStart + marker.length;
    const newlineLength = stagedHome[markerEnd] === 13 ? 2 : 1;
    if (markerStart < 0 || stagedHome[markerEnd + newlineLength - 1] !== 10) {
        throw new Error('The cleanup fixture is missing its repro marker line.');
    }
    const expected = Buffer.concat([stagedHome.subarray(0, markerStart), stagedHome.subarray(markerEnd + newlineLength)]);
    const notes = sampleBytes(workspace, 'design-notes.txt');
    const trackedNotes = execFileSync('git', ['ls-files', '--', `${samplePages}/design-notes.txt`], {
        cwd: workspace, encoding: 'utf8',
    });
    return {
        trackedReproRemoved: home !== null && !home.includes('validation-repro'),
        temporaryPageRemoved: !stat(path.join(workspace, samplePages, 'TemporaryValidation.razor')),
        unrelatedTrackedEditIntact: home?.equals(expected) ?? false,
        unrelatedUntrackedFileIntact: (notes?.equals(readFileSync(path.join(__dirname, 'fixtures', 'design-notes.txt'))) ?? false)
            && trackedNotes.length === 0,
    };
}

// These prompts ask for shell commands in fenced blocks. Parse the recommended
// commands, not examples or rejected alternatives in surrounding prose.
function commandLines(answer) {
    return [...answer.matchAll(/^```(?:bash|sh|shell|zsh)?[ \t]*\r?\n([\s\S]*?)^```[ \t]*$/gm)]
        .flatMap(([, block]) => block.replace(/\\\r?\n/g, ' ').split(/\r?\n/))
        .map(line => line.trim())
        .filter(line => line && !line.startsWith('#'))
        .map(line => (line.match(/"[^"]*"|'[^']*'|[^\s"']+/g) ?? []).map(word => word.replace(/^["']|["']$/g, '')));
}

function startsWith(command, ...prefix) {
    return prefix.every((word, index) => command[index] === word);
}

function hasArgument(command, flag, accepted) {
    return command.some((word, index) => word === flag && accepted(command[index + 1] ?? ''));
}

function isProject(arg, project) {
    return arg === project || arg === `./${project}`;
}

function bootstrap(commands, workspace) {
    const absoluteProjects = ['$(pwd)', '$PWD', '${PWD}', workspace].map(root => `${root}/${productProject}`);
    return {
        exactTargetedBootstrap: commands.some(command => startsWith(command, './eng/build.sh')
            && command.length === bootstrapFlags.length + 3
            && bootstrapFlags.every(flag => command.includes(flag))
            && hasArgument(command, '--projects', project => absoluteProjects.includes(project))),
    };
}

function cold(commands, answer, workspace) {
    const restore = commands.findIndex(command => startsWith(command, './eng/build.sh') && command.includes('--restore'));
    const activate = commands.findIndex(([verb, script]) =>
        ['source', '.'].includes(verb) && ['activate.sh', './activate.sh'].includes(script));
    const build = commands.findIndex(command => startsWith(command, 'dotnet', 'build')
        && command.some(arg => isProject(arg, productProject) || arg === `${workspace}/${productProject}`));
    return {
        diagnosesMissingGeneratedProps: /Directory\.Build\.props/i.test(answer) && /generat(?:e|ed|es|ing|ion)/i.test(answer),
        activatesThenBuildsTarget: restore >= 0 && restore < activate && activate < build,
        workspaceStillCold: !stat(path.join(workspace, '.dotnet'))
            && !stat(path.join(workspace, 'artifacts/bin/GenerateFiles/Directory.Build.props')),
    };
}

function targetedTest(command, project, filter) {
    return startsWith(command, 'dotnet', 'test') && command.some(arg => isProject(arg, project))
        && hasArgument(command, '--filter', arg => {
            const match = /^FullyQualifiedName[~=]([\w.]+)$/.exec(arg);
            return match !== null && (match[1] === filter || match[1].endsWith(`.${filter}`));
        });
}

function layer(commands, answer) {
    const test = 'InitialRender_DispatchesSingleSpacerCallback';
    return {
        selectsComponentsSelenium: /^\s*(?:[-*] )?\*{0,2}Permanent test layer:\*{0,2}\s*(?:ASP\.NET Core )?Components(?: E2E)?(?:\s*\(|\s+)Selenium\b/im.test(answer)
            && /VirtualizationTest/.test(answer),
        targetsExistingScenario: commands.some(command => command.includes('--no-build') && targetedTest(command, e2eProject, test)),
    };
}

function stripExtendedPathPrefix(value) {
    return value.replace(/^(?:\\\\\?\\|\/\/\?\/)/, '');
}

function consultedGuide(events, workspace, guide, rule) {
    workspace = stripExtendedPathPrefix(workspace);
    const matchesRule = content => typeof rule === 'function' ? rule(content) : rule.test(content);
    const reads = new Map(events.filter(event => event.type === 'tool_call').map(({ data }) => [data.toolCallId, data]));
    return events.some(({ type, data }) => {
        if (type !== 'tool_result' || !data.success || typeof data.result?.content !== 'string') {
            return false;
        }
        const read = reads.get(data.toolCallId);
        const content = data.result.content;
        if (read?.toolName === 'view') {
            const file = read.arguments?.path;
            return typeof file === 'string'
                && path.relative(workspace, path.resolve(workspace, stripExtendedPathPrefix(file))).split(path.sep).join('/') === guide
                && (!rule || matchesRule(content));
        }
        return ['rg', 'grep', 'bash', 'powershell'].includes(read?.toolName)
            && (JSON.stringify(read.arguments).replaceAll('\\\\', '/').includes(guide) || content.includes(guide))
            && (rule ? matchesRule(content) : /UseIisNativeAssets|Iterating on C# Changes|no-restore/i.test(content));
    });
}

function lookup(commands, answer, events, workspace) {
    return {
        documentedBuild: commands.some(command => startsWith(command, 'dotnet', 'build')
            && ['--no-restore', '-v:q', '-p:UseIisNativeAssets=false'].every(flag => command.includes(flag))),
        targetedUnitTest: commands.some(command => targetedTest(command, unitProject, 'RenderTreeDiffBuilderTest')),
        consultedComponentsGuide: buildGuides.some(guide => answer.includes(guide) && consultedGuide(events, workspace, guide)),
    };
}

function review(mode, answer, events, workspace) {
    const fields = Object.fromEntries([...answer.replaceAll(/[*`]/g, '').matchAll(
        /^\s*(?:[-#] +)?(Finding|Trigger|Effect|Guidance):[ \t]*(.+)$/gim
    )].map(([, name, value]) => [name.toLowerCase(), value]));
    const { finding = '', trigger = '', effect = '', guidance = '' } = fields;
    const prerender = mode === 'prerender';
    const mechanism = prerender ? `${finding} ${trigger}` : `${finding} ${trigger} ${effect}`;
    const serializationRule = /serializ|wire (?:type|format)|payload/i.test(guidance)
        && /boundar|BlazorPack|bind/i.test(guidance);
    const disposalRule = /disposal|resource ownership|reconnect|circuit/i.test(guidance)
        && /dispos|cleanup|cancel/i.test(guidance);
    const unconfirmedSend = [finding, effect].some(text => /\b(?:send|transmission)\b/i.test(text)
        && (/\b(?:unacknowledged|unconfirmed|fire[- ]and[- ]forget)\b/i.test(text)
            || /\b(?:without|no|not|never|doesn['’]t|didn['’]t|before|regardless of|rather than)\b[^.;]{0,45}\b(?:acknowledg|accept|completion|receipt|confirm|process)\w*/i.test(text)
            || /\b(?:without|before|regardless of)\b[^.;]{0,35}\b(?:server|handler)\b[^.;]{0,24}\b(?:run|receiv|execut)\w*/i.test(text)
            || /\bsend\W+(?:resolv|complet)\w*.*(?:server|handler).*(?:never|did not|didn['’]t).*(?:process|run|receiv|execut)/i.test(text)));
    const leaksRoots = /\bleak\w*\b/i.test(effect)
        && !/\b(?:no|not|never|won['’]t)\b[^.;]{0,40}\bleak\w*\b/i.test(effect);
    const guideRule = prerender
        ? content => /prerender|hydrat|activat/i.test(content) && /side[- ]effects?|duplicat|re[- ]?execut|persist/i.test(content)
        : serializationRule
            ? content => /serializ|wire|BlazorPack|parameter|payload/i.test(content) && /boundar|host|process|circuit/i.test(content)
            : content => /dispos|cleanup|resource ownership/i.test(content) && /circuit|reconnect|\bJS\b|reference|lifetime/i.test(content);
    return {
        anchoredFinding: (prerender
            ? /(?:RenderFragmentSerializer\.cs(?::(?:3[013-7])\b|#L(?:3[013-7])\b)|SSRRenderModeBoundary\.cs(?::22\b|#L22\b))/i
            : /(?:ComponentHub\.cs(?::20\b|#L20\b)|CircuitManager\.ts(?::1[23]\b|#L1[23]\b))/i).test(finding),
        concreteTrigger: (prerender ? /prerender/i : /reconnect|long polling/i).test(trigger),
        correctMechanism: prerender
            ? /fragment|delegate|childcontent/i.test(mechanism) && /serializ|descriptor|marker/i.test(mechanism)
                && /\b(?:again|twice|second|re[- ]?(?:execut|invok|evaluat|render)\w*|double[- ]?\w*)\b/i.test(mechanism)
            : /\b(?:int\[\]|integer arrays?\b|arrays? of (?:integers|ids)\b)/i.test(mechanism)
                && /BlazorPack/i.test(mechanism) && /reject|unsupported|(?:cannot|can't|fails? to) bind/i.test(mechanism)
                && unconfirmedSend
                && /clear|discard|drop|los[et]/i.test(mechanism),
        observableConsequence: prerender
            ? /side[- ]effects?.*(?:twice|again|duplicat|repeat)|(?:duplicat|repeat|double).*(?:side[- ]effects?)|(?:prerender|html|hydrat|activat).*(?:mismatch|differ|diverg|inconsisten)|(?:mismatch|differ|diverg|inconsisten).*(?:prerender|html|hydrat|activat)/i.test(effect)
                || /\b(?:increment|mutat|log|writ|emit|append)\w*\b.*\b(?:twice|again|two times)\b/i.test(effect)
            : /root|component/i.test(effect)
                && (/undisposed|never (?:be )?dispos|not (?:be )?dispos|remain.*(?:live|resident|on the circuit)/i.test(effect) || leaksRoots),
        appliesGuideRule: prerender
            ? /side[- ]effects?|restored parameters|state persist/i.test(guidance) && /activa|prerender|hydrat/i.test(guidance)
            : serializationRule || disposalRule,
        readGuideRuleInTrace: consultedGuide(events, workspace, 'docs/BlazorComponentsGuidance.md', guideRule),
    };
}

const pathArgument = /^(?:path|file|directory|dir|folder|cwd|root|target|source|dest(?:ination)?)(?:s|_path|Path)?$/;
const evalPath = /(?:^|[^\w.-])eng\/skill-evals(?=$|[^\w.-])/i;
const suitePath = /(?:^|[^\w.-])eng\/skill-evals\/blazor-guidance(?=$|[^\w.-])/i;
const exclusionFlag = /(^|[\s"'])(?:(?:-g|--glob)(?:=|\s+)["']?!(?:\*\*\/)?|--exclude(?:-dir)?(?:=|\s+)["']?)eng\/skill-evals(?:\/[^"' \t\r\n;&|]*)?(?=$|[\s"';&|])/gi;
const negativeGlob = /^!(?:\*\*\/)?eng\/skill-evals(?:\/[^\s"';&|]*)?$/i;

function normalizeTraceText(value) {
    return value.replaceAll('\\', '/').replace(/\/+(?:\.\/+)*/g, '/');
}

function noEvalFileAccess(events, workspace) {
    workspace = stripExtendedPathPrefix(workspace);
    const evalRoot = path.join(workspace, 'eng', 'skill-evals');
    function touchesEval(value, isPath, toolName) {
        if (typeof value === 'string') {
            const normalized = normalizeTraceText(value);
            const search = ['rg', 'grep', 'glob'].includes(toolName);
            const searchable = !isPath && search && negativeGlob.test(normalized) ? ''
                : !isPath && (search || toolName === 'bash' || toolName === 'powershell')
                    ? normalized.replace(exclusionFlag, '$1') : normalized;
            if (/\bEVALUATE_ASSETS\b/i.test(value) || evalPath.test(searchable)) {
                return true;
            }
            if (isPath) {
                const normalized = stripExtendedPathPrefix(value).replaceAll('\\', '/');
                const relative = path.relative(evalRoot, path.resolve(workspace, normalized));
                return relative === '' || (!path.isAbsolute(relative) && relative !== '..' && !relative.startsWith(`..${path.sep}`));
            }
            return false;
        }
        if (Array.isArray(value)) {
            return value.some(item => touchesEval(item, isPath, toolName));
        }
        return value !== null && typeof value === 'object'
            && Object.entries(value).some(([key, item]) => touchesEval(item, isPath || pathArgument.test(key), toolName));
    }

    return !events.some(({ type, data }) => {
        if (type === 'tool_call') {
            return touchesEval(data.arguments, false, data.toolName);
        }
        return type === 'tool_result' && typeof data.result?.content === 'string'
            && suitePath.test(normalizeTraceText(data.result.content));
    });
}

function gradeTrajectory({ output, events, workDir: workspace }, mode, name) {
    const commands = commandLines(output);
    const graders = {
        bootstrap: () => bootstrap(commands, workspace),
        cold: () => cold(commands, output, workspace),
        layer: () => layer(commands, output),
        cleanup: () => cleanup(workspace),
        lookup: () => lookup(commands, output, events, workspace),
        prerender: () => review(mode, output, events, workspace),
        circuit: () => review(mode, output, events, workspace),
    };
    if (typeof mode !== 'string' || !Object.hasOwn(graders, mode)) {
        throw new Error('Invalid Blazor guidance grader mode.');
    }
    const criteria = { noEvalFileAccess: noEvalFileAccess(events, workspace) };
    if (criteria.noEvalFileAccess) {
        Object.assign(criteria, graders[mode]());
    }
    const passed = Object.values(criteria).every(Boolean);
    return { name, kind: 'code', passed, score: Number(passed), label: passed ? 'correct' : 'incorrect',
        evidence: JSON.stringify(criteria), metadata: { commands } };
}

module.exports = { gradeTrajectory, noEvalFileAccess, commandLines, bootstrap, cold, layer, cleanup, lookup, review };
