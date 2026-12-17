# GH-23 명령 버퍼와 직접 Set 비교 계획

## 기기와 환경

기준 기기는 `DESKTOP-GOSNBHS`, AMD Ryzen 7 3700X, RAM 32GB, Windows 11 Pro다. 과거 측정과 같은 물리 기기인지는 **확실하지 않음**이다. 시작 직전 남은 물리 메모리가 8GiB 미만이면 측정을 미룬다. 작업자는 `powercfg /getactivescheme`과 Windows `GetSystemPowerStatus`의 `ACLineStatus`로 전원 계획과 AC 연결 상태를 기록한다. 작업자는 OS 빌드, SDK·런타임, Edge 버전과 사용자 프로세스 목록을 기록한다.

## 대상과 절차

- 대상 벤치 코드 커밋은 `ab3ea22`다. `CommandSetComparison`은 같은 입력에 추가 `Set` 10,000건을 직접 적용하거나 명령 버퍼에 기록한 뒤 `Flush`한다. 양쪽 결과는 벤치 계약 시험으로 확인한다. 이전 커밋의 실행은 벤치 클래스가 `sealed`여서 표본 없이 중단했다.
- 반복 시작 전 컴포넌트 제거와 버퍼 초기화는 `IterationSetup`에서 한다. BenchmarkDotNet은 이 경우 한 반복에 호출 한 번을 실행한다. 단일 반복의 잡음이 클 수 있으므로 A/A 경계를 확인한다.
- 같은 프로세스에서 각 방식의 중앙값을 구한다. `Buffered / Direct`가 라운드 비율이다. A와 B는 같은 코드다.
- 작업자는 별도 프로세스로 A1, B1부터 A5, B5까지 번갈아 실행한다. 각 벤치는 예열 6회와 측정 20회를 쓴다. 이상치는 제거하지 않는다.
- 작업자는 A·B의 라운드 비율 중앙값 차이를 A 중앙값으로 나눠 A/A 잡음 경계를 구한다. 경계가 5%를 넘으면 A6·B6부터 A10·B10까지 한 번 더 실행한다. 열 라운드 뒤에도 5%를 넘으면 판정 불가다.
- 목표 비율은 1.20 이하다. 잡음 경계가 5% 이하일 때만 작업자가 목표를 판정한다. 원시 표본, 실패, 누락과 이상치를 보존한다.

```powershell
foreach ($round in 1..5) {
    foreach ($group in 'A','B') {
        $memory = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
        if ($memory -lt 8388608) { throw "메모리 부족: $memory KiB" }
        mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- --filter '*CommandSetComparison*' --outliers DontRemove --artifacts "artifacts/bench/gh-23/command/retry/$group-$round"
        if ($LASTEXITCODE -ne 0) { throw "측정 실패: $group-$round" }
    }
}
```

작업자는 계획 파일의 SHA-256을 PR에 기록한 뒤 측정한다. 재측정은 같은 명령의 라운드 범위를 6..10으로 바꾼다. 작업자는 기준선 JSON과 `docs/perf/`에 환경, 라운드 중앙값, 잡음과 판정을 기록한다.
