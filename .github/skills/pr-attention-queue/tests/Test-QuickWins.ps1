#!/usr/bin/env pwsh
#Requires -Version 7.0

$ErrorActionPreference = "Stop"
$queue = Join-Path $PSScriptRoot "../scripts/Get-PRAttentionQueue.ps1"
$fixture = Get-Content (Join-Path $PSScriptRoot "fixtures/discussion-pull-requests.json") -Raw |
    ConvertFrom-Json -AsHashtable -Depth 100
$clear = $fixture | Where-Object { $_.number -eq 124 }
$unclear = $fixture | Where-Object { $_.number -eq 117 }

function New-File($Path, $Additions, $Deletions) {
    @{ path = $Path; additions = $Additions; deletions = $Deletions }
}

function New-Candidate($Number, $Labels, $Files, $Template = $clear) {
    $pr = $Template | ConvertTo-Json -Depth 30 -Compress | ConvertFrom-Json -AsHashtable
    $pr.number = $Number
    $pr.url = "https://github.com/dotnet/aspnetcore/pull/$Number"
    $pr.headRefName = "quick-wins-$Number"
    $pr.labels = @($Labels | ForEach-Object { @{ name = $_ } })
    $pr.files = $Files
    $pr.changedFiles = $Files.Count
    return $pr
}

function Assert-Equal($Expected, $Actual, $Message) {
    if ($Expected -cne $Actual) {
        throw "$Message Expected '$Expected'; got '$Actual'."
    }
}

$signalFile = New-File "src/SignalR/server.cs" 2 3
$kestrelFile = New-File "src/Servers/Kestrel/server.cs" 2 0
$repoFile = New-File "docs/README.md" 1 0
$mixed = New-Candidate 4 @("area-signalr") @(
    $signalFile
    (New-File "src/SignalR/test/Server.cs" 8 2)
    (New-File "src/SignalR/Server.Tests/Fixture.cs" 3 0)
    (New-File "src/SignalR/ServerTests.cs" 1 1)
    (New-File "src/SignalR/client.cs" 2 1)
)
$uncertain = New-Candidate 5 @("area-signalr") @($signalFile) $unclear
$blocked = New-Candidate 6 @("area-signalr", "* NO MERGE *") @($signalFile)
$draft = New-Candidate 7 @("area-signalr") @($signalFile)
$draft.isDraft = $true
$truncated = New-Candidate 8 @("area-signalr") @($signalFile)
$truncated.changedFiles = 2
$incompleteLines = New-Candidate 9 @("area-signalr") @(@{ path = $signalFile.path })
$excluded = New-Candidate 10 @("area-signalr") @($signalFile)
$excluded.author.login = "digest-excluded"
$merge = New-Candidate 11 @("area-signalr") @((New-File "src/SignalR/ServerTests.cs" 10 2))
$merge.mergeStateStatus = "CLEAN"
$merge.reviewDecision = "APPROVED"
$merge.reviewEvidenceComplete = $true
$merge.latestReviews = @(@{
    author = @{ login = "reviewer"; is_bot = $false }
    state = "APPROVED"
    submittedAt = "2026-09-02T18:00:00Z"
    commit = @{ oid = $merge.headRefOid }
})
$oversized = New-Candidate 12 @("area-signalr") @(
    1..6 | ForEach-Object { New-File "src/SignalR/file$_.cs" 1 0 }
)
$stacked = New-Candidate 13 @("area-signalr") @((New-File "src/SignalR/Stacked.cs" 0 0))
$stacked.baseRefName = $blocked.headRefName
$waiting = New-Candidate 14 @("area-signalr") @((New-File "src/SignalR/Waiting.cs" 0 0))
$waiting.reviewDecision = "CHANGES_REQUESTED"
$stackedMerge = New-Candidate 15 @("area-signalr") @((New-File "src/SignalR/StackedMerge.cs" 0 0)) $merge
$stackedMerge.baseRefName = $blocked.headRefName
$candidates = @(
    (New-Candidate 1 @("feature-client-c++") @($repoFile))
    (New-Candidate 2 @() @($signalFile))
    (New-Candidate 3 @("area-signalr") @((New-File "src/SignalR/client.cs" 3 0)))
    $mixed; $uncertain; $blocked; $draft; $truncated; $incompleteLines; $excluded; $merge; $oversized; $stacked; $waiting; $stackedMerge
    (New-Candidate 20 @("feature-kestrel") @($repoFile))
    (New-Candidate 21 @() @($kestrelFile))
    (New-Candidate 22 @("area-networking") @((New-File "src/Servers/HttpSys/server.cs" 1 0)))
    (New-Candidate 23 @("area-blazor") @($repoFile))
)
$path = [IO.Path]::GetTempFileName()
try {
    ConvertTo-Json -InputObject $candidates -Depth 30 | Set-Content -LiteralPath $path
    $arguments = @{
        InputPath = $path; Now = [datetime]"2026-09-03T18:00:00Z"
        OutputFormat = "Json"; DisablePersonalInbox = $true; ExcludeDigestAuthor = "digest-excluded"
    }
    $signalr = & $queue @arguments -Preset signalr | ConvertFrom-Json -Depth 100
    Assert-Equal ((1..15) -join ",") (($signalr.items.number | Sort-Object) -join ",") "SignalR scope."
    Assert-Equal "label-only" ($signalr.items | Where-Object number -eq 1).scopeMatch "SignalR client label."
    Assert-Equal "path-only" ($signalr.items | Where-Object number -eq 2).scopeMatch "SignalR path fallback."
    Assert-Equal "11,1,3,2,4" ($signalr.quickWins.items.number -join ",") "Quick Wins eligibility and size ordering."
    Assert-Equal "eligible" ($signalr.items | Where-Object number -eq 11).mergeEligibility "Merge discussion clearance."
    Assert-Equal "verification-needed" ($signalr.items | Where-Object number -eq 5).discussionAssessment.state "Discussion gate is exercised."
    Assert-Equal "6" (($signalr.items | Where-Object number -eq 13).stackBlockedBy -join ",") "Blocked stack gate is exercised."
    Assert-Equal "WaitingOnAuthor" ($signalr.items | Where-Object number -eq 14).bucket "Author ownership gate is exercised."
    Assert-Equal $true ($signalr.items | Where-Object number -eq 15).shownInDigest "The Quick Wins stack gate does not change the existing merge digest."
    $size = $signalr.quickWins.items | Where-Object number -eq 4
    Assert-Equal "3,2,15,8" (@($size.testFiles, $size.nonTestFiles, $size.testLinesChanged, $size.nonTestLinesChanged) -join ",") "Test and non-test size."
    Assert-Equal $null ($signalr.items | Where-Object number -eq 8).testFiles "Truncated files have unknown counts."
    Assert-Equal $null ($signalr.items | Where-Object number -eq 9).nonTestLinesChanged "Unreported lines stay unknown."
    $smaller = & $queue @arguments -Preset signalr -QuickWinMaxChangedFiles 1 | ConvertFrom-Json -Depth 100
    Assert-Equal "11,1,3,2" ($smaller.quickWins.items.number -join ",") "Configurable threshold."
    Assert-Equal (($signalr.items | Where-Object shownInDigest).number -join ",") `
        (($smaller.items | Where-Object shownInDigest).number -join ",") "Digest is unaffected by the Quick Wins threshold."

    $kestrel = & $queue @arguments -Preset kestrel | ConvertFrom-Json -Depth 100
    Assert-Equal "20,21" (($kestrel.items.number | Sort-Object) -join ",") "Kestrel label and path without HttpSys."
    $blazor = & $queue @arguments -Preset blazor | ConvertFrom-Json -Depth 100
    Assert-Equal "23" ($blazor.items.number -join ",") "Blazor scope."
    $markdown = & $queue -InputPath $path -Now $arguments.Now -DisablePersonalInbox -Preset kestrel
    if ($markdown -notmatch '(?s)## Quick Wins / Low-Hanging Fruit \(2\).*Changed files \| Test lines \| Non-test lines') {
        throw "Markdown did not render Quick Wins and its size breakdown."
    }

    $outsideBudget = New-Candidate 50 @("area-signalr") @((New-File "src/SignalR/Tiny.cs" 0 0))
    $outsideBudget.createdAt = $outsideBudget.updatedAt = "2026-09-03T17:00:00Z"
    $reviewPrefix = @(
        30..49 | ForEach-Object { New-Candidate $_ @("area-signalr") @($signalFile) }
    )
    ConvertTo-Json -InputObject @($reviewPrefix + $outsideBudget) -Depth 30 | Set-Content -LiteralPath $path
    $bounded = & $queue @arguments -Preset signalr | ConvertFrom-Json -Depth 100
    Assert-Equal "not-assessed" ($bounded.items | Where-Object number -eq 50).discussionAssessment.state "Candidate lies outside the existing review budget."
    Assert-Equal "30,31,32,33,34" ($bounded.quickWins.items.number -join ",") "A tiny unassessed PR cannot displace cleared work."
    Write-Output "Quick Wins queue tests passed."
}
finally {
    Remove-Item -LiteralPath $path -Force
}
