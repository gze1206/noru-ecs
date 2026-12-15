# GH-23 배열과 청크 비교 계획

## 기기와 환경

기준 기기는 `DESKTOP-GOSNBHS`, AMD Ryzen 7 3700X, RAM 32GB, Windows 11 Pro다. 과거 측정과 같은 물리 기기인지는 **확실하지 않음**이다. 시작 직전 남은 물리 메모리가 8GiB 미만이면 측정을 미룬다. 작업자는 `powercfg /getactivescheme`으로 전원 계획을 기록한다. 작업자는 Windows `GetSystemPowerStatus`의 `ACLineStatus`로 AC 연결 상태를 기록한다. 작업자는 OS 빌드, SDK·런타임, Edge 버전과 사용자 프로세스 목록을 기록한다.

## 대상과 절차

- 대상 벤치 코드 커밋은 `dca7ad1`이다. 비교는 N=100,000의 `move/chunks`와 `move/array`다. 두 시나리오는 동일 시드와 갱신식을 쓴다.
- 같은 프로세스의 두 시나리오 중앙값으로 `chunks / array` 비율을 계산한다. 두 군 A·B는 동일한 코드다.
- 작업자는 별도 프로세스로 A1, B1부터 A5, B5까지 번갈아 실행한다. 각 시나리오는 예열 다섯 묶음 이상과 최소 300ms 뒤 30개 표본을 잰다. 러너 시작 예열은 최소 1초다.
- 작업자는 A·B의 비율 중앙값 차이를 A 중앙값으로 나눠 잡음 경계를 구한다. 5%를 넘으면 A6·B6부터 A10·B10까지 한 번 더 실행한다. 열 라운드 뒤에도 5%를 넘으면 판정 불가다.
- 작업자는 `artifacts/bench/gh-23/array/`에 각 라운드의 JSON을 별도 파일로 보존한다. 각 JSON의 `sampleTimesMs`가 원시 표본이다. 실패·누락·이상치를 지우지 않는다.
- 목표 비율은 1.10 이하다. 잡음 경계가 5% 이하일 때만 작업자가 목표를 판정한다.

```powershell
$env:BENCH_FILTER = '^(move/array|move/chunks)$'
$env:BENCH_N = '100000'
foreach ($round in 1..5) {
    foreach ($group in 'A','B') {
        $memory = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
        if ($memory -lt 8388608) { throw "메모리 부족: $memory KiB" }
        mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- runner "artifacts/bench/gh-23/array/$group-$round.json"
        if ($LASTEXITCODE -ne 0) { throw "측정 실패: $group-$round" }
    }
}
```

작업자는 계획 파일의 SHA-256을 PR에 기록한 뒤 측정한다. 재측정은 같은 명령의 라운드 범위를 6..10으로 바꾼다. 작업자는 기준선 JSON과 `docs/perf/`에 환경, 라운드 중앙값, 잡음과 판정을 기록한다.
