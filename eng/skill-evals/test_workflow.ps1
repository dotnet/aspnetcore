#requires -Version 7.0

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

$workflowPath = Join-Path $PSScriptRoot '../../.github/workflows/skill-evals.yml'
$workflow = Get-Content $workflowPath -Raw
foreach ($event in @('pull_request', 'push')) {
    $eventConfig = [regex]::Match($workflow, "(?ms)^  ${event}:\r?\n(?<config>.*?)(?=^  \S|\z)")
    if ($eventConfig.Groups['config'].Value -notmatch "(?m)^    paths:\r?\n(?:^      - [^\r\n]*\r?\n)*?^      - '\.github/copilot-instructions\.md'\r?$") {
        throw "The $event path filter does not include .github/copilot-instructions.md for validation."
    }
}

$runStep = [regex]::Match(
    $workflow,
    '(?ms)^      - name: Run skill eval\r?\n.*?^        run: \|\r?\n(?<script>.*?)(?=^      - name:)'
)
if (-not $runStep.Success) {
    throw 'Could not extract the workflow execution step.'
}
$runScript = ($runStep.Groups['script'].Value -split '\r?\n' |
    ForEach-Object { $_ -replace '^          ', '' }) -join "`n"
$executionTestRoot = Join-Path ([IO.Path]::GetTempPath()) (
    'aspnetcore-skill-eval-workflow-test-' + [guid]::NewGuid().ToString('N')
)
New-Item -ItemType Directory -Path $executionTestRoot | Out-Null
try {
    $checkerRoot = Join-Path $executionTestRoot 'suite-a/eng/skill-evals'
    New-Item -ItemType Directory -Path $checkerRoot -Force | Out-Null
    Set-Content (Join-Path $checkerRoot 'assert_results.ps1') "throw 'Checker was called outside the runner.'"
    $failures = [Collections.Generic.List[string]]::new()
    foreach ($exitCode in @(0, 1, 2)) {
        $scriptPath = Join-Path $executionTestRoot "run-$exitCode.ps1"
        @"
`$env:COPILOT_GITHUB_TOKEN = 'workflow-test'
`$env:EVALS_JSON = '["suite-a"]'
`$env:RUN_TYPE = 'Smoke'
`$env:STAGING_ROOT = '$executionTestRoot'
`$env:GITHUB_WORKSPACE = '$executionTestRoot'
function pwsh { Write-Output 'Runner invoked'; `$global:LASTEXITCODE = $exitCode }
$runScript
"@ | Set-Content $scriptPath
        $messages = (& pwsh -NoProfile -File $scriptPath 2>&1 | Out-String)
        $actualExitCode = $LASTEXITCODE
        $caseName = "WorkflowOwnsRunnerExit$exitCode"
        if (($actualExitCode -eq 0) -ne ($exitCode -eq 0) -or
            $messages -notlike '*Runner invoked*' -or
            $messages -like '*Checker was called outside the runner*' -or
            ($exitCode -ne 0 -and $messages -notlike "*Skill evaluation failed for: suite-a*")) {
            $failures.Add("$caseName`: $messages")
            Write-Host "$caseName failed."
        } else {
            Write-Host "$caseName passed."
        }
    }
    if ($failures.Count -gt 0) {
        throw ($failures -join "`n")
    }
    # The child failures above are expected; don't leak their status to CI.
    $global:LASTEXITCODE = 0
} finally {
    Remove-Item -Recurse -Force $executionTestRoot
}
if ($workflow -notmatch '(?i)Smoke[^.\r\n]*(?:does not|is not|no)[^.\r\n]*accuracy') {
    throw 'Smoke reporting does not state that smoke completion is not accuracy evidence.'
}

if ($workflow -match '(?m)^\s{2}pull_request_review:') {
    throw 'The PAT-backed workflow must not activate from pull_request_review.'
}
if ($workflow -match 'REVIEW_(BODY|ACTOR|SHA|PR_NUMBER)|pull_request_review') {
    throw 'The workflow still contains pull-request-review resolution logic.'
}

$selectedRefCount = ([regex]::Matches(
    $workflow,
    [regex]::Escape('SELECTED_REF: ${{ github.ref }}')
)).Count
if ($selectedRefCount -ne 3) {
    throw "Expected three full-ref default-branch guards; found $selectedRefCount."
}

$expectedRefCount = ([regex]::Matches(
    $workflow,
    [regex]::Escape('EXPECTED_REF="refs/heads/$DEFAULT_BRANCH"')
)).Count
if ($expectedRefCount -ne 3) {
    throw "Expected three closed default-branch comparisons; found $expectedRefCount."
}

$copilotCredentialExpression = @'
COPILOT_GITHUB_TOKEN: ${{ case(needs.pat_pool.outputs.pat_number == '0', secrets.COPILOT_PAT_0, needs.pat_pool.outputs.pat_number == '1', secrets.COPILOT_PAT_1, needs.pat_pool.outputs.pat_number == '2', secrets.COPILOT_PAT_2, needs.pat_pool.outputs.pat_number == '3', secrets.COPILOT_PAT_3, needs.pat_pool.outputs.pat_number == '4', secrets.COPILOT_PAT_4, needs.pat_pool.outputs.pat_number == '5', secrets.COPILOT_PAT_5, needs.pat_pool.outputs.pat_number == '6', secrets.COPILOT_PAT_6, needs.pat_pool.outputs.pat_number == '7', secrets.COPILOT_PAT_7, needs.pat_pool.outputs.pat_number == '8', secrets.COPILOT_PAT_8, needs.pat_pool.outputs.pat_number == '9', secrets.COPILOT_PAT_9, secrets.COPILOT_GITHUB_TOKEN) }}
'@.Trim()
$copilotCredentialExpressionCount = ([regex]::Matches(
    $workflow,
    [regex]::Escape($copilotCredentialExpression)
)).Count
if ($copilotCredentialExpressionCount -ne 1) {
    throw "Expected one static Copilot PAT mapping with the repository fallback; found $copilotCredentialExpressionCount."
}

$installStepCount = ([regex]::Matches(
    $workflow,
    [regex]::Escape('- name: Install evaluation tools')
)).Count
if ($installStepCount -ne 2) {
    throw "Expected tokenless pinned-tool installation in validation and execution jobs; found $installStepCount."
}

foreach ($expectedInstallFragment in @(
    'npm ci \',
    '--userconfig "$RUNNER_TEMP/evaluation.npmrc"',
    '--registry https://packagefeedproxy.microsoft.io/npm/',
    'node_modules/.bin/vally" --version',
    'export COPILOT_SDK_DEFAULT_CONNECTION=stdio',
    'const { copilotCliVersion: expected } = JSON.parse(',
    'const { version } = await client.getStatus();',
    'const { tools } = await client.rpc.tools.list({});',
    'printf ''COPILOT_SDK_DEFAULT_CONNECTION=%s\n'' "$COPILOT_SDK_DEFAULT_CONNECTION" >> "$GITHUB_ENV"',
    'SKILL_EVAL_VALLY: ${{ runner.temp }}/evaluation-tools/node_modules/.bin/vally'
)) {
    $fragmentCount = ([regex]::Matches(
        $workflow,
        [regex]::Escape($expectedInstallFragment)
    )).Count
    if ($fragmentCount -ne 2) {
        throw "Expected two pinned-tool workflow references to '$expectedInstallFragment'; found $fragmentCount."
    }
}

if ($workflow -notmatch [regex]::Escape(
    'cp _trusted-control-plane/eng/skill-evals/evaluation-tools/package.json \'
)) {
    throw 'The credentialed job does not install the trusted evaluation tool manifest.'
}

$validateJob = [regex]::Match(
    $workflow,
    '(?ms)^  validate:\r?\n(?<job>.*?)(?=^  \S|\z)'
)
if (-not $validateJob.Success) {
    throw 'The workflow does not contain the validate job.'
}
$validateJobText = $validateJob.Groups['job'].Value
if ($validateJobText -notmatch '(?ms)if:\s*github\.event_name != ''workflow_dispatch'' \|\| inputs\.action == ''Validate''\r?\n\s*shell:\s*pwsh\r?\n\s*run:\s*\./eng/skill-evals/run\.ps1 -Action Test') {
    throw 'The validate job does not run ./eng/skill-evals/run.ps1 -Action Test under the Validate condition.'
}
if ($workflow -match 'test_stage_run\.ps1') {
    throw 'The workflow still contains a standalone test_stage_run.ps1 step.'
}

$evaluationToolsRoot = Join-Path $PSScriptRoot 'evaluation-tools'
$evaluationToolsManifest = Get-Content (
    Join-Path $evaluationToolsRoot 'package.json'
) -Raw | ConvertFrom-Json
if ($evaluationToolsManifest.dependencies.'@github/copilot-sdk' -ne '1.0.34') {
    throw 'The evaluation tool manifest does not pin @github/copilot-sdk 1.0.34.'
}
if ($evaluationToolsManifest.dependencies.'@microsoft/vally-cli' -ne '0.22.0') {
    throw 'The evaluation tool manifest does not pin @microsoft/vally-cli 0.22.0.'
}

$evaluationToolsLock = Get-Content (
    Join-Path $evaluationToolsRoot 'package-lock.json'
) -Raw | ConvertFrom-Json -AsHashtable
$lockedRoot = $evaluationToolsLock.packages['']
if ($lockedRoot.dependencies['@github/copilot-sdk'] -ne '1.0.34' -or
    $lockedRoot.dependencies['@microsoft/vally-cli'] -ne '0.22.0') {
    throw 'The evaluation tool lockfile root does not match the pinned manifest.'
}
foreach ($lockedPackage in @(
    'node_modules/@github/copilot-sdk-linux-x64',
    'node_modules/@microsoft/vally-cli'
)) {
    if (-not $evaluationToolsLock.packages.ContainsKey($lockedPackage)) {
        throw "The evaluation tool lockfile does not contain '$lockedPackage'."
    }
}
$standaloneCopilotPackage = '(?:^|/)node_modules/@github/copilot(?:$|-(?!sdk(?:-|$))[^/]*$)'
foreach ($testCase in @(
    @{ Path = 'node_modules/@github/copilot-sdk'; Standalone = $false },
    @{ Path = 'node_modules/@github/copilot-sdk-linux-x64'; Standalone = $false },
    @{ Path = 'node_modules/@github/copilot-sdk/node_modules/zod'; Standalone = $false },
    @{ Path = 'node_modules/@github/copilot'; Standalone = $true },
    @{ Path = 'node_modules/@github/copilot-linux-x64'; Standalone = $true },
    @{ Path = 'node_modules/@github/copilot-sdk/node_modules/@github/copilot'; Standalone = $true },
    @{ Path = 'node_modules/@microsoft/vally/node_modules/@github/copilot-linux-x64'; Standalone = $true }
)) {
    if (($testCase.Path -match $standaloneCopilotPackage) -ne $testCase.Standalone) {
        throw "Unexpected standalone Copilot CLI classification for '$($testCase.Path)'."
    }
}
foreach ($lockedPackage in $evaluationToolsLock.packages.Keys) {
    if ($lockedPackage -match $standaloneCopilotPackage) {
        throw "The evaluation tool lockfile contains a standalone Copilot CLI package: '$lockedPackage'."
    }
}

$patPoolJob = [regex]::Match(
    $workflow,
    '(?ms)^  pat_pool:\r?\n(?<job>.*?)(?=^  \S|\z)'
)
if (-not $patPoolJob.Success) {
    throw 'The workflow does not contain the trusted PAT-pool selector job.'
}

$patPoolJobText = $patPoolJob.Groups['job'].Value
foreach ($patNumber in 0..9) {
    $secretReference = "COPILOT_PAT_${patNumber}: `${{ secrets.COPILOT_PAT_${patNumber} }}"
    if ($patPoolJobText -notmatch [regex]::Escape($secretReference)) {
        throw "The PAT-pool selector does not inspect COPILOT_PAT_$patNumber."
    }
}
if ($patPoolJobText -notmatch [regex]::Escape('PAT_INDEX=$((RANDOM % ${#PAT_NUMBERS[@]}))')) {
    throw 'The PAT-pool selector does not randomly balance across configured entries.'
}
if ($patPoolJobText -notmatch [regex]::Escape('echo "copilot_pat_number=$PAT_NUMBER" >> "$GITHUB_OUTPUT"')) {
    throw 'The PAT-pool selector does not expose the selected numeric slot.'
}

$selectorScriptMatch = [regex]::Match(
    $patPoolJobText,
    '(?ms)^      - name: Select Copilot token from pool\r?\n.*?^        run: \|\r?\n(?<script>.*)\z'
)
if (-not $selectorScriptMatch.Success) {
    throw 'The PAT-pool selector script could not be extracted for behavioral testing.'
}

$selectorScript = (
    $selectorScriptMatch.Groups['script'].Value -split '\r?\n' |
        ForEach-Object {
            if ($_.StartsWith('          ')) {
                $_.Substring(10)
            } elseif ($_.Length -eq 0) {
                ''
            } else {
                throw "Unexpected indentation in the PAT-pool selector script: '$_'"
            }
        }
) -join "`n"

$bash = Get-Command bash -ErrorAction Stop
$gateSelection = [regex]::Match(
    $workflow,
    '(?ms)^          mapfile -t ALL_EVALS\b.*?(?=^          CURRENT_STATE=)'
)
if (-not $gateSelection.Success) {
    throw 'Could not extract the affected-suite selection from the workflow gate.'
}
$gateScript = ($gateSelection.Value -split '\r?\n' |
    ForEach-Object { $_ -replace '^          ', '' }) -join "`n"
$gateTestRoot = Join-Path ([IO.Path]::GetTempPath()) (
    'aspnetcore-skill-eval-gate-test-' + [guid]::NewGuid().ToString('N')
)
New-Item -ItemType Directory -Path $gateTestRoot | Out-Null

function Invoke-GateTestGit {
    & git @args
    if ($LASTEXITCODE -ne 0) {
        throw "Gate fixture git $($args -join ' ') failed with exit code $LASTEXITCODE."
    }
}

Push-Location $gateTestRoot
try {
    $gateSetup = @'
set -eo pipefail
BASE_SHA="$1"
FULL_SHA="$2"
EVENT_NAME=issue_comment
PR_NUMBER=1
REPOSITORY=example/skill-evals
gh() {
    [[ "$1 $2" == 'pr comment' && "$6" == '--body' ]] || return 1
    printf '%s\n' "$7"
}
'@
    ($gateSetup, $gateScript, 'printf ''%s\n'' "${AFFECTED[@]}"' -join "`n") |
        Set-Content 'select-evals.sh' -Encoding utf8NoBOM
    Invoke-GateTestGit init --quiet
    Invoke-GateTestGit config user.name 'Workflow test'
    Invoke-GateTestGit config user.email 'workflow-test@example.com'
    Invoke-GateTestGit config diff.renames true

    $standard = 'eng/skill-evals/suite-a/eval.vally.yaml'
    $specialized = 'eng/skill-evals/copilot-instructions/governance.vally.yaml'
    $runner = 'eng/skill-evals/run.ps1'
    $tools = 'eng/skill-evals/evaluation-tools/package.json'
    $workflowFile = '.github/workflows/skill-evals.yml'
    $instructions = '.github/copilot-instructions.md'
    foreach ($file in @($standard, 'eng/skill-evals/suite-b/eval.vally.yaml', $specialized,
            $runner, $tools, $workflowFile, $instructions)) {
        New-Item -ItemType Directory -Path (Split-Path $file) -Force | Out-Null
        Set-Content $file 'Base fixture'
    }
    Invoke-GateTestGit add -- .github eng
    Invoke-GateTestGit commit --quiet --no-gpg-sign -m 'Base fixtures'
    $baseSha = Invoke-GateTestGit rev-parse HEAD
    $allSuites = "suite-a`nsuite-b"
    $gateFailures = [Collections.Generic.List[string]]::new()
    foreach ($testCase in @(
        @{ Name = 'SpecializedOnly'; Edits = @($specialized); Expected = '' },
        @{ Name = 'SpecializedAndInstructions'; Edits = @($specialized, $instructions); Expected = '' },
        @{ Name = 'StandardOnly'; Edits = @($standard); Expected = 'suite-a' },
        @{ Name = 'CentralRunner'; Edits = @($runner); Expected = $allSuites },
        @{ Name = 'CentralTools'; Edits = @($tools); Expected = $allSuites },
        @{ Name = 'CentralWorkflow'; Edits = @($workflowFile); Expected = $allSuites },
        @{ Name = 'SpecializedAndStandard'; Edits = @($specialized, $standard); Expected = 'suite-a' },
        @{ Name = 'DeletedSpecialized'; Remove = $specialized; Expected = '' },
        @{ Name = 'RenamedSpecialized'; Move = $specialized; To = 'eng/skill-evals/renamed/governance.vally.yaml'; Expected = '' },
        @{ Name = 'MovedCentralIntoSpecialized'; Move = $runner; To = 'eng/skill-evals/copilot-instructions/run.ps1'; Expected = $allSuites }
    )) {
        Invoke-GateTestGit switch --quiet --detach $baseSha
        foreach ($file in $testCase['Edits']) {
            Add-Content $file 'Candidate edit'
        }
        if ($testCase['Remove']) {
            Invoke-GateTestGit rm --quiet -- $testCase['Remove']
        }
        if ($testCase['Move']) {
            New-Item -ItemType Directory -Path (Split-Path $testCase.To) -Force | Out-Null
            Invoke-GateTestGit mv -- $testCase.Move $testCase.To
        }
        Invoke-GateTestGit add -- .github eng
        Invoke-GateTestGit commit --quiet --no-gpg-sign -m $testCase.Name
        $headSha = Invoke-GateTestGit rev-parse HEAD
        $messages = (& $bash.Source 'select-evals.sh' $baseSha $headSha 2>&1) -join "`n"
        $expected = if ($testCase.Expected) {
            $testCase.Expected
        } else {
            'ℹ️ Commit `{0}` does not change a skill with a standard evaluation.' -f $headSha.Substring(0, 7)
        }
        if ($LASTEXITCODE -ne 0 -or $messages -cne $expected) {
            $gateFailures.Add("$($testCase.Name): expected '$expected', got '$messages' (exit $LASTEXITCODE).")
        } else {
            Write-Host "Affected-suite selection: $($testCase.Name) passed."
        }
    }
    if ($gateFailures.Count -gt 0) {
        throw ($gateFailures -join "`n")
    }
} finally {
    Pop-Location
    Remove-Item -Recurse -Force $gateTestRoot
}

$selectorTestRoot = Join-Path ([IO.Path]::GetTempPath()) (
    'aspnetcore-skill-eval-pat-pool-test-' + [guid]::NewGuid().ToString('N')
)
New-Item -ItemType Directory -Path $selectorTestRoot | Out-Null

function Invoke-PatPoolSelector {
    param(
        [Parameter(Mandatory = $true)]
        [hashtable] $Pool
    )

    $caseRoot = Join-Path $selectorTestRoot ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $caseRoot | Out-Null
    $scriptPath = Join-Path $caseRoot 'select-pat.sh'
    $outputPath = Join-Path $caseRoot 'github-output.txt'
    $summaryPath = Join-Path $caseRoot 'github-summary.md'
    Set-Content $scriptPath $selectorScript -Encoding utf8NoBOM

    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $bash.Source
    $startInfo.ArgumentList.Add($scriptPath)
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.Environment['GITHUB_OUTPUT'] = $outputPath
    $startInfo.Environment['GITHUB_STEP_SUMMARY'] = $summaryPath
    foreach ($patNumber in 0..9) {
        $key = "COPILOT_PAT_$patNumber"
        $startInfo.Environment[$key] = if ($Pool.ContainsKey($patNumber)) {
            [string] $Pool[$patNumber]
        } else {
            ''
        }
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    if (-not $process.Start()) {
        throw 'The PAT-pool selector process did not start.'
    }

    $standardOutput = $process.StandardOutput.ReadToEnd()
    $standardError = $process.StandardError.ReadToEnd()
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw "The PAT-pool selector exited with code $($process.ExitCode): $standardError"
    }

    $githubOutput = if (Test-Path $outputPath) {
        Get-Content $outputPath -Raw
    } else {
        ''
    }
    $summary = if (Test-Path $summaryPath) {
        Get-Content $summaryPath -Raw
    } else {
        ''
    }
    $selectedPatMatch = [regex]::Match(
        $githubOutput,
        '(?m)^copilot_pat_number=(?<number>[0-9])\r?$'
    )
    $combinedOutput = "$standardOutput`n$standardError`n$githubOutput`n$summary"
    foreach ($patValue in $Pool.Values) {
        if ($combinedOutput.Contains([string] $patValue, [StringComparison]::Ordinal)) {
            throw 'The PAT-pool selector exposed a credential value in its output.'
        }
    }

    return [pscustomobject]@{
        Number = if ($selectedPatMatch.Success) {
            $selectedPatMatch.Groups['number'].Value
        } else {
            $null
        }
        StandardOutput = $standardOutput
    }
}

try {
    $emptyPool = Invoke-PatPoolSelector -Pool @{}
    if ($null -ne $emptyPool.Number -or
        $emptyPool.StandardOutput -notmatch 'None of the PAT pool entries had values') {
        throw 'The PAT-pool selector did not preserve the empty-pool fallback path.'
    }

    $singlePat = Invoke-PatPoolSelector -Pool @{ 2 = 'single-slot-secret' }
    if ($singlePat.Number -ne '2') {
        throw "The PAT-pool selector did not select the only populated slot: '$($singlePat.Number)'."
    }

    $multiplePats = Invoke-PatPoolSelector -Pool @{
        1 = 'first-multi-slot-secret'
        4 = 'second-multi-slot-secret'
        9 = 'third-multi-slot-secret'
    }
    if ($multiplePats.Number -notin @('1', '4', '9')) {
        throw "The PAT-pool selector selected an empty slot: '$($multiplePats.Number)'."
    }
} finally {
    Remove-Item -Recurse -Force $selectorTestRoot
}

$reportJob = [regex]::Match(
    $workflow,
    '(?ms)^  report:\r?\n(?<job>.*?)(?=^  \S|\z)'
)
if (-not $reportJob.Success) {
    throw 'The workflow does not contain the report job.'
}

$reportCondition = [regex]::Match(
    $reportJob.Groups['job'].Value,
    '(?ms)^    if: >-\r?\n(?<condition>(?:      .*(?:\r?\n|$))+?)(?=^    \S|\z)'
)
if (-not $reportCondition.Success) {
    throw 'The report job does not contain a multiline condition.'
}

$claimedConditionCount = ([regex]::Matches(
    $reportCondition.Groups['condition'].Value,
    "(?m)^      needs\.run\.outputs\.claimed != 'false'\r?$"
)).Count
if ($claimedConditionCount -ne 1) {
    throw "Expected the report condition to retain the claimed-output guard; found $claimedConditionCount."
}

Write-Host 'Skill-eval workflow guard self-test passed.'
