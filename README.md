# Noru.Ecs (초기 alpha)

클라이언트 표현 로직을 위한 독립 .NET ECS 기반이다. **production-ready가 아니며 브라우저 호스트는 포함하지 않는다.** 서버의 규칙 판정, 보간 시스템, 렌더러, 네트워크 codec은 구현하지 않았다.

## 제공 API

- world-local `Entity(Guid WorldId, int Index, uint Generation)` 및 fixed-capacity `World`.
- generation 소진 시 슬롯 폐기. stale/default/외부 world 핸들 검증.
- `Set<T>` upsert / `TryGet<T>` copy-out / `Remove<T>` (`T : unmanaged`).
- `Query<T>` slot 오름차순 핸들 snapshot. 값 snapshot이 아니므로 반복 때 `TryGet`으로 재확인.
- owner-bound `CommandBuffer`: FIFO Set/Remove/Destroy, 명시적 Flush 및 Applied/Skipped 보고서. deferred create 없음.

```csharp
using Noru.Ecs;
using var world = new World(capacity: 1024);
var entity = world.Create();
world.Set(entity, new Position(1, 2));
using var commands = world.CreateCommandBuffer();
foreach (var e in world.Query<Position>())
    if (world.TryGet<Position>(e, out var p))
        commands.Set(e, p with { X = p.X + 1 });
FlushReport report = commands.Flush();
readonly record struct Position(float X, float Y);
```

World와 CommandBuffer 모두 단일 스레드 계약이며 별도 Dispose가 필요하다. `Flush`는 rollback 트랜잭션이 아니다. 부분 적용 예외 발생 시 전체 대기 명령을 비우고 호스트가 world를 재동기화해야 한다. `World.Dispose` 뒤 버퍼에서 허용하는 정리 연산은 `Dispose`뿐이다.

## 검증과 패키징

이 저장소 루트에서(`global.json`의 .NET SDK 11.0.100 필요):

```sh
dotnet run --project tests/ContractTests -c Release
dotnet pack src/Noru.Ecs -c Release -o artifacts
```

market-ccg에서 git submodule(`libraries/noru-ecs`)로 소비할 때는 그 저장소 루트에서 `mise run test:ecs`, `mise run pack:ecs`, `mise run test:ecs:compare`, `mise run test:ecs:browser`를 쓴다.

ContractTests는 외부 프레임워크 없는 실행형 assertion suite다. `dotnet test` 기반 테스트 탐색은 제공하지 않는다. package는 `0.1.0-alpha.1`, TFM `net11.0`으로 시작한다. 버전·명칭은 실험용이며 NuGet 공개 게시/라이선스/ID 소유권은 별도 결정이다. 생성된 nupkg가 NuGet 형식이라는 것과 외부 배포 준비가 끝났다는 것은 다르다.

## 현재 비용과 한계

type별 capacity 크기의 managed 배열, O(capacity) query, query 결과/명령 객체 할당. sparse-set/SoA/zero-allocation 최적화 아님. 다중 component query, 시스템 scheduler/barrier enforcement, snapshot importer, renderer/interop/WASM·AOT는 미구현이다. 기존 TS ECS를 교체하지 않는다.

설계·검증 문서는 market-ccg 저장소의 `docs/ecs/`(`planning.md`, `design.md`, `implementation-plan.md`, `verification.md`)에 있다. 패키지에는 이 README만 포함한다.

최신 증분: caller-owned `CopyQuery<T>(Span<Entity>)`, `Query<T1,T2>()` 교집합을 지원한다. market-ccg 저장소의 `docs/ecs/general-purpose.md`(범용 방향)와 `docs/ecs/wasm-verification.md`(실제 WASM 샘플 결과)를 참조한다. `browser/`는 별도 실행 샘플이며 core NuGet에 포함되는 런타임/renderer가 아니다.

## 이력과 라이선스

- market-ccg 저장소의 `libraries/PresentationEcs`에서 이력을 보존해 분리했다. 작업명 PresentationEcs를 Noru.Ecs로 바꿨다(2026-11-21).
- 라이선스: 미정, 공개 전에 정한다. 공개 게시 시점과 NuGet ID 소유권도 아직 정하지 않았다.
