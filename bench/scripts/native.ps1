#!/usr/bin/env pwsh
# BenchmarkDotNet(-Task bdn, 추가 인자는 BenchmarkDotNet으로) 또는 단순 러너(-Task runner)를 CoreCLR JIT으로 돈다.
param([Parameter(Mandatory)][ValidateSet('bdn', 'runner')][string]$Task, [Parameter(ValueFromRemainingArguments)][string[]]$Rest)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'common.ps1')
Set-Location -LiteralPath (Resolve-Path (Join-Path $PSScriptRoot '../..'))
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnet = Resolve-Dotnet
$project = 'bench/Noru.Ecs.Bench'
if ($Task -eq 'bdn') {
    if (-not $Rest) { $Rest = @('--filter', '*') }
    & $dotnet run -c Release --project $project -- @Rest
} else {
    & $dotnet run -c Release --project $project -- runner artifacts/bench/runner/coreclr-jit.json
}
exit $LASTEXITCODE
