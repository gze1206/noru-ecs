# Noru.Ecs 벤치

측정 전용 코드다. 라이브러리(`src/Noru.Ecs`)와 그 프로젝트 파일은 바꾸지 않는다. 최적화 설정은 여기 벤치 프로젝트에서만 켠다.
결과 해석과 수치는 [`docs/perf/`](../docs/perf/)에 있다.

| 경로 | 내용 |
|---|---|
| `Noru.Ecs.Bench.Scenarios/` | 공용 시나리오(이동, churn, 추가·제거, 1/2/4 query, sparse)와 단순 러너. 아래 세 하네스가 같은 코드를 쓴다 |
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

브라우저 드라이버만 따로: `cd bench/browser; bun install --frozen-lockfile; bun run run.ts [baseline aot ...]`.
환경 변수 `BENCH_QUICK=1`(N=1,000만), `BENCH_OUT=<폴더>`(결과 폴더), `BENCH_LOAD_ONLY=1`(로딩만), `BENCH_FILTER=<정규식>`(시나리오 이름), `BENCH_N=10000,100000`, `BENCH_SKIP_RENDER=1`, `BENCH_RENDER_BASE=1`(1단계의 두 렌더 경로만).
단순 러너도 `BENCH_FILTER`를 읽는다. `dotnet run -c Release --project bench/Noru.Ecs.Bench -- chunkstats`는 월드 모양별 구간 길이 분포를 출력한다.
스크립트는 `bench/mise.toml`의 dotnet(11.0.100)을 `mise which`로 찾는다. mise task 안의 PATH에서 시스템 dotnet이 먼저 잡히기 때문이다.

결과는 모두 무시되는 `artifacts/bench/` 아래에 쌓인다.

## 시나리오

모든 엔티티는 위치·속도·진영을 갖는다(4종 query와 그 비교만 Health 추가). 시간은 연산 1회 기준이다.

| 이름 | 1회의 의미 |
|---|---|
| `move/copyquery` | 이동 1프레임. `CopyQuery<Position,Velocity,Faction>`로 핸들을 모으고 `Get`으로 ref 갱신(README 권장 패턴) |
| `move/query` | 같은 이동을 `Query<...>`(결과 배열 할당)로 |
| `move/sparse-cap100000` | 용량 100,000에 생존 10,000을 고르게 남긴 월드에서 `move/copyquery` |
| `churn/10pct` | 생존 10% 파괴 + 같은 수 생성(초당 10% churn의 1초 분량, 슬롯 재사용과 세대 증가 포함) |
| `addremove/10pct` | 생존 10%에 Health 추가 후 제거 |
| `query{1,2,4}/{query,copyquery}` | 컴포넌트 1/2/4개 query 후 각 결과의 `Position.X` 읽기 |
| `move/{each,chunks}`, `query{1,2,4}/each`, `move/sparse-cap100000/each` | 2단계 직접 순회(`World.Each` 열거자, `Each().Chunks()` 구간) |
| `move/proto-visitor`, `move/proto-chunk` | 공개 API가 아닌 프로토타입(struct 방문자, 페이지 Span + 존재 마스크). 내부 저장소를 `InternalsVisibleTo`로 읽는다 |
| `move-<모양>/{copyquery,each,chunks,proto-visitor}` | 구간이 쪼개진 월드: `frag10/50/90`(진영 무작위 결손), `runL`(구간 길이 L 고정), `holes10`(무작위 10% 파괴), `churned`(churn 10회 직후). N=10k/100k |

BenchmarkDotNet에는 `AccessForms`(형태×월드 모양 비교), `ChunkDiag`(구간 루프 누적 변수 진단), `PohProbe`(POH 페이지 할당·순회)가 있다.
브라우저 렌더 경로에는 1단계의 `copy`/`view`에 더해 `Each` 시뮬레이션, `pinned`(POH 고정 배열 + JS 힙 뷰, 복사 없음), `pages`(값 페이지를 페이지마다 주소로 넘겨 그대로 그림, 프로토타입)가 있다.

## 주의

- BenchmarkDotNet 0.15.8은 .NET 11을 런타임으로 인식하지 못해 기본(별도 프로세스) 툴체인이 실패한다. `InProcessEmitToolchain`으로 돈다.
- 단순 러너는 샘플 하나가 최소 10ms가 되도록 Run을 묶고 1회 평균을 낸다. 백분위는 묶음 단위다. 브라우저 타이머 해상도 때문이다.
- Arch/Friflo는 수명 계약(세대 핸들 검증, 월드 귀속, 스냅샷 query)이 달라 같은 일을 하지 않는다. 순위가 아니라 참고 값이다.
