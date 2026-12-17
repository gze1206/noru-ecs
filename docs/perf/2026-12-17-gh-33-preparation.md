# GH-33 남은 비교의 측정 준비

## 공통 조건

측정 전 작업자는 이 파일을 커밋하고 SHA-256과 대상 코드 커밋을 PR에 등록한다. 기존 기기와 같은 기기인지에 관한 불확실성은 [기존 요약](2026-12-15-gh-23-partial-baseline.md)을 따른다. 작업자는 각 프로세스 시작 직전에 남은 물리 메모리를 확인하고 8GiB 미만이면 중단한다. 전원 연결, 전원 계획, OS, SDK와 런타임, 브라우저, CPU 부하와 실행 중인 사용자 프로세스를 기록한다. 실패·누락·이상치와 모든 원시 표본은 보존한다.

각 비교는 같은 코드의 A와 B를 별도 프로세스로 A1, B1부터 A5, B5까지 번갈아 실행한다. 비율의 군별 중앙값 차이를 A 중앙값으로 나눈 값이 A/A 잡음 경계다. 잡음이 5%를 넘거나 목표 상한과 1.00의 차이를 넘으면 A6, B6부터 A10, B10까지 추가하고, 그래도 조건을 충족하지 못하면 판정 불가로 기록한다. 성능 변화는 잡음 경계와 5% 중 큰 값을 넘을 때만 주장한다.

## Spawn 기준 커밋 비교

기준은 `129da74c1f0f940bf60975fb8aa359af2c2ee559`의 코어 소스다. `bench/Noru.Ecs.Bench.Baseline`의 소스 12개는 해당 커밋의 파일과 각각 Git blob 해시가 같아야 한다. 비교 대상은 등록할 벤치 코드 커밋의 현재 코어다. 두 구현을 서로 다른 어셈블리로 같은 프로세스에 로드한다. 두 군은 N=10,000에서 같은 난수 시드, 위치·속도·진영 값으로 생성하고 생성한 엔티티 전부를 파괴한다. 월드와 청크를 예열해 재사용한다.

측정 전에 `dotnet run -c Release --project bench/Noru.Ecs.Bench -- spawn-verify`로 엔티티별 슬롯·세대·세 컴포넌트 값과 파괴 뒤 수를 확인한다. 실패하면 측정하지 않는다. BenchmarkDotNet 0.15.8 InProcessEmit은 예열 6회와 측정 20회다. 이상치를 제거하지 않는다. 각 프로세스의 Full JSON과 로그를 별도 디렉터리에 남긴다.

```powershell
foreach ($round in 1..5) {
    foreach ($group in 'A','B') {
        $memory = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
        if ($memory -lt 8388608) { throw "메모리 부족: $memory KiB" }
        mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- --filter '*SpawnBaselineComparison*' --outliers DontRemove --artifacts "artifacts/bench/gh-33/spawn/$group-$round"
        if ($LASTEXITCODE -ne 0) { throw "측정 실패: $group-$round" }
    }
}
```

각 라운드의 현재 중앙값을 기준 중앙값으로 나눈 비율을 쓴다. 상한은 1.10이다. 위 명령의 범위를 `6..10`으로 바꾸어 추가 측정한다.

## JIT 순회 비율

단순 러너에서 N=100,000의 `move/each`, `move/chunks`, `move/sys-gen`, `move/sys-hand`를 한 프로세스에서 잰다. 첫 측정 전 최소 1초 예열하고 시나리오마다 다섯 묶음 이상·300ms 이상 예열한 뒤 30표본을 기록한다. 각 라운드에서 `each / chunks`와 `sys-gen / sys-hand`를 계산한다. 상한은 각각 1.50과 1.10이다.

```powershell
$env:BENCH_FILTER = '^(move/each|move/chunks|move/sys-gen|move/sys-hand)$'
$env:BENCH_N = '100000'
foreach ($round in 1..5) {
    foreach ($group in 'A','B') {
        $memory = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
        if ($memory -lt 8388608) { throw "메모리 부족: $memory KiB" }
        mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- runner "artifacts/bench/gh-33/jit/$group-$round.json"
        if ($LASTEXITCODE -ne 0) { throw "측정 실패: $group-$round" }
    }
}
```

## WASM AOT와 Friflo

WASM AOT의 발행·실행 명령, 예열, 비교군, 원시 표본과 상한은 [기존 계획](2026-12-15-gh-23-aot-plan.md)의 WASM 절을 따른다. 각 프로세스는 새 Edge를 띄우며 다섯 쌍을 실행한다. 이 재시도에는 기존 라운드를 섞지 않는다. Friflo 비교는 [기존 계획](2026-12-15-gh-23-comparisons-plan.md)의 명령을 따르고 각 라운드 직전 AC 연결과 전원 계획을 함께 기록한다. AC 연결을 확인하지 못하면 시작하지 않는다.

이 파일은 실행 준비이며 측정 결과가 아니다.
