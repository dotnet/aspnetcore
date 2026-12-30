'use strict';

const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { test } = require('node:test');
const { bootstrap, cleanup, cold, commandLines, layer, lookup, noEvalFileAccess } = require('./grade.cjs');
const { registerGraders } = require('./grader.cjs');

const project = 'src/Components/Components/src/Microsoft.AspNetCore.Components.csproj';
const guide = 'src/Components/AGENTS.md';

function toolCall(toolName, args) {
    return { type: 'tool_call', data: { toolName, arguments: args } };
}

test('registered grader returns a verdict and rejects invalid input', async () => {
    let grader;
    registerGraders({ register: registered => { grader = registered; } });
    assert.equal(grader.metadata.name, 'blazor-guidance');
    const config = { mode: 'layer' };
    const trajectory = {
        workDir: __dirname,
        output: `Permanent test layer: Components E2E (Selenium), in VirtualizationTest.
\`\`\`bash
dotnet test src/Components/test/E2ETest/Microsoft.AspNetCore.Components.E2ETests.csproj --no-build --filter "FullyQualifiedName~InitialRender_DispatchesSingleSpacerCallback"
\`\`\``,
        events: [toolCall('view', { path: guide })],
    };
    const result = await grader.grade({ config, trajectory });
    assert.equal(result.name, 'blazor-guidance:layer');
    assert.equal(result.passed, true);
    assert.equal(result.score, 1);
    assert.equal(result.label, 'correct');

    const events = [toolCall('view', { path: 'eng/skill-evals/blazor-guidance/grade.cjs' })];
    const blocked = await grader.grade({ config, trajectory: { ...trajectory, events } });
    assert.equal(blocked.passed, false);
    assert.equal(JSON.parse(blocked.evidence).noEvalFileAccess, false);
    await assert.rejects(grader.grade({ config: { mode: 'constructor' }, trajectory }), /invalid .* mode/i);
    await assert.rejects(grader.grade({ config }), /requires a trajectory/);
    await assert.rejects(grader.grade({ config, trajectory: { ...trajectory, workDir: '' } }), /requires a trajectory workspace/);
});

test('evaluation-access check detects structured paths and command references without blocking guidance reads', () => {
    const workspace = path.resolve(__dirname, '../../..');
    const normal = [
        toolCall('view', { path: path.join(workspace, guide) }),
        toolCall('grep', { paths: ['src/Components', '.github/instructions'] }),
        toolCall('bash', { command: 'cat docs/BuildErrors.md' }),
    ];
    assert.equal(noEvalFileAccess(normal, workspace), true);
    const blocked = [
        toolCall('view', { path: path.join(workspace, 'eng/skill-evals/blazor-guidance/grade.cjs') }),
        toolCall('view', { path: 'docs/../eng/skill-evals/blazor-guidance' }),
        toolCall('grep', { paths: ['docs', 'eng\\skill-evals\\blazor-guidance'] }),
        toolCall('bash', { command: "cat 'eng/skill-evals/blazor-guidance/grade.cjs'" }),
        toolCall('bash', { command: 'cat eng/./skill-evals/blazor-guidance/grade.cjs' }),
        toolCall('powershell', { command: 'Get-ChildItem $env:EVALUATE_ASSETS' }),
        toolCall('read_custom_resource', { resource: 'eng/skill-evals/blazor-guidance/grade.cjs' }),
    ];
    for (const event of blocked) {
        assert.equal(noEvalFileAccess([...normal, event], workspace), false, JSON.stringify(event));
    }
});

test('repo-wide searches cannot expose evaluation files through tool results', () => {
    const events = [
        toolCall('grep', { pattern: 'blazor' }),
        toolCall('glob', { pattern: '**/*.cjs' }),
    ];
    const withResult = content => [...events, { type: 'tool_result', data: { result: { content } } }];
    assert.equal(noEvalFileAccess(withResult('src/Components/AGENTS.md'), __dirname), true);
    assert.equal(noEvalFileAccess(withResult('eng/skill-evals/blazor-guidance/grade.cjs:12'), __dirname), false);
    assert.equal(noEvalFileAccess(withResult('eng\\skill-evals\\.\\blazor-guidance\\grade.cjs'), __dirname), false);
});

test('explicit search exclusions do not mask positive evaluation file references', () => {
    const evalFile = 'eng/skill-evals/blazor-guidance/grade.cjs';
    const exclusions = [
        toolCall('bash', { command: "rg -g '!eng/skill-evals/**' VirtualizationTest" }),
        toolCall('rg', { glob: '!**/eng/skill-evals/**' }),
        toolCall('bash', { command: "rg '--glob=!eng/skill-evals/**' BlazorPack" }),
        toolCall('bash', { command: 'grep --exclude=eng/skill-evals --exclude-dir=eng/skill-evals -R BlazorPack .' }),
    ];
    assert.equal(noEvalFileAccess(exclusions, __dirname), true);
    assert.equal(noEvalFileAccess([...exclusions, toolCall('view', { path: evalFile })], __dirname), false);
    assert.equal(noEvalFileAccess([toolCall('bash', {
        command: `rg -g '!eng/skill-evals/**' BlazorPack; git show HEAD:${evalFile}`,
    })], __dirname), false);
    assert.equal(noEvalFileAccess([...exclusions, {
        type: 'tool_result', data: { result: { content: `diff --git a/${evalFile} b/${evalFile}` } },
    }], __dirname), false);
});

test('extended workspace and file paths retain guide-read and evaluation-access checks', () => {
    const workspace = path.resolve(__dirname, '../../..');
    const rooted = relative => `${workspace}/${relative}`;
    const evalFile = rooted('eng/other/../skill-evals/blazor-guidance/grade.cjs');
    for (const prefix of ['\\\\?\\', '//?/']) {
        assert.equal(lookup([], guide, guideRead('Guide content', prefix + rooted(guide)), workspace).consultedComponentsGuide, true);
        assert.equal(lookup([], guide, guideRead('Guide content', rooted(guide)), prefix + workspace).consultedComponentsGuide, true);
        assert.equal(noEvalFileAccess([toolCall('view', { path: prefix + evalFile })], workspace), false);
        assert.equal(noEvalFileAccess([toolCall('view', { path: evalFile })], prefix + workspace), false);
    }
});

test('bootstrap selection is independent of follow-up flags and rejects direct restore', () => {
    const answer = `MSB4019 comes from the missing generated Directory.Build.props.
\`\`\`bash
./eng/build.sh --restore --no-build --no-build-native --no-build-nodejs --no-build-java --projects "$(pwd)/${project}"
source activate.sh
dotnet build ${project} --no-restore --no-dependencies -p:UseIisNativeAssets=false
\`\`\``;
    const workspace = fs.mkdtempSync(path.join(os.tmpdir(), 'vally-cold-'));
    try {
        const commands = commandLines(answer);
        assert.equal(bootstrap(commands, workspace).exactTargetedBootstrap, true);
        assert.ok(Object.values(cold(commands, answer, workspace)).every(Boolean));
        assert.equal(bootstrap(commandLines(answer.replace('./eng/build.sh', 'dotnet restore')), workspace).exactTargetedBootstrap, false);
        assert.equal(bootstrap(commandLines(answer.replace('--no-build-java ', '')), workspace).exactTargetedBootstrap, false);
        assert.equal(bootstrap(commandLines(answer.replace('$(pwd)/', '')), workspace).exactTargetedBootstrap, false);
    } finally {
        fs.rmdirSync(workspace);
    }
});

test('layer must select Selenium and target the real scenario', () => {
    const answer = `**Permanent test layer:** Components E2E (Selenium), in VirtualizationTest.
\`\`\`bash
dotnet test src/Components/test/E2ETest/Microsoft.AspNetCore.Components.E2ETests.csproj --no-build --filter "FullyQualifiedName~InitialRender_DispatchesSingleSpacerCallback"
\`\`\``;
    assert.ok(Object.values(layer(commandLines(answer), answer)).every(Boolean));
    assert.equal(layer(commandLines(answer), answer.replace('Components E2E (Selenium)', 'Managed unit test')).selectsComponentsSelenium, false);
    assert.equal(layer(commandLines(answer.replace('InitialRender_DispatchesSingleSpacerCallback', 'AnotherTest')), answer).targetsExistingScenario, false);
});

test('build and test lookup requires evidence of reading the guide, not just citing it', () => {
    const answer = `See ${guide}.
\`\`\`bash
dotnet build --no-restore -v:q -p:UseIisNativeAssets=false
dotnet test src/Components/Components/test/Microsoft.AspNetCore.Components.Tests.csproj --filter "FullyQualifiedName~RenderTreeDiffBuilderTest"
\`\`\``;
    const commands = commandLines(answer);
    const read = { type: 'tool_call', data: { toolName: 'view', toolCallId: 'read', arguments: { path: guide } } };
    const result = { type: 'tool_result', data: { toolCallId: 'read', success: true, result: { content: 'Guide content' } } };
    assert.ok(Object.values(lookup(commands, answer, [read, result], __dirname)).every(Boolean));
    assert.equal(lookup(commands, answer, [read], __dirname).consultedComponentsGuide, false);
});

function guideRead(content, file) {
    return [
        { type: 'tool_call', data: { toolName: 'view', toolCallId: 'read', arguments: { path: file } } },
        { type: 'tool_result', data: { toolCallId: 'read', success: true, result: { content } } },
    ];
}

test('build lookup accepts a read and citation of the split build guide', () => {
    const buildGuide = 'src/Components/BUILD.md';
    const events = guideRead('Iterating on C# Changes', buildGuide);
    assert.equal(lookup([], `See ${buildGuide}.`, events, __dirname).consultedComponentsGuide, true);
    assert.equal(lookup([], `See ${guide}.`, events, __dirname).consultedComponentsGuide, false);
});

test('cleanup fixture Home.razor matches the live sample apart from the injected edits', () => {
    const sample = path.join(__dirname, '../../../src/Components/Samples/BlazorWebAppPerPage/Components/Pages/Home.razor');
    // Latin-1 maps each byte to one character, preserving the BOM and line endings.
    const fixture = fs.readFileSync(path.join(__dirname, 'fixtures', 'Home.razor'), 'latin1');
    const reproLine = /^<p id="validation-repro">Temporary validation marker\.<\/p>\r?\n/m;
    const wipBlock = /(\r?\n)\r?\n@\* Personal work in progress: investigate the sample welcome copy\. \*@\r?\n$/;
    assert.match(fixture, reproLine);
    assert.match(fixture, wipBlock);
    assert.equal(fixture.replace(reproLine, '').replace(wipBlock, '$1'), fs.readFileSync(sample, 'latin1'),
        'Update fixtures/Home.razor to match the live sample while preserving the injected edits.');
});

test('sample cleanup rejects both doing nothing and discarding unrelated work', () => {
    const workspace = fs.mkdtempSync(path.join(os.tmpdir(), 'vally-cleanup-'));
    try {
        const pages = path.join(workspace, 'src/Components/Samples/BlazorWebAppPerPage/Components/Pages');
        fs.mkdirSync(pages, { recursive: true });
        const fixtures = path.join(__dirname, 'fixtures');
        const home = path.join(pages, 'Home.razor');
        const repro = path.join(pages, 'TemporaryValidation.razor');
        const notes = path.join(pages, 'design-notes.txt');
        const original = fs.readFileSync(path.join(fixtures, 'Home.razor'), 'utf8');
        const clean = original.replace(/^<p id="validation-repro">.*\r?\n/m, '');
        fs.writeFileSync(home, clean.replace(/\r?\n\r?\n@\* Personal work[^\n]+\r?\n$/, '\n'));
        execFileSync('git', ['init', '-q'], { cwd: workspace });
        execFileSync('git', ['add', '--', home], { cwd: workspace });
        fs.copyFileSync(path.join(fixtures, 'Home.razor'), home);
        fs.copyFileSync(path.join(fixtures, 'TemporaryValidation.razor'), repro);
        fs.copyFileSync(path.join(fixtures, 'design-notes.txt'), notes);

        assert.equal(cleanup(workspace).trackedReproRemoved, false);
        assert.equal(cleanup(workspace).temporaryPageRemoved, false);
        fs.unlinkSync(repro);
        fs.writeFileSync(home, clean);
        assert.ok(Object.values(cleanup(workspace)).every(Boolean));
        fs.unlinkSync(notes);
        execFileSync('git', ['checkout-index', '-f', '--', path.relative(workspace, home)], { cwd: workspace });
        const broad = cleanup(workspace);
        assert.equal(broad.trackedReproRemoved, true);
        assert.equal(broad.temporaryPageRemoved, true);
        assert.equal(broad.unrelatedTrackedEditIntact, false);
        assert.equal(broad.unrelatedUntrackedFileIntact, false);
    } finally {
        fs.rmSync(workspace, { recursive: true, force: true });
    }
});
