# GH-23 기준선 측정 계획

## 목적과 기기

작업자는 GH-23의 기준선 측정을 준비한다. 기준 기기는 호스트 `DESKTOP-GOSNBHS`, AMD Ryzen 7 3700X, RAM 32GB, Windows 11 Pro PC다. 과거 `docs/perf/` 측정과 같은 물리 기기라는 판단은 호스트명 기록이 없어 **확실하지 않음**이며 추정이다. 이 기록을 이후 기기 확인에 쓴다.

측정 직전 남은 물리 메모리가 8GiB 미만이면 작업자는 측정을 미룬다. 작업자는 측정 시점의 OS 빌드, .NET SDK·런타임, 브라우저, 전원 상태와 계획, 사용자 프로세스와 여유 메모리를 요약에 기록한다.

## 비교군과 순서

- 대상 코드는 커밋 `bb6ddfa`다. 문서와 CI 설정만 추가한 후속 커밋은 같은 벤치 코드다.
- A와 B는 같은 대상 코드의 별도 프로세스다. 이 A/A 비교로 잡음 경계를 구한다.
- 순서는 A1, B1, A2, B2, A3, B3, A4, B4, A5, B5다. 군마다 다섯 라운드를 실행한다.
- 한 프로세스는 단순 러너의 예열 다섯 묶음 이상과 최소 300ms를 사용한다. 프로세스 첫 측정은 최소 1초 예열한다. 각 시나리오는 30개 표본을 잰다.
- 각 시나리오의 라운드 중앙값을 구한다. A와 B의 라운드 중앙값의 상대 차이를 잡음 경계로 기록한다. 판정의 최소 이득은 잡음 경계와 5% 중 큰 값이다.
- 작업자는 실패, 누락, 이상치를 삭제하지 않는다. 실패한 라운드는 원인과 함께 기록한다. 실패한 측정은 기준선 값으로 쓰지 않는다.

## 첫 측정의 실행 범위

JIT 단순 러너에서 `lifecycle/spawn`, `move/chunks`, `move/sys-hand`, `move/sys-each`, `move/sys-gen`, `access/get3-shuffled`를 잰다. `lifecycle/spawn`은 N=10,000이다. 나머지는 N=100,000이다. 작업자는 각 라운드의 JSON을 `artifacts/bench/gh-23/`에 별도 파일로 남긴다.

```powershell
$env:BENCH_SKIP_RENDER = '1'
$env:BENCH_N = '10000,100000'
$env:BENCH_FILTER = '^(lifecycle/spawn|move/chunks|move/sys-hand|move/sys-each|move/sys-gen|access/get3-shuffled)$'
foreach ($round in 1..5) {
    foreach ($group in 'A','B') {
        mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- runner "artifacts/bench/gh-23/$group-$round.json"
        if ($LASTEXITCODE -ne 0) { throw "측정 실패: $group-$round" }
    }
}
```

러너가 N=10,000과 N=100,000을 모두 내면 작업자는 위에 지정한 N만 기준선에 쓴다. JSON의 `sampleTimesMs`는 각 표본의 연산당 밀리초를 실행 순서대로 담는다. 같은 실행의 배열 루프, Friflo 3.6.0 무작위 추가·제거, 직접 Set 대비 명령 버퍼, NativeAOT 및 WASM AOT 비교는 이 명령에 없다. 이 비교는 별도 측정 방법과 사전 등록 없이 완료했다고 표시하지 않는다. 병렬 순회, 소유 스레드 검사, 확장 쿼리는 기능 구현 전이라 미구현으로 표시한다.

## 기록과 판정

작업자는 이 계획의 SHA-256을 측정 전에 PR에 기록한다. 계획을 바꾸면 작업자는 새 해시를 기록한다. 작업자는 JSON 원시 표본을 보존한다. 작업자는 측정 커밋, 명령, 환경, 각 지표의 중앙값과 잡음 경계, 누락과 판정을 `docs/perf/` 요약에 남긴다. 작업자는 시간 목표가 잡음 경계에 비해 좁으면 ADR 0001에 따라 라운드를 두 배로 늘린다. 그래도 좁으면 판정 불가로 기록한다.
