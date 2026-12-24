# GH-28 전용 스레드 병렬 순회 재측정 계획

## 범위와 입력

작업자는 [GH-28](../spec/GH-28-parallel-iteration.md) AC-9를 재측정한다. 기존 [최대 병렬도 측정](2026-12-24-gh25-29-results.md)은 실제 4개 스레드를 확인하지 못했다. 대상은 이 계획과 함께 커밋한 `ParallelThroughput`이다. 라이브러리 소스는 `98cabfd314f194a66738ad4a4b1e26683d8e5bed`와 같다. 물리 기준 기기의 동일성은 **확실하지 않음**이다. 동일성을 확인하기 전 결과는 참고 판정이다.

월드는 정수 컴포넌트가 있는 엔티티 1,000,000개를 보유한다. 각 작업은 자기 청크의 모든 정수에 1을 더한다. 실행기는 전용 관리 스레드를 각각 1개와 4개 생성한다. 실행기는 각 호출에서 전용 스레드 모두가 장벽에 도착한 뒤 청크를 고정 간격으로 분배한다. 큐, 장벽, 동기화 비용도 측정에 포함한다. 측정 전에 `mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- parallel-verify`를 실행한다. 검사는 4개 스레드 식별자와 각 엔티티의 기대 값을 확인한다. 검사가 실패하면 측정하지 않는다.

## 절차와 판정

BenchmarkDotNet 0.15.8 InProcessEmit은 예열 6회와 표본 20회를 사용한다. 이상치는 제거하지 않는다. 각 프로세스는 두 방법을 모두 측정한다. 별도 프로세스로 A1, B1부터 A5, B5까지 번갈아 실행한다. 각 프로세스의 `One / Four` 중앙값 비율이 처리량 비율이다. 각 군의 비율 중앙값 차이를 A군 중앙값으로 나누어 잡음 경계를 구한다. 경계가 5%를 넘으면 A6, B6부터 A10, B10까지 추가한다. 열 쌍 뒤에도 경계가 5%를 넘으면 판정 불가다. 경계가 5% 이하이고 전체 라운드의 비율 중앙값이 2.5 이상이면 잠정 합격이다.

```powershell
foreach ($round in 1..5) {
    foreach ($group in 'A','B') {
        $memory = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
        if ($memory -lt 8388608) { throw "메모리 부족: $memory KiB" }
        mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- --filter '*ParallelThroughput*' --outliers DontRemove --artifacts "artifacts/bench/gh25-29/parallel-dedicated/$group-$round"
        if ($LASTEXITCODE -ne 0) { throw "측정 실패: $group-$round" }
    }
}
```

작업자는 측정 전에 계획의 SHA-256을 PR 댓글에 기록한다. 작업자는 OS, SDK, 런타임, 전원과 프로세스를 기록한다. 작업자는 실패와 누락을 포함한 원시 표본과 로그를 보존한다.
