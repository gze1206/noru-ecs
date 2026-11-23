#!/usr/bin/env pwsh
# 브라우저 WASM 벤치 호스트를 최적화 변형별로 publish한다. 라이브러리 본체 설정은 건드리지 않고 -p:로만 켠다.
# 출력: artifacts/bench/wasm/publish/<변형>/wwwroot, 로그: artifacts/bench/wasm/logs/<변형>.log, 요약: artifacts/bench/wasm/publish-summary.json
param([string[]]$Variants)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'common.ps1')
$repo = Resolve-Path (Join-Path $PSScriptRoot '../..')
Set-Location -LiteralPath $repo
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$project = 'bench/Noru.Ecs.Bench.Wasm/Noru.Ecs.Bench.Wasm.csproj'

# 변형 표. 각 항목은 단독으로 켠 결과이며 'all'은 전부 켠 결과다.
$table = [ordered]@{
    'baseline'   = @()                                                  # 현재 상태(WasmBuildNative=false, AOT 없음, SDK 기본: PublishTrimmed=true, TrimMode=full, SIMD 켬)
    'aot'        = @('-p:RunAOTCompilation=true', '-p:WasmBuildNative=true') # Mono AOT. SDK가 relink 없는 AOT를 거부하므로 relink를 같이 켠다
    'relink'     = @('-p:WasmBuildNative=true')                         # native relink만
    'invariant'  = @('-p:InvariantGlobalization=true', '-p:WasmBuildNative=true') # ICU 데이터 제외. SDK가 relink를 요구한다(비교 대상은 relink)
    'trim-off'   = @('-p:PublishTrimmed=false')                         # 비교용: trimming 끔(기준선은 이미 full)
    'trim-partial' = @('-p:TrimMode=partial')                           # 비교용: 부분 trimming
    'simd-off'   = @('-p:WasmEnableSIMD=false', '-p:WasmBuildNative=true') # 비교용: SIMD 끔(relink 필요)
    'all'        = @('-p:RunAOTCompilation=true', '-p:WasmBuildNative=true', '-p:InvariantGlobalization=true') # trimming(full)·SIMD는 기준선부터 켜져 있음
}
if (-not $Variants) { $Variants = @($table.Keys) }
# pwsh -File은 'a,b'를 문자열 하나로 넘기므로 쉼표로 나눈다.
$Variants = @($Variants | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

$dotnet = Resolve-Dotnet
$outRoot = Join-Path $repo 'artifacts/bench/wasm'
New-Item -ItemType Directory -Force (Join-Path $outRoot 'logs') | Out-Null
$summary = @()
foreach ($v in $Variants) {
    if (-not $table.Contains($v)) { throw "unknown variant $v" }
    $out = Join-Path $outRoot "publish/$v"
    $log = Join-Path $outRoot "logs/$v.log"
    foreach ($d in @($out, 'bench/Noru.Ecs.Bench.Wasm/bin/Release', 'bench/Noru.Ecs.Bench.Wasm/obj/Release')) {
        if (Test-Path $d) { Remove-Item $d -Recurse -Force }
    }
    $publishArgs = @('publish', $project, '-c', 'Release', '-o', $out, '-nologo', '-clp:NoSummary') + $table[$v]
    Write-Host "== $v : dotnet $($publishArgs -join ' ')"
    $sw = [Diagnostics.Stopwatch]::StartNew()
    & $dotnet @publishArgs *> $log
    $code = $LASTEXITCODE
    $sw.Stop()
    if ($code -ne 0) { Get-Content $log -Tail 30; throw "publish $v failed ($code), see $log" }
    $warnings = @(Select-String -Path $log -Pattern 'warning [A-Z]+[0-9]+' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique)
    $fw = Join-Path $out 'wwwroot/_framework'
    $all = Get-ChildItem $fw -Recurse -File
    $plain = $all | Where-Object { $_.Extension -notin '.br', '.gz' }
    $summary += [pscustomobject]@{
        variant = $v; args = $table[$v]; publishSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)
        frameworkFiles = @($plain).Count
        frameworkRawBytes = ($plain | Measure-Object Length -Sum).Sum
        precompressedBrBytes = ($all | Where-Object Extension -eq '.br' | Measure-Object Length -Sum).Sum
        precompressedGzBytes = ($all | Where-Object Extension -eq '.gz' | Measure-Object Length -Sum).Sum
        warnings = $warnings
    }
    Write-Host ("   {0:N1}s, {1} files, {2:N0} bytes raw, {3} warnings" -f $sw.Elapsed.TotalSeconds, @($plain).Count, ($plain | Measure-Object Length -Sum).Sum, $warnings.Count)
}
$summaryPath = Join-Path $outRoot 'publish-summary.json'
$existing = @()
if (Test-Path $summaryPath) { $existing = @(Get-Content $summaryPath -Raw | ConvertFrom-Json) | Where-Object { $_.variant -notin $Variants } }
@($existing) + $summary | ConvertTo-Json -Depth 5 | Set-Content $summaryPath -Encoding utf8
