# Noru.Ecs (초기 alpha)

Noru.Ecs는 범용 소형 .NET ECS다. 우선순위는 **안정성 > 범용성 > 성능**이다. **production-ready가 아니며 브라우저 호스트는 포함하지 않는다.** 라이브러리는 규칙 판정, 보간, 렌더러, 네트워크 codec을 구현하지 않았다.

## 제공 API

전체 공개 표면은 [`docs/public-api.txt`](docs/public-api.txt)에 있다. 계약 테스트가 공개 표면 파일과 실제 표면을 비교한다. 그래서 표면이 바뀌면 테스트가 실패한다.

- world-local `Entity(int WorldId, int Index, uint Generation)` 및 성장형 용량 `World(capacity, maxGeneration, maxCapacity)`, 현재 슬롯 수 `Capacity`.
- 컴포넌트(`T : struct`, 참조 필드 허용): `Set<T>` upsert / `TryGet<T>` copy-out / `Has<T>` / by-ref `Get<T>` / `Remove<T>`. 저장은 아키타입 청크다(자세한 내용은 [아키타입 저장](#아키타입-저장) 절).
- 선언형 생성: `Spawn<T1>(c1)`~`Spawn<T1..T8>(c1..c8)`이 컴포넌트 묶음을 받아 아키타입을 한 번에 정하고 엔티티를 만든다. `Create()` 뒤 `Set`을 반복하면 `Set`마다 아키타입 이동(행 복사)이 일어난다. 그래서 사용자는 처음부터 가질 컴포넌트를 `Spawn`으로 준다.
- query(slot 오름차순 핸들 스냅샷): `Query<T>`~`Query<T1,T2,T3,T4>`, `QueryWithout<T,TExclude>`, `QueryWithout<T1,T2,TExclude>`, `QueryEntities()`. `QueryWithout`은 마지막 타입 인자가 제외 대상이다.
- 할당 없는 판: `CopyQuery<T>`~`CopyQuery<T1,T2,T3,T4>`, `CopyQueryWithout<T,TExclude>`, `CopyQueryWithout<T1,T2,TExclude>`, `CopyEntities`. 할당 없는 판은 `Span<Entity>`에 prefix만 기록하고 매칭 총수를 반환한다. 나머지 원소는 건드리지 않는다.
- 직접 순회(할당·복사 없음): `Each<T>`~`Each<T1,T2,T3,T4>`, `EachWithout<T,TExclude>`, `EachWithout<T1,T2,TExclude>`가 `EachQuery<...>`를 준다. `foreach (var row in world.Each<A,B>())`는 엔티티를 하나씩 돈다. `row.Item1`/`row.Item2`는 저장 슬롯의 `ref`이고 `row.Entity`는 핸들이다. `foreach (var chunk in world.Each<A,B>().Chunks())`는 같은 길이로 정렬된 `Span<A>`/`Span<B>` 구간(`chunk.Item1`, `chunk.Item2`, `chunk.Length`, `chunk.EntityAt(i)`)을 준다. 조건(포함 1~4개, 포함 1~2개 + 제외 1개, 중복·미등록 타입 규칙)과 결과 엔티티 집합은 같은 이름의 `Query`와 같다. 자세한 내용은 [직접 순회](#직접-순회-each) 절에 있다.
- 월드 리소스(타입당 하나, class/struct): `SetResource<T>` / `TryGetResource<T>` / `RemoveResource<T>`.
- owner-bound `CommandBuffer`: FIFO `Create`/`Spawn`/`Set`/`Remove`/`Destroy`, 명시적 `Flush`와 Applied/Skipped 보고서. `Create()`와 `Spawn(...)`은 `PendingEntity` 토큰을 준다. 사용자는 Flush 뒤 `Resolve`로 실제 핸들을 얻는다.
- 시스템과 스케줄러: 사용자는 `ISystem.Update(SystemContext)`나 `Action<SystemContext>`를 `Scheduler.Add`로 등록한다. `Scheduler.Update(dt)`는 한 프레임을 돈다. `SystemContext`는 `World`, 스케줄러 소유 `Commands`, `DeltaTime`을 준다.
- 이벤트(타입별, `T : struct`): `SendEvent<T>` / `ReadEvents<T>`(`ReadOnlySpan<T>`) / `AdvanceEvents`. 프레임 단위 이중 버퍼다.
- 시스템 작성(소스 생성기): 정적 메서드에 `[EachSystem]`을 붙이면 생성기가 `Run{이름}`을 만든다. `Run{이름}`은 `Each().Chunks()` 구간 루프로 시스템 메서드를 부른다. `ref`/`in` 매개변수는 컴포넌트, `Entity`는 핸들, 나머지는 호출 인자다. 자세한 내용은 [시스템 작성](#시스템-작성) 절에 있다.
- 월드 이미지: `[WorldImageComponent]`로 선언한 형식 목록을 생성하고 호출자가 제공한 배열에 저장·복원한다. 생성기는 참조 필드, 패딩 또는 알 수 없는 배치를 오류로 진단한다.

### 지원 타깃

패키지 대상 프레임워크: `net11.0`, `netstandard2.1`.

Unity에서는 패키지 또는 DLL 참조만 지원한다. C# 9 제한으로 소스 포함은 지원하지 않는다. **확실하지 않음** — 실제 Unity 호환성은 확인하지 못했다.

빌드는 `net11.0`(최신 .NET)과 `netstandard2.1`(.NET Core 3.0 이상, .NET 8 포함)을 함께 만든다. 공개 API와 동작은 두 타깃이 같다. `net11.0`은 BCL의 최신 API를 쓴다. `netstandard2.1`은 없는 API만 `#if`로 대체한다(`Guard`, `init` 폴리필). 저장과 순회는 두 타깃이 같은 코드다(`unsafe`·`MemoryMarshal`을 쓰지 않는다. `Unsafe`는 청크 행 수를 정할 때 컴포넌트 크기를 재는 `Unsafe.SizeOf<T>()`만 `net11.0`에서 쓴다. `netstandard2.1`은 `Marshal.SizeOf<T>()` 추정(실패하면 16바이트)으로 대신한다. 크기는 행 수 추정에만 쓰여 동작에는 영향이 없다). 라이브러리는 POH(`GC.AllocateArray(pinned: true)`)를 쓰지 않는다(근거: `docs/perf/step-1-2-2026-11-24.md`). Godot/Unity 같은 .NET 8 이하 호스트는 `netstandard2.1`을 쓴다.

- 두 타깃 모두 계약 테스트를 실행한다. 작업자는 `netstandard2.1`을 실제 .NET 8 런타임(Docker `sdk:8.0`)에서 `scripts/test-docker-net8.sh`로 확인했다(2·3단계에서는 Docker 대신 net8.0으로 빌드한 테스트를 설치된 .NET 8 런타임으로 돌려 확인했다). .NET 8 검증이 Dispose 뒤 이벤트 값이 풀리지 않던 문제를 잡아 고쳤다.
- `netstandard2.1` 산출물에서 `init` 마커 형식은 내부 폴리필이며 공개 API에 나타나지 않는다.
- 타깃을 지정해 테스트하려면 사용자는 `dotnet run --project tests/ContractTests -c Release -p:NoruEcsTfm=netstandard2.1`처럼 준다.
- Godot·Redot·Stride에서 실제로 참조되는지는 작업자가 확인하지 못했다.

### 안정 영역과 골격 영역

| 영역 | 상태 |
|---|---|
| 핸들 수명(세대, 월드 id, 은퇴), 컴포넌트 CRUD, 1~4 타입 query/CopyQuery, CommandBuffer FIFO·지연 생성, 용량 성장(2배, 최대 한도, 성장 뒤 ref 유지) | 안정. 계약·퍼즈·통합 테스트로 고정 |
| 직접 순회(`Each`/`EachWithout`, 엔티티 열거자와 `Chunks` 구간), 순회 중 구조 변경 예외 | 2단계에서 추가. 공개 형태는 열거자(A1)+구간(A4)으로 확정했다(방문자 형태는 벤치 프로토타입으로만 둔다) |
| 아키타입 저장(3단계), 선언형 생성 `Spawn`, 좁힌 ref 수명 계약 | 새로 추가. 계약 테스트·두 가지 차등 퍼즈(작은 청크 변형 포함)·저장 불변식 검사로 고정했다. shared·enableable 컴포넌트는 없다 |
| 제외 query(`QueryWithout`, 포함 1~2개·제외 1개), 전체 열거, 월드 리소스 | 골격만 있음. 퍼즈로 결과는 고정했지만 최소 형태이며 게임 요구에 따라 넓힐 수 있다 |
| 시스템/스케줄러(등록 순서 실행, 시스템 끝 Flush, 예외 전파), 이벤트(이중 버퍼) | 골격. 계약 테스트로 고정했지만 실제 게임에서 검증 전이다. 순서 지정·단계는 요구가 생기면 넓힌다 |
| 소스 생성기(`[EachSystem]` → `Run…`, 월드 이미지 타입 목록), 진단 NORU001~018 | 생성기 시험(출력·진단·증분성)과 실행 계약 시험으로 고정했다. 스케줄러 통합은 없다 |
| 성능 특성(아키타입 청크 순회, 이동 비용, 메모리) | 수치는 `docs/perf/step-3-archetype-2026-11-24.md`. 목표 수치는 아직 정하지 않았다 |
| shared·enableable 컴포넌트, 0바이트 태그 저장, 스키마 직렬화, 스레드 안전성, 5개 이상 타입 query, 제외 2개 이상 query | 제공하지 않음 |

## 게임 루프 사용 예

```csharp
using Noru.Ecs;
using var world = new World(capacity: 4096);   // 초기 용량. 넘치면 두 배씩(기본 최대 1,000,000) 늘어난다
using var scheduler = new Scheduler(world);

// 1) 이동: 직접 순회로 저장 슬롯을 ref로 고친다(핸들 버퍼·Get·복사 없음). Frozen은 제외한다
scheduler.Add(ctx =>
{
    foreach (var row in ctx.World.EachWithout<Position, Velocity, Frozen>())
    {
        ref var p = ref row.Item1;
        var v = row.Item2;
        p = new Position(p.X + v.X * ctx.DeltaTime, p.Y + v.Y * ctx.DeltaTime);
    }
});

// 2) 반복 중 구조 변경은 ctx.Commands에 기록한다. 이 시스템이 끝나면 스케줄러가 Flush한다
//    (Each 순회 중에 World.Create/Destroy/새 컴포넌트 Set/Remove를 바로 하면 다음 단계에서 InvalidOperationException이다)
scheduler.Add(ctx =>
{
    var w = ctx.World;
    foreach (var row in w.Each<Lifetime>())
    {
        ref var life = ref row.Item1;
        life = life with { Seconds = life.Seconds - ctx.DeltaTime };
        if (life.Seconds > 0) continue;
        var e = row.Entity;
        ctx.Commands.Destroy(e);
        w.SendEvent(new Expired(e));        // 다음 프레임에 모든 시스템이 한 번씩 본다(구조 변경 아님)
        // 지연 선언형 생성: Flush 때 두 컴포넌트를 가진 엔티티가 한 번에 생긴다(아키타입 이동 없음)
        if (w.TryGet<Position>(e, out var at)) ctx.Commands.Spawn(at, new Lifetime(0.3f));
    }
});

// 3) 앞 시스템의 Destroy/Create는 이미 적용돼 있다. 이벤트는 지난 프레임에 보낸 것이 보인다
int score = 0;
scheduler.Add(ctx =>
{
    foreach (var ev in ctx.World.ReadEvents<Expired>()) score++;
});

void Frame(float dt) => scheduler.Update(dt);

readonly record struct Position(float X, float Y);
readonly record struct Velocity(float X, float Y);
readonly record struct Lifetime(float Seconds);
readonly record struct Frozen;
readonly record struct Expired(Entity Entity);
```

- 구간 순회: `foreach (var c in w.Each<Position, Velocity>().Chunks()) { var ps = c.Item1; var vs = c.Item2; for (int i = 0; i < ps.Length; i++) ps[i] = ...; }`. 구간 하나가 아키타입 청크 하나다(16KiB 안팎, 수백 행). 그래서 일부 엔티티만 컴포넌트를 가진 월드에서도 구간이 짧게 쪼개지지 않는다. 구간 길이는 계약이 아니다. 사용자는 구간 안 누적값을 구간마다 지역 변수에 모은다(바깥 변수에 바로 더하면 JIT가 메모리에 두어 느려진다). 수치: `docs/perf/step-3-archetype-2026-11-24.md`.
- 생성: 사용자는 처음부터 가질 컴포넌트를 `world.Spawn(new Position(...), new Velocity(...))`(버퍼는 `commands.Spawn(...)`)로 준다. `Create()` 뒤 `Set`을 반복해도 결과는 같다. 그러나 `Set`마다 엔티티가 다른 아키타입으로 복사 이동한다.
- 핸들 스냅샷이 필요하면(순회 중 즉시 구조 변경, 정렬, 다음 프레임까지 보관) 사용자는 `CopyQuery`를 쓴다. 사용자는 버퍼를 한 번 할당해 재사용한다. 반환값이 길이보다 크면 사용자는 `world.Capacity` 크기로 버퍼를 다시 잡는다.
- `CopyQuery` 결과는 핸들 스냅샷이다. 같은 프레임에 즉시(`world.Destroy`) 파괴했다면 사용자는 이후 원소를 `world.Has`/`IsAlive`로 다시 확인한다. 버퍼에 기록한 변경은 Flush 전까지 월드에 보이지 않는다.
- 버퍼보다 매칭이 많으면 반환값이 길이보다 크다. 잘린 나머지가 필요하면 사용자는 더 큰 버퍼로 다시 부른다. 매칭 수는 `world.Capacity`를 넘지 않는다. 그래서 `world.Capacity` 크기로 잡은 버퍼에는 한 번에 들어간다.
- Flush 뒤 새 엔티티 핸들이 필요하면 사용자는 `Resolve(spark)`(`Entity?`)를 다음 Flush/Clear 전에 읽는다. 스케줄러 버퍼는 시스템 끝마다 Flush된다. 그래서 사용자는 다음 시스템에서 `ctx.Commands.Resolve`로 읽는다. 다음 Flush/Clear 뒤에도 새 엔티티 핸들을 읽어야 하면 사용자는 직접 만든 버퍼를 쓴다.
- 사용자는 스케줄러 없이 직접 루프를 돌려도 된다. 직접 루프에서 사용자는 `world.CreateCommandBuffer()`로 버퍼를 만들고 원하는 지점에서 `Flush`한다.

**사용 지침(아키타입 저장 기준).**
- **생성:** 사용자는 엔티티를 `Spawn` 계열(`world.Spawn(...)`, `commands.Spawn(...)`)로 만든다. `Create()` 뒤 `Set`을 반복하면 `Set`마다 아키타입 이동(행 복사)이 일어난다. 그래서 `Create()` 뒤 `Set` 반복은 권장하지 않는다.
- **핫패스 순회:** 매 프레임 도는 루프에는 A4 `Each(...).Chunks()`를 권장한다. 데스크톱 JIT의 조밀한 월드에서 A4는 A1 열거자(`foreach (var row in w.Each(...))`)보다 빠르다(N=10,000 조밀 월드에서 2배 이상).
- **켜고 끄는 상태:** 사용자는 자주 켜고 끄는 상태를 컴포넌트 추가·제거 대신 값 안의 플래그(`bool`, 비트)로 둔다. 추가·제거는 매번 아키타입 이동이다. enableable component는 범위에서 제외했다.
- **구조 변경 뒤 `ref`:** 구조 변경(새 컴포넌트를 추가하는 `Set`, `Remove`, `Destroy`, 구조 변경을 담은 `Flush`) 뒤에는 사용자가 `Get`으로 `ref`를 다시 얻는다. 자세한 내용은 by-ref 수명 경고에 있다.

근거 수치는 `docs/perf/step-3-archetype-2026-11-24.md`에 있다.

**by-ref 수명 경고(3단계에서 좁힘):** `Get<T>`가 돌려준 `ref`(`Each`의 `row.ItemK`, `chunk.ItemK` Span 포함)는 엔티티가 지금 있는 아키타입 청크의 행을 직접 가리킨다.
- **끊기지 않는 것:** 엔티티 생성(`Create`, `Spawn`, `Flush` 중 생성), 용량 성장, 이미 있는 컴포넌트의 `Set`(덮어쓰기), `ref`/`Span` 쓰기, 이벤트·리소스. 월드는 만든 청크를 옮기거나 다시 할당하지 않는다.
- **끊길 수 있는 것: 어느 엔티티든** 새 컴포넌트를 추가하는 `Set`, `Remove`, `Destroy`, 앞 변경을 담은 `Flush`, `RestoreWorldImage`, `World.Dispose`. `ref`가 가리키는 엔티티가 다른 아키타입으로 옮겨 갈 수 있다. 같은 아키타입의 다른 엔티티가 빠지면서 마지막 행이 빈자리로 옮겨 올 수도 있다(2단계까지는 `ref`가 가리키는 엔티티 자신의 `Remove`/`Destroy`만 `ref`를 끊었다).
- 끊긴 `ref`에 쓰면 **오류 없이 다른 엔티티 값이나 빈 행을 바꾼다.** 메모리 안전성은 깨지지 않는다(관리 배열).
- **안전한 패턴:** 구조 변경 뒤에는 사용자가 `Get`으로 `ref`를 다시 얻는다. 사용자는 `ref`를 필드나 컬렉션에 보관하지 않고 루프 한 번 안에서만 쓴다. `Each` 순회 중에는 구조 버전이 구조 변경을 막는다(다음 `MoveNext`에서 예외). 그래서 사용자는 변경을 `CommandBuffer`에 기록한다. 처음부터 가질 컴포넌트를 `Spawn`으로 주면 이동 자체가 줄어든다. 결정 기록: `docs/decisions/0000-ref-lifetime-narrowing.md`.

## 시스템 작성

소스 생성기(`Noru.Ecs.Generators`)는 `[EachSystem]`을 붙인 정적 메서드에서 `Each().Chunks()` 구간 루프(A4)를 만든다. 생성기는 컴파일 타임에만 코드를 생성하고 생성 코드에는 리플렉션이 없다. 붙이는 방법·엔진별 적용·디버깅은 [`docs/source-generator.md`](docs/source-generator.md)에 있다. 수치는 [`docs/perf/step-4-generator-2026-11-24.md`](docs/perf/step-4-generator-2026-11-24.md)에 있다.

```csharp
using System.Runtime.CompilerServices;
using Noru.Ecs;

public static partial class MoveSystems
{
    [EachSystem]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]          // 권장: WASM AOT에서 손으로 쓴 루프와 같은 속도가 된다(아래 성능)
    static void Move(ref Position p, in Velocity v, float dt)   // ref/in = 컴포넌트(쿼리), 나머지 = 호출자가 넘기는 인자
    {
        p.X += v.X * dt;
        p.Y += v.Y * dt;
    }

    [EachSystem(Without = typeof(Frozen))]                        // EachWithout<Lifetime, Frozen>
    static void Expire(Entity e, ref Lifetime life, float dt, CommandBuffer commands)
    {
        life = life with { Seconds = life.Seconds - dt };
        if (life.Seconds <= 0) commands.Destroy(e);              // 구조 변경은 버퍼에 기록한다
    }
}

// 호출: 스케줄러든 직접 루프든 평범한 메서드 호출이다
scheduler.Add(ctx => ctx.World.RunMove(ctx.DeltaTime));
scheduler.Add(ctx => ctx.World.RunExpire(ctx.DeltaTime, ctx.Commands));
```

생성 결과(같은 partial 클래스, 실제 출력을 줄여 옮김):

```csharp
internal static void RunMove(this global::Noru.Ecs.World world, float dt)
{
    foreach (var chunk in world.Each<global::Position, global::Velocity>().Chunks())
    {
        global::System.Span<global::Position> span1 = chunk.Item1;
        global::System.ReadOnlySpan<global::Velocity> span2 = chunk.Item2;
        for (int i = 0; i < span1.Length; i++)
        {
            Move(ref span1[i], in span2[i], dt);
        }
    }
}
```

### 지원 시그니처

| 매개변수 | 의미 | 규칙 |
|---|---|---|
| `ref T` | 컴포넌트, 읽기·쓰기(`Span<T>`의 i번째) | `T`는 struct(`Nullable<T>`·ref struct 제외). 컴포넌트는 1~4개, `Without`이 있으면 1~2개 |
| `in T` | 컴포넌트, 읽기 전용(`ReadOnlySpan<T>`) | 같음. 같은 타입을 두 번 쓰면 NORU005 |
| `Entity e`(값) | 현재 엔티티 핸들(`chunk.EntityAt(i)`) | 하나만. 위치는 어디든(컴포넌트 앞·사이·뒤) |
| 그 밖의 값 매개변수 | `Run…`의 매개변수로 같은 순서·이름·형식으로 전달(`float dt`, `CommandBuffer`, 설정 struct, 컬렉션 등) | 마지막 컴포넌트 뒤에만. 기본값·`params`는 옮기지 않는다 |

- 메서드: `static`, `void`, 제네릭 아님. 메서드를 담는 형식과 모든 바깥 형식은 `partial`이고 제네릭이 아닌 class·struct·record다.
- 생성 메서드 이름은 `Run{메서드 이름}`이다. 담는 형식이 최상위 비제네릭 `static class`면 생성 메서드는 `World` 확장 메서드(`world.RunMove(dt)`)다. 중첩 형식이나 static이 아닌 형식이면 생성 메서드는 일반 정적 메서드(`Outer.Inner.RunMove(world, dt)`)다. 접근성은 시스템 메서드가 `public`이면 `public`, 아니면 `internal`이다.
- 제외: `[EachSystem(Without = typeof(T))]` 하나. 조건이 `EachWithout<T1, TExclude>`/`EachWithout<T1, T2, TExclude>`와 같다. 그래서 제외는 1개, 컴포넌트는 2개까지다(제외 2개 이상 query는 라이브러리가 제공하지 않는다).
- 동작은 손으로 쓴 `Each().Chunks()` 루프와 같다. 순회 중 구조 변경 규칙(다음 구간에서 `InvalidOperationException`), ref 유효 기간, 폐기된 월드의 `ObjectDisposedException`, 결과 엔티티 집합이 그대로다. 시스템은 `CommandBuffer` 인자로 받은 버퍼에 구조 변경을 기록한다.
- 생성기는 같은 형식의 `[EachSystem]` 메서드를 생성 파일 하나(`<네임스페이스>.<형식>.EachSystems.g.cs`)에 모은다.

### 진단

진단 문구는 라이브러리 예외 메시지처럼 영어다. 생성기는 오류가 있는 메서드의 `Run…`을 만들지 않는다.

| 규칙 | 심각도 | 조건 |
|---|---|---|
| NORU001 | 오류 | 메서드가 static이 아님 |
| NORU002 | 오류 | 담는 형식이나 바깥 형식이 partial이 아님 |
| NORU003 | 오류 | 컴포넌트가 4개 초과(`Without`이 있으면 2개 초과) |
| NORU004 | 오류 | 컴포넌트 앞·사이의 값 매개변수(컴포넌트는 `ref`/`in`이어야 함), 또는 `out` 매개변수 |
| NORU005 | 오류 | 같은 컴포넌트 타입이 두 번 |
| NORU006 | 오류 | 반환 형식이 void가 아님 |
| NORU007 | 오류 | 컴포넌트(`ref`/`in`) 매개변수가 없음 |
| NORU008 | 오류 | 제네릭 메서드이거나 제네릭 형식 안에 있음 |
| NORU009 | 오류 | `Run{이름}`이 이미 있는 멤버나 같은 형식의 다른 시스템(오버로드)과 겹침 |
| NORU010 | 오류 | 컴포넌트나 `Without` 타입이 struct가 아님(class, `Nullable<T>`, ref struct 등) |
| NORU011 | 오류 | `Entity`를 `ref`/`in`으로 받거나 두 개 이상 받음 |
| NORU012 | 경고 | `Without` 타입이 컴포넌트에도 있음(결과가 항상 비어 있다). 코드는 생성한다 |
| NORU013 | 오류 | 인터페이스 안에 선언함 |
| NORU014 | 오류 | 월드 이미지 컴포넌트에 참조 필드가 있음 |
| NORU015 | 오류 | 월드 이미지 컴포넌트에 패딩이 있음 |
| NORU016 | 오류 | 월드 이미지 컴포넌트의 배치를 알 수 없음 |
| NORU017 | 오류 | 월드 이미지 목록을 최상위 비제네릭 static partial 클래스에 선언하지 않음 |
| NORU018 | 오류 | 월드 이미지 목록의 안정 이름이 비었거나 이름·타입이 중복됨 |

### 성능

다음 표는 같은 이동 시스템(위치·속도·진영)을 손으로 쓴 A4, 생성 `Run…`, A1으로 돈 1프레임 시간 비율이다(손 A4 = 1.00, 낮을수록 빠름). 각 값은 형태마다 별도 프로세스 5라운드의 중앙값이다. 할당은 모든 경우 0B다. 표 전체와 방법은 [성능 보고서](docs/perf/step-4-generator-2026-11-24.md)에 있다.

| 플랫폼 | 모양 | N=10k 생성 / A1 | N=100k 생성 / A1 |
|---|---|---|---|
| 네이티브 JIT | dense | 0.99 / 1.46 | 0.97 / 1.30 |
| 네이티브 JIT | frag50 | 1.08 / 1.51 | 0.95 / 1.29 |
| 네이티브 JIT | run4 | 1.01 / 1.46 | 0.96 / 1.28 |
| NativeAOT | dense | 0.60 / 1.76 | 1.11 / 2.06 |
| NativeAOT | frag50 | 0.52 / 1.75 | 0.93 / 2.02 |
| NativeAOT | run4 | 0.51 / 1.83 | 0.91 / 1.89 |
| WASM AOT | dense | 1.10 (특성 붙임 1.02) / 8.98 | 1.04 (1.01) / 8.63 |
| WASM AOT | frag50 | 1.06 (1.03) / 8.79 | 1.05 (1.00) / 8.35 |
| WASM AOT | run4 | 1.06 (1.04) / 8.91 | 1.08 (1.02) / 8.82 |

- JIT에서 생성 코드와 손 A4는 회차 사이 잡음(N=10k에서 ±10%) 안에서 같다. 시스템 메서드는 특성 없이도 인라인된다. 안쪽 루프 기계어도 거의 같다. NativeAOT에서는 생성 코드가 손으로 쓴 본문 루프보다 빠르거나 같다.
- **WASM AOT에서는 시스템 메서드에 `[MethodImpl(MethodImplOptions.AggressiveInlining)]`을 붙인다.** 붙이지 않으면 생성 코드는 손 A4보다 4~10% 느리다. 붙이면 차이가 0~4%로 같아진다(괄호 값). JIT·NativeAOT에서는 붙여도 차이가 잡음 안이라 손해가 없다. 생성기는 사용자가 쓴 메서드에 특성을 덧붙일 수 없다. 그래서 사용자가 직접 붙인다.

### 엔진별 적용 요약

| 환경 | 방법 | 상태 |
|---|---|---|
| 일반 .NET | `PackageReference Include="Noru.Ecs"`(패키지의 `analyzers/dotnet/cs/`) 또는 소스 참조 시 `<ProjectReference Include=".../Noru.Ecs.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />` | 확인함 |
| Unity 6 | 생성기 DLL을 `Assets` 아래에 두고 Any Platform·Editor·Standalone을 끄고 라벨 `RoslynAnalyzer`. asmdef 안이면 그 어셈블리에만 적용 | 공식 문서로 확인, 실제 Unity에서는 확인 못 함 |
| Unity 2022.3 이하 | 지원 못 함(Roslyn 3.8 요구, 생성기는 4.3) | 공식 문서로 확인 |
| Godot 4 / Stride / MonoGame | csproj에 일반 .NET과 같은 방식 | 각 엔진 문서로 csproj·NuGet 사용까지만 확인. 엔진 빌드에서는 확인 못 함 |

생성 파일을 보려면 사용자는 csproj에 `<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>`를 넣는다. 생성 파일은 `obj/<구성>/<TFM>/generated/Noru.Ecs.Generators/…/<형식>.EachSystems.g.cs`에 생긴다. 자세한 것은 [`docs/source-generator.md`](docs/source-generator.md)에 있다.

### 한계

- 스케줄러 통합(자동 등록·순서)은 없다. 사용자는 `Run…`을 직접 부르거나 `scheduler.Add(ctx => ctx.World.RunX(...))`로 등록한다.
- 쿼리 한계는 라이브러리와 같다: 컴포넌트 4개, 제외 1개(제외가 있으면 컴포넌트 2개). 생성기는 선택적 컴포넌트(`Has`로 분기)와 여러 쿼리를 한 시스템에서 도는 형태를 지원하지 않는다. 사용자는 선택적 컴포넌트나 여러 쿼리가 필요한 시스템에 `Each`/`Chunks`를 손으로 쓴다.
- 생성기는 구간 단위 코드(구간마다 지역 누적 후 합치기, 구간 전체 SIMD 처리)를 만들 수 없다. 생성 루프는 엔티티마다 시스템 메서드를 한 번 부른다.
- 생성기는 추가 인자의 기본값·`params`·`scoped`를 옮기지 않는다. 마지막 컴포넌트 뒤의 값 struct는 컴포넌트가 아니라 추가 인자가 된다(호출부에서 인자 누락 오류로 드러난다).
- 서로 다른 static class에 같은 이름·같은 매개변수의 시스템이 있으면 두 확장 메서드가 호출부에서 모호해질 수 있다(생성기는 형식 사이 충돌을 검사하지 않는다). 사용자는 클래스 이름으로 부르면(`MoveSystems.RunMove(world, dt)`) 된다.
- Unity 2022.3 이하(Roslyn 3.8)에서는 생성기가 로드되지 않는다.

## 보장과 계약

### 핸들 수명

- 핸들은 `(WorldId, Index, Generation)`이다. 슬롯 첫 발급 세대는 1이다. 세대는 파괴할 때마다 1 증가한다. 같은 월드에 이미지를 복원하면 저장 뒤 발급했던 핸들을 다시 발급할 수 있다. 호출자는 복원 전에 저장 뒤 얻은 핸들을 모두 버린다.
- 월드 번호와 명령 버퍼 번호는 프로세스 안에서만 유효한 정수다. 0은 발급하지 않으며 프로세스를 다시 시작하면 번호가 재사용될 수 있다. `int.MaxValue`를 넘긴 번호는 음수가 되므로 유효성을 `WorldId > 0`으로 판단하지 않는다. 한 프로세스에서 번호 공간을 모두 소진하면 새 월드 또는 버퍼 생성이 `InvalidOperationException`을 던진다.
- 세대가 `maxGeneration`에 도달한 슬롯은 파괴 뒤 영구 은퇴한다. 세대는 되돌아가지(wrap) 않는다. 월드는 은퇴한 슬롯을 재사용하지 않는다. 남은 슬롯이 없으면 월드는 "용량" 절의 성장 규칙을 따른다.
- `IsAlive`는 같은 월드, 범위 안 슬롯, 살아 있음, 같은 세대일 때만 true다. `IsAlive`는 `default(Entity)`, 다른 월드 핸들, 파괴된(stale) 핸들을 모두 거부한다.
- 슬롯 배정 순서는 계약이 아니다. query 결과의 slot 오름차순은 계약이다.

### 구조 고정 병렬 순회

`ParallelEach<T>(job, executor)`는 포함 타입 하나와 일치하는 청크를 작업 단위로 나눈다. 기본 실행기는 순차 실행이며 사용자는 `IParallelExecutor`로 실행기를 넘길 수 있다. 실행기는 각 작업 번호를 정확히 한 번 호출하고 모든 작업이 끝난 뒤 반환해야 한다. 작업 문맥 `ParallelChunk<T>`는 청크의 `Items`와 `EntityAt`, 읽기 조회 및 작업 전용 명령 기록을 제공한다. 포함 타입은 다른 작업이 쓸 수 있으므로 문맥의 `TryGet<T>`는 거부한다.

순회 중에는 소유 스레드를 포함한 모든 스레드에서 월드, 명령 버퍼와 스케줄러의 공개 연산을 호출할 수 없다. 작업별 명령은 모든 작업이 끝난 뒤 작업 번호 순서로 적용한다. 작업이 실패하면 기록한 명령은 버리지만 이미 청크에 직접 쓴 값은 되돌리지 않는다. 명령 적용 중 예외가 나면 이미 적용한 명령은 남는다.

### 월드 이미지

호출자는 `[WorldImageComponent(typeof(Position), "position")]`처럼 안정 이름과 컴포넌트 형식을 정적 partial 클래스에 선언한다. 생성된 `CreateWorldImageTypes()`는 같은 목록을 저장과 복원에 사용할 타입 목록을 만든다. 세 번째 인자가 `false`인 항목은 값 대신 구성만 저장하며 복원한 값은 기본값이다.

호출자는 `WorldImageType.Create<T>`로 목록을 직접 조립하지 않는다. `Create<T>`는 생성 코드가 호출하는 공장 메서드이며 런타임에 패딩을 검사하지 않는다.

호출자는 `WorldImageSize(types)` 크기의 배열을 마련하고 `SaveWorldImage(types, bytes)`를 호출한다. `RestoreWorldImage(types, bytes)`는 원본 월드에 복원하고, `World.FromWorldImage(types, bytes)`는 새 월드를 만든다. 새 월드에서 원본 핸들을 사용하려면 `ConvertWorldImageEntity(handle)`로 변환한다. 다른 월드의 핸들은 변환하지 않는다. 컴포넌트 안의 핸들 필드 변환과 리소스·이벤트 저장은 호출자가 맡는다.

생성기는 ECS가 관리하는 12바이트 `Entity`를 컴포넌트 필드로 허용한다. 같은 월드에 복원하면 필드에 저장한 핸들은 그대로 유효하다. 생성기는 그 밖의 다른 어셈블리 구조체 필드를 알 수 없는 배치로 거부한다.

이미지는 리틀 엔디언 타깃에서만 지원한다. 목록 밖 컴포넌트가 있으면 저장은 배열을 수정하지 않고 `ArgumentException`을 던진다. 같은 구성을 재사용하는 정상 상태의 저장과 복원은 할당하지 않는다.

### 용량

- `new World(capacity = 1024, maxGeneration = uint.MaxValue, maxCapacity = 1_000_000)`. `capacity`는 처음 할당하는 슬롯 수(1~1,000,000)다. `maxCapacity`는 성장 상한(`capacity` 이상 1,000,000 이하)이다. 범위를 벗어나면 생성자는 `ArgumentOutOfRangeException`을 던진다. `maxCapacity == capacity`면 예전처럼 고정 용량이다.
- `Create`(직접이든 `Flush` 중이든)가 재사용할 빈 슬롯을 찾지 못하면 월드는 용량을 `min(2 × Capacity, maxCapacity)`로 늘린 뒤 생성한다. 이미 `maxCapacity`이고 빈 슬롯(은퇴 제외)이 없으면 월드는 상태를 바꾸지 않고 `InvalidOperationException`을 던진다. 용량은 줄지 않는다. (판단: 기본은 성장 허용이다. 9일 잼에서 "슬롯 부족" 크래시가 메모리 상한보다 더 흔한 실패였다. 1,000,000 상한은 예전 고정 상한을 그대로 썼다.)
- **성장은 아무것도 무효화하지 않는다.** 기존 핸들, 컴포넌트 값, `Get<T>`로 받은 `ref`, query 스냅샷 배열은 성장 뒤에도 그대로 유효하다. 성장은 슬롯 표(세대, 슬롯 → 청크·행)만 늘린다. 성장은 컴포넌트 값이 있는 청크를 건드리지 않는다. (판단: 성장 시 ref가 조용히 끊기는 것보다 무효화 없는 성장이 안전해서 골랐다.)
- 성장 뒤에는 `CopyQuery*`에 넘기던 버퍼가 작을 수 있다. 반환값이 길이보다 크면 사용자는 `Capacity` 크기로 버퍼를 다시 잡는다.

### 메서드별 거부 방식

| 메서드 | 무효/다른 월드/stale 핸들 | 컴포넌트 부재 |
|---|---|---|
| `IsAlive`, `Has<T>` | false | false |
| `TryGet<T>` | false와 기본값 | false와 기본값 |
| `Remove<T>`, `Destroy` | false | false(`Remove`) |
| `Set<T>` | `ArgumentException` | 추가 |
| `Get<T>` (ref) | `ArgumentException` | `KeyNotFoundException` |
| `CommandBuffer.Set/Remove/Destroy(Entity)` | 기록은 받고 Flush에서 Skipped | `Remove`는 Skipped |
| `CommandBuffer.Set/Remove/Destroy(PendingEntity)` | 다른 버퍼, Clear/Flush 이전 배치, 기본값 토큰이면 즉시 `ArgumentException`. 같은 배치에서 먼저 파괴됐으면 Flush에서 Skipped | `Remove`는 Skipped |
| `CommandBuffer.Resolve` | 해석할 수 없으면 null | - |
| `SetResource<T>` | null 값이면 `ArgumentNullException` | - |
| `TryGetResource<T>`, `RemoveResource<T>` | - | false |

- `World.IsDisposed`는 폐기 전에는 `false`, 폐기 뒤에는 `true`다. `World.Dispose` 뒤에는 나머지 월드 연산과 폐기된 월드의 버퍼 연산이 `ObjectDisposedException`을 던진다. 버퍼에서 허용하는 정리 연산은 `Dispose`뿐이다. 반복 `Dispose`는 안전하다.
- 실패한 호출은 다른 엔티티의 슬롯을 바꾸지 않는다. 실패한 호출은 다른 엔티티 슬롯의 `ref`를 돌려주지 않는다.
- 제거·파괴·`Clear`·`Dispose` 뒤 컴포넌트와 대기 값의 참조는 저장소에 남지 않는다. 재사용 슬롯은 이전 엔티티 값을 노출하지 않는다.

### CommandBuffer

- 버퍼는 기록 순서(FIFO)대로 적용한다. `Create`는 Applied 1건이다. `FlushReport.Applied + Skipped`는 대기 명령 수와 같다(예외로 중단된 경우 제외).
- `Flush`는 rollback 트랜잭션이 아니다. 예외(예: `Create` 중 `maxCapacity` 소진)가 나면 그때까지 적용한 명령은 남는다. 버퍼는 대기 명령을 모두 비운다. 호스트가 월드를 재동기화해야 한다.
- 사용자는 월드마다 버퍼를 여러 개 만들 수 있다. 버퍼는 서로 독립이다. 호출자가 버퍼를 `Dispose`해야 한다.

### query 조합

- 태그(필드 없는 struct, 예: `readonly record struct Frozen;`)는 일반 컴포넌트와 같은 규칙으로 동작한다. 계약 테스트가 태그의 `Set`/`Has`/`Get`/`Remove`, `Spawn`, 모든 query, 버퍼 기록, 이벤트, 리소스를 확인했다. 태그도 아키타입을 나눈다. 그래서 `EachWithout<..., Frozen>` 같은 제외는 아키타입 단위로 걸러진다(엔티티마다 검사하지 않음). 태그는 C#에서 크기 1바이트다. 그래서 아키타입마다 1바이트 열을 둔다. 라이브러리는 0바이트 태그 전용 저장을 하지 않는다(필드 없는 struct를 가려내려면 리플렉션이 필요해 trim·AOT 분석 대상이 늘어난다).
- 같은 타입 인자를 반복하면 더 적은 타입 query와 같다(`Query<A,A,B,B>` = `Query<A,B>`). 제외 타입이 포함 타입과 같으면 결과는 항상 비어 있다. 한 번도 저장하지 않은 타입을 포함하면 결과는 비어 있다. 한 번도 저장하지 않은 타입을 제외하면 query는 아무것도 거르지 않는다.
- 월드는 query마다 일치 아키타입 목록을 캐시한다. 새 아키타입이 생기면 월드는 다음 query 때 새 아키타입만 더 검사한다. `Query`/`CopyQuery`/`QueryEntities`는 일치 아키타입의 슬롯을 비트 집합에 표시해 slot 오름차순 계약을 지킨다(정렬 없음, O(매칭 + 용량/64)).
- 지원 조합: 포함 1~4개, 또는 포함 1~2개 + 제외 1개. 다른 조합(예: 포함 3개 + 제외, 제외 2개)은 사용자가 가장 가까운 query 결과를 `Has<T>`로 거른다. (판단: 필터 builder 같은 새 타입 없이 오버로드 두 개만 더하는 안이 최소다. 제외는 항상 마지막 타입 인자라는 한 규칙으로 읽는다.)

### 반복 중 구조 변경

- `Query`/`CopyQuery` 결과는 스냅샷이다. 그래서 반복 중 즉시 `Create`/`Destroy`/`Set`/`Remove`를 해도 예외는 나지 않는다. 대신 이미 받은 핸들은 낡았을 수 있다. 사용자는 `Has`/`IsAlive`/`TryGet`으로 재확인한다.
- `Each` 순회(열거자와 `Chunks`)는 스냅샷이 아니라 저장소를 직접 본다. 그래서 라이브러리는 순회 중 구조 변경을 금지한다. 자세한 내용은 [직접 순회](#직접-순회-each) 절에 있다.
- 권장 방식은 다음과 같다: 사용자는 반복 중 변경을 `CommandBuffer`에 기록하고 프레임 끝(스케줄러는 시스템 끝)에 `Flush`한다. `Flush`가 순회 사이의 barrier다.

### 직접 순회 (`Each`)

- `world.Each<T1..T4>()`, `world.EachWithout<T,TExclude>()`, `world.EachWithout<T1,T2,TExclude>()`는 `EachQuery<...>`(readonly struct)를 준다. 일치 아키타입 갱신과 구조 버전 기록은 열거를 시작할 때 한다. 그래서 사용자는 query 값을 필드에 두고 매 프레임 다시 써도 된다. 폐기된 월드면 `Each*` 호출과 열거 시작이 `ObjectDisposedException`을 던진다.
- `foreach (var row in q)`: `row.Item1..ItemN`은 저장 슬롯의 `ref`, `row.Entity`는 현재 핸들이다. `foreach (var chunk in q.Chunks())`: `chunk.Item1..ItemN`은 길이 `chunk.Length`로 정렬된 `Span`이다. i번째 원소가 `chunk.EntityAt(i)`의 저장 칸이다(범위 밖이면 `ArgumentOutOfRangeException`). 구간 길이(1 이상)와 구간 경계는 계약이 아니다. 지금은 아키타입 청크 하나가 구간 하나다.
- 결과 엔티티 집합은 같은 조건의 `Query`/`QueryWithout`과 같다(계약 테스트·퍼즈로 대조). 순서는 계약이 아니다(지금은 아키타입, 청크, 행 순서. 2단계까지는 slot 오름차순이었다). 같은 타입을 반복하면 두 `Item`이 같은 슬롯이다. 미등록 타입 포함은 빈 결과다. 미등록 타입 제외는 거르지 않는다. 제외가 포함과 같으면 빈 결과다.
- **구조 버전:** 월드는 다음 연산마다 구조 버전을 올린다: `Create`, `Spawn`, 성공한 `Destroy`, 없던 컴포넌트를 추가하는 `Set`, 성공한 `Remove`, `RestoreWorldImage`, `Dispose`, 앞 연산들을 적용하는 `CommandBuffer.Flush`. 열거자는 시작 때 버전을 기록하고 매 `MoveNext`에서 비교한다. 버전이 달라졌으면 열거자는 `InvalidOperationException`(월드가 폐기됐으면 `ObjectDisposedException`)을 던진다. 변경 자체는 이미 적용돼 있다. 다음은 구조 변경이 아니다: 이미 있는 컴포넌트를 `Set`으로 덮어쓰기, `ref`/`Span` 쓰기, 실패한 `Remove`/`Destroy`, 버퍼 기록, 이벤트·리소스.
- **ref·Span 유효 기간:** 사용자는 `row`의 `ref`와 `chunk`의 `Span`을 다음 `MoveNext` 전까지만 쓴다. 구간 안을 도는 동안 구조 변경을 하면 현재 구간의 나머지 원소는 다른 엔티티로 바뀌었거나 빈 행일 수 있다(예외는 다음 `MoveNext`에서 난다). 메모리 안전성은 깨지지 않는다(순회자가 청크 배열 참조를 들고 있고 월드는 배열을 옮기지 않는다).
- **할당:** 열거 시작과 순회는 관리 힙에 할당하지 않는다(`GC.GetAllocatedBytesForCurrentThread` 계약 테스트, BenchmarkDotNet MemoryDiagnoser 0B). 열거자·행·구간은 `ref struct`다. 그래서 사용자는 열거자·행·구간을 필드에 보관할 수 없다.

### 아키타입 저장

- **모델:** 같은 컴포넌트 집합(아키타입)을 가진 엔티티는 아키타입의 청크에 빽빽하게 모인다. 청크는 컴포넌트 타입별 배열(열)과 엔티티 핸들(슬롯 번호, 세대) 배열을 가진다. 행 i는 모든 열에서 같은 엔티티다. 청크 목표 크기는 16KiB(행 수 = 16KiB / (컴포넌트 크기 합 + 8))다. 아키타입의 첫 청크는 8행에서 시작한다. 청크는 청크마다 두 배로 늘어 목표 크기에서 멈춘다(엔티티가 적은 아키타입의 낭비를 줄임). 작업자는 두 값을 측정으로 정했다.
- **핸들 조회:** 월드는 슬롯 번호 → (청크, 행) 간접 참조 표 하나를 둔다. `Entity`의 형태(월드 ID, 인덱스, 세대)와 세대 계약(죽은 핸들 거부, 슬롯 재사용 순서 비계약, 최대 세대 은퇴)은 바뀌지 않았다.
- **추가·제거:** 없던 컴포넌트를 `Set`하거나 `Remove`하면 엔티티가 다른 아키타입 청크로 복사 이동한다. 월드는 출발 행을 출발 아키타입의 마지막 행으로 채운다(swap-remove, 마지막 청크만 덜 찬다). 월드는 아키타입 사이 이동 경로를 아키타입마다 캐시한다. 이동은 기존 `Present` 토글보다 비싸다(수치는 성능 보고서). 핸들은 이동해도 그대로다.
- **선언형 생성:** `Spawn<T1..Tn>(c1..cn)`(n ≤ 8)은 Create 뒤 `Set`을 차례로 부른 것과 같은 결과다(같은 타입을 두 번 주면 뒤 값). 타입 인자 순서가 달라도 같은 집합이면 같은 아키타입이다. 용량·성장 규칙과 예외는 `Create`와 같다. 월드는 조합마다 아키타입·열 위치를 캐시한다. 그래서 두 번째부터는 사전 조회 없이 행을 붙이고 값을 쓴다.
- **메모리:** 월드는 아키타입과 청크를 지우지 않는다. 마지막 청크가 비면 월드는 활성 청크 수만 줄이고 배열은 다시 쓴다(추가·제거 반복에서 할당 없음). 용량을 줄이는 API는 없다. 조밀한 월드에서 엔티티당 메모리는 이전 저장(타입별 존재 배열 + 값 페이지)보다 크다(슬롯 표 16바이트 + 행의 핸들 8바이트, 수치는 성능 보고서).
- **알려진 한계:** 첫 버전은 shared component(여러 엔티티가 값 하나를 공유)와 enableable component(아키타입 이동 없이 켜고 끄는 컴포넌트)를 제외했다. 사용자는 켜고 끄기가 잦은 상태를 지금은 태그 추가·제거(이동 비용)나 값 안의 플래그로 표현한다.

### 시스템과 스케줄러

- `Scheduler.Update(dt)`는 등록 순서대로 시스템을 한 번씩 부른다. 순서는 `Add` 호출 순서 하나로만 정해지며 매 프레임 같다. 같은 인스턴스를 두 번 등록하면 시스템은 두 위치에서 돈다. (판단: 단계·Before/After 지정보다 등록 순서가 가장 단순하고 결정적이라 등록 순서만 둔다.)
- **Flush 지점은 각 시스템이 정상 종료한 직후다.** 스케줄러는 버퍼 하나를 소유하고 `SystemContext.Commands`로 넘긴다. 스케줄러는 시스템이 끝날 때마다 Flush한다. 그래서 다음 시스템은 앞 시스템이 기록한 구조 변경을 본다. 같은 시스템 안에서는 기록한 변경이 Flush 전까지 보이지 않는다. 시스템은 안에서 직접 `Flush`/`Clear`해도 된다. (판단: 단계 끝 Flush보다 "시스템 경계 = barrier" 한 규칙이 더 단순하다.)
- **시스템 예외:** 스케줄러는 던진 예외 인스턴스를 감싸지 않고 그대로 전파한다. 스케줄러는 예외를 던진 시스템이 스케줄러 버퍼에 남긴 대기 명령을 적용하지 않고 버린다. 스케줄러는 시스템이 월드에 직접 한 변경(`World.Set` 등)을 되돌리지 않는다. 스케줄러는 예외가 난 프레임의 남은 시스템을 실행하지 않는다. (판단: rollback 없이 "실패한 시스템의 지연 명령만 버림"이 상태를 가장 예측하기 쉽다.)
- **Flush 예외**(예: 버퍼 `Create`로 `maxCapacity` 소진, 시스템이 월드를 폐기)도 스케줄러가 그대로 전파하고 남은 시스템을 건너뛴다. 예외 전까지 적용한 명령은 남는다(`CommandBuffer.Flush`와 같다).
- 예외 뒤에도 사용자는 스케줄러를 쓸 수 있다. 다음 `Update`는 첫 시스템부터 다시 돈다.
- `dt`가 NaN·무한·음수면 스케줄러는 아무 시스템도 돌리지 않고 `ArgumentOutOfRangeException`을 던진다. `Update` 실행 중의 `Update`/`Add`/`Dispose` 재호출은 `InvalidOperationException`을 던진다. 다음은 `ObjectDisposedException`을 던진다: 폐기된 스케줄러의 `Add`/`Update`/`Count`, 폐기된 월드의 `Update`, 폐기된 월드로 만드는 `new Scheduler`.
- 스케줄러는 월드를 폐기하지 않는다. 스케줄러 `Dispose`는 소유 버퍼만 해제한다. 정상 프레임(빈 버퍼)은 할당하지 않는다.
- `SystemContext`에는 public 생성자가 있다. 그래서 사용자는 시스템을 스케줄러 없이 단위 테스트할 수 있다.

### 이벤트

- 이벤트 저장은 타입별 큐 두 개(쓰기·읽기)다. `SendEvent<T>`는 쓰기 쪽 끝에 값을 복사한다. `ReadEvents<T>`는 읽기 쪽을 발행 순서대로 준다. `AdvanceEvents`는 읽기 쪽을 비우고 쓰기 쪽을 읽기 쪽으로 옮긴다(모든 타입 한꺼번에).
- **수명: 보낸 이벤트는 다음 `AdvanceEvents` 뒤 정확히 한 이벤트 프레임 동안 보이고, 그다음 `AdvanceEvents`에서 사라진다.** 보낸 이벤트는 보낸 이벤트 프레임 안에서는 보이지 않는다.
- `Scheduler.Update`는 시작할 때(dt 검사·재진입 검사를 통과한 뒤, 첫 시스템 전) `AdvanceEvents`를 한 번 부른다. 그래서 프레임 N에서 보낸 이벤트(Update N과 N+1 사이에 호스트가 보낸 이벤트 포함)는 프레임 N+1의 모든 시스템이 등록 순서와 무관하게 한 번씩 본다. 같은 프레임 반응은 없다(1프레임 지연). (판단: 독자별 커서 없이 "읽기 쪽은 프레임 내내 고정"이 가장 단순하고 순서에 무관하게 결정적이다.)
- 읽기 쪽은 프레임 동안 바뀌지 않는다. 그래서 같은 프레임에 몇 번 읽어도, 어느 시스템이 읽어도 결과가 같다. 읽어도 이벤트는 소비되지 않는다.
- **순회 중 발행:** `ReadEvents` span을 도는 중에 같은 타입을 `SendEvent`해도 span은 바뀌지 않는다. 새 이벤트는 다음 프레임에 보인다.
- 실패한 프레임에서 이미 보낸 이벤트는 되돌리지 않는다. 이미 보낸 이벤트는 다음 프레임에 보인다. 잘못된 dt·재진입으로 거부된 `Update`는 이벤트 프레임을 넘기지 않는다.
- 사용자는 돌려준 span을 다음 `AdvanceEvents`/`Dispose` 전까지만 쓴다. 이후 span은 다른 이벤트를 가리킬 수 있다. 사라진 이벤트의 참조 필드는 저장소에 남지 않는다.
- 한 월드에 `Update`하는 스케줄러를 둘 이상 두면 각 `Update`가 이벤트 프레임을 넘긴다. 이벤트를 쓰면 사용자는 스케줄러를 하나만 둔다. 스케줄러 없이 돌 때는 호스트가 프레임마다 `AdvanceEvents`를 한 번 부른다.
- 폐기된 월드에서는 세 메서드 모두 `ObjectDisposedException`을 던진다. 버퍼 용량을 다 채운 뒤의 정상 프레임은 할당하지 않는다.

### 스레드

- **스레드 안전하지 않다.** 사용자는 `World`, `CommandBuffer`, `Scheduler`를 한 스레드에서만 쓴다. `ParallelEach`의 작업은 이 공개 연산 대신 자기 작업 문맥을 쓴다. 서로 다른 스레드가 각자의 월드를 쓰는 것은 된다. 컴포넌트 타입 번호는 프로세스 전체에서 공유된다. 라이브러리는 타입을 처음 쓸 때 한 번만(형식 초기화 잠금 + `Interlocked`) 번호를 부여한다. 그래서 여러 스레드가 동시에 처음 써도 번호가 겹치지 않는다(계약 테스트 `component-index-many-types-and-threads`).
- 월드를 만든 스레드가 소유자다. 다른 스레드가 월드와 그 버퍼·스케줄러의 공개 연산을 호출하면 `InvalidOperationException`이 난다. 소유자는 `TransferOwnership(managedThreadId)`로 대상 관리 스레드에 소유권을 넘긴다. 호출자는 전후의 접근을 동기화해야 한다. 관리 스레드 ID는 스레드 종료 뒤 재사용될 수 있으므로 대상 스레드의 수명을 관리해야 한다.

### 의도적으로 제공하지 않는 것

라이브러리는 다음을 제공하지 않는다: 시스템 단계(phase)·의존성 정렬·시스템 병렬 실행·시스템 제거/비활성화, 같은 프레임 이벤트 전달·독자별 커서·이벤트 구독 콜백, 스키마 직렬화와 참조 필드 직렬화, 스레드 안전성, 용량 축소·1,000,000 초과 용량, 5개 이상 타입 query와 제외 2개 이상 query, 정렬·부모-자식 관계. 필요하면 게임 요구가 정해진 뒤 따로 결정한다.

## 검증과 패키징

작업자는 저장소 루트에서 다음 명령을 실행한다(`global.json`의 .NET SDK 11.0.100 필요):

```sh
dotnet run --project tests/ContractTests -c Release
dotnet run --project tests/GeneratorTests -c Release
dotnet pack src/Noru.Ecs -c Release -o artifacts
```

ContractTests는 외부 프레임워크 없는 실행형 assertion suite다. ContractTests는 다음을 함께 돈다: 단위 계약 테스트, 고정 시드 차등 퍼즈 두 가지(4,000 시퀀스 x 80단계, 그리고 1~10행 청크와 `Spawn`을 섞은 아키타입 변형 4,000 x 120단계. Dictionary 기반 참조 모델과 비교하고 매 단계 내부 저장 불변식도 검사, 실패 시 시드와 최근 연산 로그 출력), 미니 게임 루프 통합 시나리오 두 개(직접 루프, 스케줄러·이벤트·용량 성장), 공개 API 스냅샷 비교. GeneratorTests는 다음을 함께 돈다: 생성기 단위 시험(입력 소스를 Roslyn 4.3.0·C# 9로 컴파일해 생성 결과, 모든 진단, 증분 캐시, 이름 충돌을 검사), 생성된 `Run…`을 실제 월드에서 불러 손으로 쓴 `Each().Chunks()` 루프와 상태를 대조하는 실행 계약 시험. 패키지에는 생성기가 `analyzers/dotnet/cs/`로 들어간다. 공개 API를 의도적으로 바꿨으면 작업자는 `NORU_ECS_UPDATE_API=1`로 한 번 실행해 `docs/public-api.txt`를 다시 만들고 함께 커밋한다. 저장소는 `dotnet test` 기반 탐색을 제공하지 않는다.

git submodule로 소비하는 프로젝트는 검증 명령을 자기 저장소의 작업으로 감싸 쓴다. 소비 프로젝트 목록과 핀 반영 절차는 [`docs/consumers.md`](docs/consumers.md)에 있다.

package는 `0.1.0-alpha.1`, TFM `net11.0`이다. 버전·명칭은 실험용이다. NuGet 공개 게시 시점과 ID 소유권은 별도 결정이다. 생성된 nupkg가 NuGet 형식이라는 사실은 외부 배포 준비가 끝났다는 뜻이 아니다.

## 현재 비용과 한계

저장은 아키타입 청크 저장(3단계)이다. `Each`/`Chunks`는 일치 아키타입의 청크만 돈다(슬롯 선형 스캔 없음). `Query`/`CopyQuery`는 매칭 수 + 용량/64에 비례한다. 성장 때 월드는 슬롯 표만 복사한다(청크는 복사하지 않음). 컴포넌트 추가·제거는 행 복사 이동이다. 월드는 아키타입·청크·이동 경로를 처음 만들 때만 할당한다(`Each`, `CopyQuery*`, `CopyEntities`, `Get`, `Spawn`·파괴·추가·제거 반복은 정상 상태에서 할당 없음). `Query*` 결과 배열은 할당한다. 명령 버퍼는 명령과 타입별 값 배열을 재사용하며 용량이 충분한 정상 상태의 기록과 Flush는 할당하지 않는다. 월드는 컴포넌트 타입마다 프로세스에서 한 번 부여하는 정수 번호로 아키타입의 열 위치 표를 직접 인덱싱한다(`Dictionary<Type, ...>` 조회 없음). 수치는 `docs/perf/`에 있다. 리소스 조회는 `Dictionary<Type, object>`다. 그래서 struct 리소스는 boxing된다. 코어 라이브러리의 trim·AOT 분석기 경고와 NativeAOT·WASM publish 경고는 0건이다(`docs/perf/`). 브라우저 WASM 빌드는 `browser/` 샘플과 비공개 소비 프로젝트 하나에서 통과했다.

설계·검증 기록은 저장소의 `docs/`(결정 기록, 성능 측정, 생성기 문서)에 있다. 분리 전 초기 설계 메모는 원래 저장소에 남아 있으며 공개하지 않는다. 패키지에는 README와 라이선스 파일(NOTICE, LICENSE, LICENSE-CAFFEINEWARE, 세 파일을 합친 LICENSE-PACKAGE.txt)만 포함한다. `browser/`는 별도 실행 샘플이다. `browser/`는 core NuGet에 포함되는 런타임/renderer가 아니다.

## 이력과 라이선스

- 작업자는 비공개 게임 프로젝트 저장소의 하위 디렉터리(`libraries/PresentationEcs`)에서 이력을 보존해 분리했다. 작업명 PresentationEcs를 Noru.Ecs로 바꿨다(2026-11-21).
- 라이선스: "라이선스" 절. 공개 게시 시점과 NuGet ID 소유권은 아직 정하지 않았다.
- 보안 문제 보고는 [SECURITY.md](SECURITY.md), 이슈와 PR 규칙은 [CONTRIBUTING.md](CONTRIBUTING.md)를 따른다.

## 라이선스

Noru.Ecs는 [Apache License 2.0](LICENSE)과 [Caffeineware License](LICENSE-CAFFEINEWARE) 중 하나를 골라 쓸 수 있다(SPDX 식: `Apache-2.0 OR LicenseRef-Caffeineware`, `LicenseRef-Caffeineware`는 SPDX 목록에 없는 자체 식별자다). 두 라이선스 모두 용도 제한이 없으며, 어느 쪽이든 그 조건을 지키면 된다. 고지는 [NOTICE](NOTICE)에 있다.

목적별 권장:

| 목적 | 권장 | 이유 |
|---|---|---|
| 상업 제품, 법적 안정성이 필요한 배포 | Apache-2.0 | 특허 허여를 포함한 조문이 널리 검토돼 있다. 라이선스 사본 제공과 NOTICE 고지 포함(4(d)) 등 조건을 따른다 |
| 학습, 비영리, 개인 사용 | Caffeineware | 저작권 고지와 라이선스 문구를 유지하면 되는 짧은 허용형 문구다. 기여자(법인 소속 기여면 그 법인)가 자기 기여분 단독 또는 기여분과 소프트웨어의 결합이 침해하는 청구항 중 허여 권한이 있는 것에 대해 특허 사용권을 준다. 이 소프트웨어나 그 안의 기여분이 특허를 침해한다며 소송이나 그 밖의 법적 청구를 내면, 그 사람이 이 라이선스로 받은 모든 특허 사용권이 청구한 날 끝난다 |

쓸모가 있었고 만날 일이 생기면 커피 한 잔이나 몬스터 에너지 울트라(Monster Energy Ultra) 한 캔을 사 주면 좋겠다. 권유일 뿐 어느 라이선스의 조건도 아니다. 상표명은 취향을 밝히는 표기이며 해당 제품·회사의 보증이나 제휴를 뜻하지 않는다.
