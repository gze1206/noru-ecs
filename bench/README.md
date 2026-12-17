# Noru.Ecs 벤치

벤치 디렉터리는 측정 전용 코드다. 벤치 작업은 라이브러리(`src/Noru.Ecs`)와 라이브러리 프로젝트 파일을 바꾸지 않는다. 최적화 설정은 벤치 프로젝트에서만 켠다.
결과 해석과 수치는 [`docs/perf/`](../docs/perf/)에 있다.

| 경로 | 내용 |
|---|---|
| `Noru.Ecs.Bench.Core/` | 시나리오 기반 클래스, 단순 러너 측정·JSON, 공용 컴포넌트 |
| `Noru.Ecs.Bench.Scenarios/` | 공용 시나리오(이동, churn, 추가·제거, 생성·파괴, 임의 접근, 1/2/4 query, sparse)와 단순 러너, 측정 도구(`chunksweep`, `memstats`). 아래 세 하네스가 같은 코드를 쓴다 |
| `Noru.Ecs.Bench/` | BenchmarkDotNet 0.15.8. Arch 2.1.0, Friflo 3.6.0 참고 값(`*_Ref`) 포함 |
| `Noru.Ecs.Bench.Wasm/` | 브라우저 WASM 호스트(`Microsoft.NET.Sdk.WebAssembly`). JSExport로 시나리오 러너와 렌더 경로를 연다 |
| `Noru.Ecs.Bench.Aot/` | 데스크톱 NativeAOT 콘솔. 같은 러너 |
| `browser/run.ts` | Playwright(headless Edge) 드라이버. 로딩 크기·시간, 시나리오, 렌더 경로(시뮬레이션/연동/렌더링)를 잰다 |
| `scripts/wasm-publish.ps1` | WASM 최적화 변형별 publish(baseline, aot, relink, invariant, trim-off, trim-partial, simd-off, all) |
| `scripts/native.ps1` | BenchmarkDotNet 또는 단순 러너(CoreCLR JIT) 실행 |
| `scripts/aot.ps1` | NativeAOT publish(경고·크기)와 실행 |

## 실행

필요: .NET SDK 11.0.100(`global.json`), `wasm-tools` 워크로드(AOT·relink 변형), bun 1.4.4, Microsoft Edge.

```powershell
mise trust bench/mise.toml               # 처음 한 번
mise -C bench run bench:native           # BenchmarkDotNet 전체(약 25분). 일부만: pwsh bench/scripts/native.ps1 -Task bdn --filter *Move*
mise -C bench run bench:runner           # 단순 러너, CoreCLR JIT
mise -C bench run bench:aot              # NativeAOT publish + 실행(Windows는 MSVC 개발자 환경 필요, scripts/aot.ps1 주석)
mise -C bench run bench:wasm             # WASM 변형 8개 publish + 브라우저 측정(약 30분)
mise -C bench run bench:wasm:load        # publish된 변형의 로딩 시간만(응답 본문 수집 없이 7회)
mise -C bench run bench:wasm:publish -- -Variants baseline,aot   # 일부 변형만 publish
```

브라우저 드라이버만 따로 실행하려면: `cd bench/browser; bun install --frozen-lockfile; bun run run.ts [baseline aot ...]`.
드라이버는 다음 환경 변수를 읽는다: `BENCH_QUICK=1`(N=1,000만), `BENCH_OUT=<폴더>`(결과 폴더), `BENCH_LOAD_ONLY=1`(로딩만), `BENCH_FILTER=<정규식>`(시나리오 이름), `BENCH_N=10000,100000`, `BENCH_SKIP_RENDER=1`, `BENCH_RENDER_BASE=1`(1단계의 두 렌더 경로만).
단순 러너도 `BENCH_FILTER`를 읽는다. `dotnet run -c Release --project bench/Noru.Ecs.Bench -- chunkstats`는 월드 모양별 구간 길이 분포를 낸다. `-- chunksweep [out.json]`은 청크 크기별 측정을 낸다. `-- memstats [out.json]`은 메모리를 낸다. `python bench/scripts/step3-compare.py <json...>`는 러너 JSON을 플랫폼별로 나란히 표로 만든다.
스크립트는 `bench/mise.toml`의 dotnet(11.0.100)을 `mise which`로 찾는다. mise task 안의 PATH에서는 시스템 dotnet이 먼저 잡히기 때문이다.

결과는 모두 git이 무시하는 `artifacts/bench/` 아래에 쌓인다.

### 사전에 수집한 쌍별 라운드 계산

`python bench/scripts/quality_decision.py <라운드.json>`은 이미 수집한 A/A와 A/B 결과로 잡음 경계와 후보·비교군 라운드 중앙값의 비율을 계산한다. 입력은 `target`, `initial_rounds`, `aa`, `ab`를 가진 JSON이며 `initial_rounds`는 사전 계획의 초기 라운드 수다. 각 배열 원소는 `order`(`AB` 또는 `BA`), `reference`, `candidate`를 가진다. 수치는 같은 단위의 양의 유한한 라운드 대표값이다. 각 배열은 다섯 쌍 이상이고 전체 프로세스 순서는 ABAB 또는 BABA여야 한다. 두 배열의 라운드 수는 같아야 하며 초기 계획 또는 그 두 배여야 한다.

출력의 `more_rounds`는 잡음 경계가 목표 여유보다 커서 라운드를 늘려야 함을 뜻한다. 두 배 라운드에서도 그렇다면 `inconclusive`다. `below_target`과 `above_target`은 입력 수치만 비교한 결과다. 도구는 실행하지 않은 측정을 만들지 않으며 원시 표본 출처, 사전 등록, 실행 환경, 두 시나리오의 동등성을 확인하지 않는다. 실제 판정에는 확정 계획과 원시 표본이 필요하다. [GH-29 측정 계획 초안](../docs/perf/GH-29-measurement-draft.md)은 아직 사전 등록이 아니다.

## 시나리오

모든 엔티티는 위치·속도·진영을 갖는다(4종 query와 4종 query의 비교만 Health 추가). 시간은 연산 1회 기준이다.

| 이름 | 1회의 의미 |
|---|---|
| `move/copyquery` | 이동 1프레임. `CopyQuery<Position,Velocity,Faction>`로 핸들을 모으고 `Get`으로 ref 갱신(README 권장 패턴) |
| `move/query` | 같은 이동을 `Query<...>`(결과 배열 할당)로 |
| `move/sparse-cap100000` | 용량 100,000에 생존 10,000을 고르게 남긴 월드에서 `move/copyquery` |
| `churn/10pct` | 생존 10% 파괴 + 같은 수 생성(초당 10% churn의 1초 분량, 슬롯 재사용과 세대 증가 포함) |
| `addremove/10pct` | 생존 10%에 Health 추가 후 제거 |
| `query{1,2,4}/{query,copyquery}` | 컴포넌트 1/2/4개 query 후 각 결과의 `Position.X` 읽기 |
| `move/{each,chunks}`, `query{1,2,4}/each`, `move/sparse-cap100000/each` | 2단계 직접 순회(`World.Each` 열거자, `Each().Chunks()` 구간) |
| `move/proto-visitor` | 공개 API가 아닌 struct 방문자 프로토타입(A2). 내부 저장소를 `InternalsVisibleTo`로 읽는다 |
| `move-<모양>/{copyquery,each,chunks,proto-visitor}` | 구간이 쪼개진 월드: `frag10/50/90`(진영 무작위 결손), `runL`(구간 길이 L 고정), `holes10`(무작위 10% 파괴), `churned`(churn 10회 직후), `mixed8`(무관한 컴포넌트 조합으로 일치 아키타입 8개). N=10k/100k |
| `churn/10pct-spawn`, `lifecycle/{createset,spawn,spawnset}` | 3단계 생성 경로 비교(`Create`+`Set`, `Spawn`, `Spawn(기본값)`+`Set`). lifecycle은 N개 생성 후 모두 파괴 |
| `access/{get3,tryget3,set1,has1,isalive}-{slot,shuffled}`, `access-frag50/get3-*` | 핸들 임의 접근(슬롯 순서 또는 무작위 순서) |

작업자는 3단계에서 이전 백엔드(커밋 `29c200c`의 타입별 저장소)를 벤치 전용 사본으로 두고 같은 시나리오를 나란히 쟀다. 작업자는 결과를 받아들인 뒤 사본을 지웠다. 이전 수치와 비교는 [`docs/perf/step-3-archetype-2026-11-24.md`](../docs/perf/step-3-archetype-2026-11-24.md)에 있다. 결과 JSON의 `backend` 필드는 형식 유지용으로 남았다(지금은 `archetype`뿐).

BenchmarkDotNet 벤치에는 `AccessForms`(형태×월드 모양 비교), `PohProbe`(POH 페이지 할당·순회)가 있다.
브라우저 렌더 경로에는 1단계의 `copy`/`view`에 더해 다음이 있다: `Each` 시뮬레이션, `pinned`(POH 고정 배열 + JS 힙 뷰, 복사 없음), `pages`(값 페이지를 페이지마다 주소로 넘겨 그대로 그림, 프로토타입).

## 주의

- BenchmarkDotNet 0.15.8은 .NET 11을 런타임으로 인식하지 못한다. 그래서 기본(별도 프로세스) 툴체인이 실패한다. 벤치는 `InProcessEmitToolchain`으로 돈다.
- 단순 러너는 샘플 하나가 최소 10ms가 되도록 Run을 묶고 1회 평균을 낸다. 백분위는 묶음 단위다. 묶음 실행은 브라우저 타이머 해상도 때문이다.
- Arch/Friflo는 수명 계약(세대 핸들 검증, 월드 귀속, 스냅샷 query)이 다르다. 그래서 Arch/Friflo는 같은 일을 하지 않는다. Arch/Friflo 값은 순위가 아니라 참고 값이다.
