'use strict';

const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { test } = require('node:test');
const { bootstrap, cleanup, cold, commandLines, layer, lookup } = require('./fixtures/grade.cjs');

const project = 'src/Components/Components/src/Microsoft.AspNetCore.Components.csproj';
const guide = 'src/Components/AGENTS.md';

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
    assert.ok(Object.values(lookup(commands, answer, [read, result])).every(Boolean));
    assert.equal(lookup(commands, answer, [read]).consultedComponentsGuide, false);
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
