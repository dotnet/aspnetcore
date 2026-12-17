#!/usr/bin/env pwsh
#Requires -Version 7.0

$ErrorActionPreference = "Stop"
$supportRoot = Join-Path $PSScriptRoot "../pr-attention-pulse"
$raw = Get-Content (Join-Path $PSScriptRoot "fixtures/normal-legacy.json") -Raw | ConvertFrom-Json -Depth 100
$item = $raw.items | Where-Object { $_.bucket -ceq "ReviewNow" -and $_.shownInDigest } | Select-Object -First 1
$attempt = "2026-09-23T19:30:00.0000000Z"
$failures = 0

foreach ($case in @(
    @{ Field = "author"; Value = "b84330808"; Forbidden = "b84330808" }
    @{ Field = "title"; Value = "Preserve text around abc*def1"; Forbidden = "abcdef1" }
    @{ Field = "blockers"; Value = @("Preserve text around abc~def1"); Forbidden = "abcdef1" }
    @{ Field = "title"; Value = ("x" * 229 + " 123a4567899tail"); Forbidden = "123a4567" }
))
{
    $original = $item.($case.Field)
    $item.($case.Field) = $case.Value
    $rawPath = [IO.Path]::GetTempFileName()
    $pulsePath = [IO.Path]::GetTempFileName()
    try
    {
        $raw | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $rawPath
        & (Join-Path $supportRoot "Sanitize-PRAttentionPulse.ps1") -InputPath $rawPath -OutputPath $pulsePath -AttemptTimestamp $attempt
        Import-Module -Force (Join-Path $supportRoot "PRAttentionPulseContract.psm1")
        $sanitized = Read-PulseSnapshotInput -InputPath $pulsePath
        if ($sanitized.Pulse.status -cne "complete")
        {
            throw "Sanitization lost a complete snapshot for $($case.Field)."
        }
        $snapshot = New-PulseSnapshotContext -Repository "dotnet/aspnetcore" -ServerUrl "https://github.com" `
            -RunId "49544954180" -RunAttempt "1" -GeneratedAt $attempt -InputSha256 $sanitized.Sha256
        $body = ConvertTo-PRAttentionPulseBody -Pulse $sanitized.Pulse -SnapshotContext $snapshot -Json $sanitized.Json
        $output = [pscustomobject]@{
            errors = @()
            items = @([pscustomobject]@{ type = "update_issue"; issue_number = 69328; operation = "replace"; body = $body })
        }
        Assert-PRAttentionPulseOutput -AgentOutput $output -Pulse $sanitized.Pulse -SnapshotContext $snapshot `
            -Json $sanitized.Json -ExpectedBody $body -ExpectedIssueNumber 69328
        if ($sanitized.Json.Contains($case.Forbidden))
        {
            throw "A prohibited reference survived in $($case.Field)."
        }
        Write-Output "PASS commit-like $($case.Field): $($case.Forbidden)"
    }
    catch
    {
        Write-Warning "FAIL commit-like $($case.Field) ($($case.Forbidden)): $($_.Exception.Message)"
        $failures++
    }
    finally
    {
        $item.($case.Field) = $original
        Remove-Item -LiteralPath $rawPath, $pulsePath -Force -ErrorAction SilentlyContinue
    }
}
if ($failures -gt 0)
{
    throw "$failures commit-reference regression case(s) failed."
}
