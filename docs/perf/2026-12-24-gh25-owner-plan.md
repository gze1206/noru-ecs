# GH-25 소유 스레드 검사 비용 측정 계획

## 범위와 비교판

작업자는 GH-21 AC-13과 AC-14를 측정한다. 대상은 이 계획과 함께 커밋한 `OwnerGuardComparison`이다. 검사 없는 월드는 현재 `src/Noru.Ecs` 소스에서 `World.EnsureOwnerThread`의 소유 스레드 ID 검사와 예외 두 줄만 제거한다. 병렬 순회 중 접근 검사와 다른 소스는 유지한다. 작업자는 `World.cs`의 두 줄 제거 외 차이가 없는지 확인한다. 물리 기준 기기의 동일성은 **확실하지 않음**이다. 동일성을 확인하기 전 결과는 참고 판정이다.

## 입력과 검증

두 월드는 같은 시드의 위치·속도·진영 컴포넌트를 가진 엔티티 100,000개를 보유한다. `GetChecked / GetUnchecked`는 시드 5의 같은 순서로 세 컴포넌트를 읽는다. `ChunksChecked / ChunksUnchecked`는 같은 청크 이동식을 적용한다. 측정 전에 `mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- owner-verify`를 실행한다. 검사는 접근과 이동의 합계 및 각 엔티티의 이동 결과를 비교한다. 실패하면 측정하지 않는다.

## 절차와 판정

BenchmarkDotNet 0.15.8 InProcessEmit은 예열 6회와 표본 20회를 사용한다. 이상치는 제거하지 않는다. 각 프로세스는 네 메서드를 모두 측정한다. 별도 프로세스로 A1, B1부터 A5, B5까지 번갈아 실행한다. 각 프로세스의 `GetChecked / GetUnchecked`와 `ChunksChecked / ChunksUnchecked` 중앙값 비율을 구한다. 각 군의 비율 중앙값 차이를 A군 중앙값으로 나누어 잡음 경계를 구한다. 어느 비율의 경계든 5%를 넘으면 A6, B6부터 A10, B10까지 추가한다. 열 쌍 뒤에도 경계가 5%를 넘는 비율은 판정 불가다. 경계가 5% 이하이고 전체 라운드의 비율 중앙값이 1.05 이하면 잠정 합격이다.

```powershell
foreach ($round in 1..5) {
    foreach ($group in 'A','B') {
        $memory = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
        if ($memory -lt 8388608) { throw "메모리 부족: $memory KiB" }
        mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- --filter '*OwnerGuardComparison*' --outliers DontRemove --artifacts "artifacts/bench/gh25-29/owner/$group-$round"
        if ($LASTEXITCODE -ne 0) { throw "측정 실패: $group-$round" }
    }
}
```

작업자는 측정 전에 계획의 SHA-256을 PR 댓글에 기록한다. 작업자는 OS, SDK, 런타임, 전원과 프로세스를 기록한다. 작업자는 실패와 누락을 포함한 원시 표본과 로그를 보존한다.
