# GH-23 비교 측정 추가 계획

## 기기와 공통 규칙

기준 기기와 환경 기록은 [첫 계획](2026-12-15-gh-23-measurement-plan.md)을 따른다. 측정 직전 남은 물리 메모리가 8GiB 미만이면 측정을 시작하지 않는다. Docker와 WSL은 측정 중 실행하지 않는다. 작업자는 명령, 커밋, SDK·런타임, OS, 전원, 브라우저, 메모리와 실행 중인 사용자 프로세스를 기록한다.

각 비교는 측정 전에 같은 코드의 A/A를 군마다 별도 프로세스로 다섯 라운드 잰다. 순서는 A1, B1부터 A5, B5까지 번갈아 수행한다. 잡음 경계는 `abs(B군 중앙값 - A군 중앙값) / A군 중앙값`이다. 작업자는 원시 표본과 실패한 실행을 보존한다. 측정 결과가 없으면 미측정으로 기록한다.

시간 목표의 상한과 1.00의 차이보다 잡음 경계가 크면 ADR 0001에 따라 군마다 다섯 라운드를 더 잰다. 기존 목표와 별개로 A/A 경계가 5%를 넘으면 군마다 다섯 라운드를 한 번 더 잰다. 열 라운드 뒤에도 경계가 5%를 넘으면 작업자는 해당 결과를 판정 불가로 기록한다. 다른 이득과 회귀는 잡음 경계와 5% 가운데 큰 값을 넘어야 주장한다.

## Friflo 무작위 추가·제거

대상은 이 계획 커밋의 벤치 코드다. 같은 실행에서 `AddRemove10.Noru`와 `AddRemove10.Friflo_Ref`를 각각 잰다. 두 군은 같은 바이너리다. 각 군의 라운드는 별도 프로세스다. `AddRemove10`은 N=1,000·10,000·100,000을 실행한다. 판정에 필요한 N은 10,000과 100,000이다.

각 벤치는 BenchmarkDotNet 0.15.8 InProcessEmit의 예열 6회와 측정 20회를 쓴다. 상위 이상치 제거를 끈다. 각 프로세스의 Full JSON과 로그는 라운드별 디렉터리에 남긴다. Friflo 패키지는 프로젝트가 고정한 3.6.0을 쓴다. Noru와 Friflo의 수명 계약이 다르므로 값 해석은 `bench/README.md`의 제한을 따른다.

```powershell
foreach ($round in 1..5) {
    foreach ($group in 'A','B') {
        $memory = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
        if ($memory -lt 8388608) { throw "메모리 부족: $memory KiB" }
        mise exec dotnet@11 -- dotnet run -c Release --project bench/Noru.Ecs.Bench -- --filter '*AddRemove10.Noru*' '*AddRemove10.Friflo_Ref*' --outliers DontRemove --artifacts "artifacts/bench/gh-23/friflo/$group-$round"
        if ($LASTEXITCODE -ne 0) { throw "측정 실패: $group-$round" }
    }
}
```

작업자는 각 라운드에서 Noru 중앙값을 Friflo 중앙값으로 나눈다. 작업자는 이 비율의 군별 중앙값으로 A/A 잡음 경계를 구한다. 5%를 넘으면 위 규칙대로 A6·B6부터 A10·B10까지 같은 명령을 추가 실행한다. 실행이 실패하거나 원시 표본이 없으면 해당 비교는 미측정이다.

## 나머지 비교의 구현 준비

| 비교 | 실행 전 조건 | 상태 |
| --- | --- | --- |
| `Chunks` 대 구조체 배열 | 같은 초기 값·갱신·검증 결과를 가진 배열 비교 러너와 원시 표본 검사를 추가한다. | 실행기 없음 |
| 명령 버퍼 대 직접 `Set` | 10,000건의 추가 `Set`에서 준비와 초기화를 측정 밖으로 뺀 같은 입력 비교 러너를 추가한다. | 실행기 없음 |
| `Spawn` 대 기준선 커밋 | 기준 커밋의 동등한 코드와 현재 코드를 같은 실행에 넣는 비교 러너를 추가한다. | 실행기 없음 |
| NativeAOT | AOT 실행기에서 위 비교의 같은 입력과 원시 표본을 확인한다. | 비교 실행기 없음 |
| WASM AOT | 비교 실행기, 고정 Bun 1.4.4와 headless Edge 실행 환경을 확인한다. | 비교 실행기 없음 |

이 표는 실행이 가능한 측정의 사전 등록이 아니다. 작업자는 각 실행기를 구현하고 검증한다. 작업자는 정확한 명령과 대상 커밋을 이 계획에 추가한다. 작업자는 새 SHA-256을 PR에 기록한 뒤 측정한다.
