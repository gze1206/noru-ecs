#!/usr/bin/env pwsh
# 데스크톱 NativeAOT: 같은 러너를 JIT(dotnet run)과 NativeAOT(publish 결과)로 돌리고 경고·크기를 남긴다.
# Windows에서는 MSVC 링커가 필요하다. 이 기계에서는 ILCompiler가 고르는 최신 VS(2026 Community)에 MSVC 도구가 없어
# PATH의 Git link.exe로 넘어가 실패했다. VS 2022 Build Tools 개발자 환경에서 IlcUseEnvironmentalTools=true로 돌렸다:
#   cmd /c ""C:\Program Files (x86)\Microsoft Visual Studio2\BuildTools\VC\Auxiliary\Buildcvars64.bat" && set IlcUseEnvironmentalTools=true && pwsh -NoProfile -File bench\scriptsot.ps1"
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'common.ps1')
$repo = Resolve-Path (Join-Path $PSScriptRoot '../..')
Set-Location -LiteralPath $repo
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$project = 'bench/Noru.Ecs.Bench.Aot/Noru.Ecs.Bench.Aot.csproj'
$dotnet = Resolve-Dotnet
$out = Join-Path $repo 'artifacts/bench/aot'
if (Test-Path "$out/publish") { Remove-Item "$out/publish" -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null

& $dotnet publish $project -c Release -r win-x64 -o "$out/publish" -nologo -clp:NoSummary *> "$out/publish.log"
if ($LASTEXITCODE -ne 0) { Get-Content "$out/publish.log" -Tail 30; throw 'NativeAOT publish failed' }
$warnings = @(Select-String -Path "$out/publish.log" -Pattern 'warning [A-Z]+[0-9]+' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique)
$exe = Get-Item "$out/publish/Noru.Ecs.Bench.Aot.exe"
"NativeAOT exe {0:N0} bytes, {1} warnings" -f $exe.Length, $warnings.Count
$warnings | ForEach-Object { "  $_" }
[pscustomobject]@{ exeBytes = $exe.Length; warnings = $warnings } | ConvertTo-Json | Set-Content "$out/publish-summary.json" -Encoding utf8

& $exe.FullName "$out/nativeaot.json" nativeaot
if ($LASTEXITCODE -ne 0) { throw 'NativeAOT run failed' }
& $dotnet run -c Release --project $project -- "$out/coreclr-jit.json" coreclr-jit
if ($LASTEXITCODE -ne 0) { throw 'JIT run failed' }
