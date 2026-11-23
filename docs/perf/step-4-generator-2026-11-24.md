# Noru.Ecs 4단계: 소스 생성기 출력 성능 (2026-11-24)

`[EachSystem]` 생성기가 만든 `Run…`(A4 구간 루프 + 시스템 메서드 호출)이 손으로 쓴 A4 루프만큼 빠른지 쟀다. 사용법은 README [시스템 작성](../../README.md#시스템-작성), 적용 방법은 [`../source-generator.md`](../source-generator.md)에 있다.

## 결론

- **네이티브 JIT:** 생성 코드는 손으로 쓴 A4와 같은 속도다. 회차 사이 잡음(N=10k에서 ±10%) 안이다. 프로세스를 분리해 잰 최종 회차의 생성/손 비율은 0.95~1.08이고, 같은 방식의 앞 회차는 0.96~1.22였다. 두 루프의 Tier1 기계어는 안쪽 루프가 거의 같다(아래 [원인 분석](#원인-분석)).
- **NativeAOT:** 생성 코드가 손으로 쓴 A4보다 빠르거나 같다. 생성/손 비율은 N=10k에서 0.51~0.60, N=100k에서 0.91~1.11이다.
- **WASM AOT:** **측정 못 함.** `wasm-publish.ps1 -Variants aot` 발행 도중 시스템 메모리가 부족해 Claude Code가 프로세스를 강제로 멈췄다. 측정 스크립트(`bench/scripts/sysforms-wasm.sh`)는 준비돼 있다.
- **A1 대비:** 생성 코드는 A1(`Each` 열거자)보다 JIT에서 1.28~1.60배, NativeAOT에서 1.5~2.1배 빠르다(A1/손 비율 기준).
- **`AggressiveInlining`:** 붙이지 않는다. 이 시스템 본문은 특성 없이도 인라인되고(JIT 디스어셈블리로 확인), 붙인 변형(`sys-gen-ai`)은 측정에서 이득이 없었다(JIT 0.95~1.14, NativeAOT 0.58~1.03). 생성기는 사용자 메서드에 특성을 덧붙일 수 없으므로, 큰 본문에서 인라인이 안 되면 사용자가 직접 붙이도록 README에 적었다.
- **할당:** 모든 형태, 모든 플랫폼에서 0B/op다(러너의 `GC.GetAllocatedBytesForCurrentThread`, BenchmarkDotNet MemoryDiagnoser). 생성기 시험 `run-zero-allocation`도 `Run…` 5종 × 1,000회가 0B임을 확인한다.
- **AOT 호환:** 생성 코드에는 리플렉션이 없다(시험 `gen-no-reflection-in-output`). 생성 코드를 담은 `Noru.Ecs.Bench.Scenarios`(`IsTrimmable`, `IsAotCompatible`) 빌드 경고 0, NativeAOT 발행(`win-x64`) 경고 0이다. WASM AOT 발행 경고는 발행이 끝나지 않아 **확인 못 함**.

## 시나리오

모든 엔티티가 위치·속도·진영을 갖는 이동 1프레임(`bench/Noru.Ecs.Bench.Scenarios/GeneratedScenarios.cs`). 본문은 다섯 형태가 같다.

```csharp
[EachSystem]
static void MoveSystem(ref Position p, in Velocity v, in Faction f, float dt)
{
    float s = f.Id == 0 ? 0.5f : 1f;
    p.X += v.X * dt * s;
    p.Y += v.Y * dt * s;
}
```

| 이름 | 형태 |
|---|---|
| `sys-hand` | 손으로 쓴 A4. `foreach (chunk in Each<P,V,F>().Chunks())` + `for i`, 본문을 루프 안에 직접(`ref var p = ref ps[i]`, README·기존 `MoveWithChunks` 모양) |
| `sys-gen` | 생성된 `world.RunMoveSystem(dt)` |
| `sys-gen-ai` | 위와 같고 시스템 메서드에 `[MethodImpl(AggressiveInlining)]` |
| `sys-each` | A1. `foreach (row in Each<P,V,F>())` + 본문 직접 |
| `sys-hand-call` | 진단용. 손으로 쓴 A4 루프가 같은 정적 메서드를 `ref`/`in`으로 부른다(생성 루프 모양과 "메서드 호출" 비용을 가르기 위함) |

`dt`는 시나리오 필드에서 읽어 넘긴다(상수를 넘기면 인라인된 형태만 상수 접기를 한다). 체크섬은 측정 루프 밖에서 엔티티 하나의 위치를 읽는다. 모양: `dense`(모두 세 컴포넌트), `frag50`(진영 무작위 50% 결손), `run4`(슬롯 5개마다 하나 진영 결손). 아키타입 저장이라 `frag50`/`run4`도 일치 아키타입 하나의 긴 청크들이 된다.

## 측정 방법

- 단순 러너(`ScenarioRunner`, 샘플 30개 × 10ms 이상 묶음)를 **형태마다 별도 프로세스**로 돌리고 라운드마다 형태 순서를 돌렸다(`bench/scripts/sysforms.sh`, 5라운드). 표 값은 라운드별 평균의 중앙값이다(`bench/scripts/sysforms-summary.py`). 같은 프로세스에서 형태를 차례로 재면 앞 형태의 JIT·PGO·캐시 상태가 섞인다. 처음 BenchmarkDotNet(같은 프로세스, InProcessEmit)으로 쟀을 때 생성/손이 1.01~1.29로 나왔으나, 프로세스를 나누자 0.95~1.08이 되어 순서 영향이 섞여 있었다고 판단했다(BenchmarkDotNet 표도 아래에 남긴다).
- 기계: Windows 11 Pro 10.0.26200, x64, .NET SDK 11.0.100(.NET 11.0.0). NativeAOT는 VS 2022 Build Tools 개발자 환경에서 `IlcUseEnvironmentalTools=true`로 발행했다(`bench/scripts/aot.ps1` 주석과 같은 방식).
- 원자료: `artifacts/bench/gen/`(git 무시). JIT `jit/`, NativeAOT `aot/`, BenchmarkDotNet `bdn-jit.log`.

## 네이티브 JIT (CoreCLR, 프로세스 분리 5라운드)

| 모양 | N | 손 A4 (µs) | 생성 (µs) | 생성/손 | 생성+AI/손 | A1/손 | 손 루프+호출/손 | 할당 B/op |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| dense | 1,000 | 1.16 | 1.21 | 1.04 | 1.13 | 1.60 | 0.99 | 0 |
| dense | 10,000 | 13.42 | 13.28 | 0.99 | 1.06 | 1.46 | 1.05 | 0 |
| dense | 100,000 | 278.91 | 270.57 | 0.97 | 0.96 | 1.30 | 0.97 | 0 |
| frag50 | 10,000 | 5.29 | 5.70 | 1.08 | 1.14 | 1.51 | 1.09 | 0 |
| frag50 | 100,000 | 138.78 | 132.23 | 0.95 | 0.95 | 1.29 | 0.97 | 0 |
| run4 | 10,000 | 9.82 | 9.91 | 1.01 | 1.10 | 1.46 | 1.07 | 0 |
| run4 | 100,000 | 225.10 | 215.76 | 0.96 | 0.97 | 1.28 | 1.04 | 0 |

같은 방식의 앞 회차(`sys-hand-call` 추가 전, 5라운드)의 생성/손: dense 1.08 / 1.11 / 0.96, frag50 1.09 / 1.00, run4 1.22 / 0.99(N 순서 동일). N=10k처럼 데이터가 캐시에 들어가는 크기에서 회차 사이 차이가 ±10%를 넘는다. N=100k는 두 회차 모두 0.95~1.00이다.

### BenchmarkDotNet (같은 프로세스, 참고)

`dotnet run -c Release --project bench/Noru.Ecs.Bench -- --filter *SystemForms*`. 형태 순서가 고정이다(손 → 생성 → 생성+AI → A1).

| 모양 | N | 손 A4 | 생성 | 생성+AI | A1 | 할당 |
|---|---:|---:|---:|---:|---:|---:|
| dense | 10,000 | 11.48 µs | 1.29× | 1.19× | 1.57× | 0B |
| frag50 | 10,000 | 5.83 µs | 1.10× | 1.15× | 1.56× | 0B |
| run4 | 10,000 | 10.04 µs | 1.12× | 1.16× | 1.37× | 0B |
| dense | 100,000 | 275.85 µs | 1.07× | 1.04× | 1.41× | 0B |
| frag50 | 100,000 | 136.43 µs | 1.04× | 1.05× | 1.29× | 0B |
| run4 | 100,000 | 223.50 µs | 1.01× | 1.03× | 1.36× | 0B |

## NativeAOT (win-x64, 프로세스 분리 5라운드)

발행 경고 0, 실행 파일 2,433,024바이트.

| 모양 | N | 손 A4 (µs) | 생성 (µs) | 생성/손 | 생성+AI/손 | A1/손 | 손 루프+호출/손 | 할당 B/op |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| dense | 1,000 | 2.89 | 1.48 | 0.51 | 0.58 | 1.51 | 0.54 | 0 |
| dense | 10,000 | 32.40 | 19.60 | 0.60 | 0.65 | 1.76 | 0.60 | 0 |
| dense | 100,000 | 303.17 | 337.11 | 1.11 | 1.02 | 2.06 | 1.00 | 0 |
| frag50 | 10,000 | 13.94 | 7.21 | 0.52 | 0.60 | 1.75 | 0.50 | 0 |
| frag50 | 100,000 | 154.54 | 144.07 | 0.93 | 0.98 | 2.02 | 1.01 | 0 |
| run4 | 10,000 | 23.85 | 12.05 | 0.51 | 0.60 | 1.83 | 0.60 | 0 |
| run4 | 100,000 | 259.16 | 236.34 | 0.91 | 1.03 | 1.89 | 1.00 | 0 |

NativeAOT에서는 손으로 쓴 본문 루프가 생성 코드보다 느리다. 손 루프가 같은 메서드를 부르는 변형(`sys-hand-call`)이 생성 코드와 같은 수치라서, 느린 쪽은 생성기가 아니라 손 본문 모양이다. 손 본문은 `vs[i]`를 두 번 인덱싱하고, 메서드 호출 형태는 `in vs[i]`로 주소를 한 번 받는다. PGO가 없는 AOT 컴파일에서 이 차이가 범위 검사·재로드로 남는 것으로 추정하지만 NativeAOT 기계어로는 **확인하지 않았다**. dense 100k의 생성 1.11은 같은 생성 루프인 생성+AI(1.02)·손+호출(1.00)과 어긋나 잡음으로 본다.

## WASM AOT (브라우저)

**측정 못 함.** 이유: `bench/scripts/wasm-publish.ps1 -Variants aot`(Mono AOT + relink) 발행 중 시스템 메모리가 부족해 Claude Code가 백그라운드 프로세스를 강제 종료했다(2026-11-24). 발행 산출물이 없어 측정도, WASM 발행 경고 확인도 하지 못했다. 재현 절차:

```sh
pwsh -NoProfile -File bench/scripts/wasm-publish.ps1 -Variants aot     # 메모리 여유가 있을 때
bench/scripts/sysforms-wasm.sh 5 aot                                   # headless Edge, 형태마다 새 페이지
python bench/scripts/sysforms-summary.py artifacts/bench/wasm/gen-wasm
```

## 원인 분석

`DOTNET_JitDisasm='RunMoveSystem Hand MoveSystem'`으로 JIT Tier1 코드를 비교했다(dense N=10k).

- `MoveSystem`은 `AggressiveInlining` 없이 `RunMoveSystem` 안으로 인라인된다. 호출 비용은 없다.
- 두 함수 모두 JIT가 구간 루프를 복제해 범위 검사 없는 빠른 경로를 만든다. `Span` 인덱싱의 범위 검사는 빠른 경로에서 사라진다.
- 안쪽 루프의 차이는 생성 쪽이 `in`/`ref` 인자의 주소를 레지스터에 먼저 계산하는 명령 2개(`lea`, `add`)뿐이다. 손 쪽은 같은 주소를 메모리 피연산자 안에서 계산한다. 곱셈·덧셈·저장 명령 수는 같다.
- 그래서 JIT에서 남는 차이는 캐시에 들어가는 N에서도 잡음 크기이고, 메모리 대역폭이 지배하는 N=100k에서는 보이지 않는다. `AggressiveInlining`은 이 본문에서 바꿀 것이 없다. 인라인 예산을 넘는 큰 본문(JIT는 대략 IL 100바이트 안팎부터 인라인을 포기한다)에서는 호출이 남을 수 있으므로 README에 "큰 시스템 본문은 직접 `[MethodImpl(MethodImplOptions.AggressiveInlining)]`을 붙이고 재 보라"고 적었다. 큰 본문의 수치는 재지 않았다.

## 스케줄러 통합 제안(이번 범위 밖)

- `Scheduler.Add(Action<SystemContext>)`가 이미 있어 `scheduler.Add(ctx => ctx.World.RunMove(ctx.DeltaTime))`로 충분히 등록된다. 람다 캡처가 없으면 할당도 없다.
- 생성기가 `[EachSystem]`의 추가 인자를 `SystemContext`에서 채우는 오버로드(`float dt` ← `DeltaTime`, `CommandBuffer` ← `Commands`)를 더 만들면 `scheduler.Add(MoveSystems.RunMove)`처럼 메서드 그룹으로 등록할 수 있다. 이름 규칙(어떤 형식·이름을 컨텍스트에서 채울지)이 사용자 형태 결정이라 이번에는 만들지 않았다.
- 실행 순서·의존성 정렬을 생성기가 정하려면 읽기(`in`)·쓰기(`ref`) 정보를 모델에 이미 갖고 있으므로 충돌 그래프를 만들 수 있다. 스케줄러 단계 설계가 먼저다.
