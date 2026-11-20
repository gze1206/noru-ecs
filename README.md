# Noru.Ecs (초기 alpha)

클라이언트 표현 로직을 위한 독립 .NET ECS 기반이다. **production-ready가 아니며 브라우저 호스트는 포함하지 않는다.** 서버의 규칙 판정, 보간 시스템, 렌더러, 네트워크 codec은 구현하지 않았다.

## 제공 API

- world-local `Entity(Guid WorldId, int Index, uint Generation)` 및 fixed-capacity `World`.
- generation 소진 시 슬롯 폐기. stale/default/외부 world 핸들 검증.
- `Set<T>` upsert / `TryGet<T>` copy-out / `Has<T>` / by-ref `Get<T>` / `Remove<T>` (`T : unmanaged`).
- `Query<T>`, `Query<T1,T2>`, `Query<T1,T2,T3>` slot 오름차순 핸들 snapshot. 값 snapshot이 아니므로 반복 때 재확인.
- 할당 없는 `CopyQuery<T>`, `CopyQuery<T1,T2>`, `CopyQuery<T1,T2,T3>`(`Span<Entity>`에 prefix 기록, 매칭 총수 반환).
- owner-bound `CommandBuffer`: FIFO Create/Set/Remove/Destroy, 명시적 Flush 및 Applied/Skipped 보고서. `Create()`는 `PendingEntity` 토큰을 주고 Flush 뒤 `Resolve`로 실제 핸들을 얻는다.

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

## 게임 루프 사용 예

```csharp
using Noru.Ecs;
using var world = new World(capacity: 4096);
using var commands = world.CreateCommandBuffer();
var scratch = new Entity[4096];             // 한 번만 할당해 매 프레임 재사용한다

void Update(float dt)
{
    // 1) 이동: ref로 직접 고친다(Set 복사 없음)
    int n = world.CopyQuery<Position, Velocity>(scratch);
    foreach (var e in scratch.AsSpan(0, Math.Min(n, scratch.Length)))
    {
        ref var p = ref world.Get<Position>(e);
        var v = world.Get<Velocity>(e);
        p = new Position(p.X + v.X * dt, p.Y + v.Y * dt);
    }

    // 2) 반복 중 구조 변경은 버퍼에 기록한다
    n = world.CopyQuery<Lifetime>(scratch);
    foreach (var e in scratch.AsSpan(0, Math.Min(n, scratch.Length)))
    {
        ref var life = ref world.Get<Lifetime>(e);
        life = life with { Seconds = life.Seconds - dt };
        if (life.Seconds > 0) continue;
        commands.Destroy(e);
        var spark = commands.Create();      // 지연 생성: Flush 때 실제 엔티티가 된다
        if (world.TryGet<Position>(e, out var at)) commands.Set(spark, at);
        commands.Set(spark, new Lifetime(0.3f));
    }

    // 3) 프레임 끝에 한 번 적용한다
    FlushReport report = commands.Flush();
}

readonly record struct Position(float X, float Y);
readonly record struct Velocity(float X, float Y);
readonly record struct Lifetime(float Seconds);
```

- `CopyQuery` 결과는 핸들 스냅샷이다. 같은 프레임에 즉시(`world.Destroy`) 파괴했다면 이후 원소는 `world.Has`/`IsAlive`로 다시 확인한다. 버퍼에 기록한 변경은 Flush 전까지 월드에 보이지 않는다.
- `Get<T>`는 무효/다른 월드 핸들이면 `ArgumentException`, 컴포넌트가 없으면 `KeyNotFoundException`을 던진다. 있는지 모르면 `Has`나 `TryGet`을 쓴다.
- Flush 뒤 새 엔티티 핸들이 필요하면 `commands.Resolve(spark)`(`Entity?`)를 다음 Flush/Clear 전에 읽는다. Flush/Clear 뒤의 토큰을 다시 기록하거나 다른 버퍼 토큰을 쓰면 `ArgumentException`이다.

**by-ref 수명 경고:** `Get<T>`가 돌려준 `ref`는 저장 슬롯을 직접 가리킨다. 저장 배열은 월드 용량 크기로 고정이라 다른 엔티티·컴포넌트 추가로 재할당되지는 않는다. 하지만 그 엔티티의 `Remove`/`Destroy`, 그 변경을 담은 `Flush`, `World.Dispose` 뒤에는 무효다. 슬롯은 새 엔티티에 재사용되므로 남겨 둔 `ref`에 쓰면 **오류 없이 다른 엔티티 값을 바꾼다.** 필드나 컬렉션에 보관하지 말고 루프 한 번 안에서만 쓴다.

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

type별 capacity 크기의 managed 배열, O(capacity) query, `Query` 결과 배열/명령 객체 할당(`CopyQuery`와 `Get`은 할당 없음). sparse-set/SoA 최적화 아님. 4개 이상 component query, 시스템 scheduler/barrier enforcement, snapshot importer, renderer/interop/WASM·AOT는 미구현이다. 기존 TS ECS를 교체하지 않는다.

설계·검증 문서는 market-ccg 저장소의 `docs/ecs/`(`planning.md`, `design.md`, `implementation-plan.md`, `verification.md`)에 있다. 패키지에는 이 README만 포함한다.

최신 증분: `Has`, by-ref `Get`, 2·3 component `Query`/`CopyQuery`, `CommandBuffer` 지연 생성(`PendingEntity`, `Resolve`)을 추가했다. market-ccg 저장소의 `docs/ecs/general-purpose.md`(범용 방향)와 `docs/ecs/wasm-verification.md`(실제 WASM 샘플 결과)를 참조한다. `browser/`는 별도 실행 샘플이며 core NuGet에 포함되는 런타임/renderer가 아니다.

## 이력과 라이선스

- market-ccg 저장소의 `libraries/PresentationEcs`에서 이력을 보존해 분리했다. 작업명 PresentationEcs를 Noru.Ecs로 바꿨다(2026-11-21).
- 라이선스: 미정, 공개 전에 정한다. 공개 게시 시점과 NuGet ID 소유권도 아직 정하지 않았다.
