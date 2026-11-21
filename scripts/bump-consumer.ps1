#!/usr/bin/env pwsh
# 소비 프로젝트의 libraries/noru-ecs 서브모듈 핀을 -Ref로 올리고 검증 명령을 돌린다. 커밋은 하지 않는다.
# 사용: pwsh scripts/bump-consumer.ps1 -Consumer <소비 저장소 경로> -Ref <커밋|태그> -Verify 'mise run build; mise run verify'
param(
    [Parameter(Mandatory)][string]$Consumer,
    [Parameter(Mandatory)][string]$Ref,
    [string[]]$Verify = @(),
    [string]$Submodule = 'libraries/noru-ecs'
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$lib = Resolve-Path (Join-Path $PSScriptRoot '..')
$dirty = git -C $Consumer status --porcelain
if ($dirty) { throw "소비 저장소 작업 트리가 깨끗하지 않다:`n$dirty" }
$sub = Join-Path $Consumer $Submodule
git -C $sub -c protocol.file.allow=always fetch --quiet $lib --tags
if ($LASTEXITCODE) { throw 'fetch 실패' }
git -C $sub checkout --quiet $Ref
if ($LASTEXITCODE) { throw "checkout 실패: $Ref" }
$sha = (git -C $sub rev-parse HEAD).Trim()
Write-Host "핀: $Submodule -> $sha"
# -File 호출은 배열 인수를 하나의 문자열로 합치므로 ';'로 구분해 받는다.
foreach ($cmd in @($Verify | ForEach-Object { $_ -split ';' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
    Write-Host "검증: $cmd"
    Push-Location $Consumer
    try { Invoke-Expression $cmd; if ($LASTEXITCODE) { throw "검증 실패: $cmd" } } finally { Pop-Location }
}
Write-Host "완료(미커밋). 소비 저장소에서 $Submodule 변경을 커밋하고, 매니페스트에 핀 줄이 있으면 '$Submodule $sha'로 맞춘다."
