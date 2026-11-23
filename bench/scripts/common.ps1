# 벤치 스크립트 공용: 고정 SDK(11.0.100)의 dotnet을 찾는다. mise task 안에서도 PATH의 dotnet이 시스템 설치본으로
# 잡힐 수 있어(market-ccg 스크립트와 같은 이유) mise가 있으면 `mise which dotnet`을 우선한다.
function Resolve-Dotnet {
    if (Get-Command mise -ErrorAction SilentlyContinue) {
        # bench/mise.toml 기준으로 찾는다(저장소 루트에는 mise 설정이 없다).
        $p = mise -C (Join-Path $PSScriptRoot "..") which dotnet 2>$null
        if ($LASTEXITCODE -eq 0 -and $p) { return $p }
    }
    return (Get-Command dotnet).Source
}
