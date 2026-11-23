namespace Noru.Ecs.Legacy;

// 컴포넌트 타입마다 프로세스 전체에서 한 번 부여되는 0부터의 정수 번호. 여러 월드가 같은 번호를 공유하고,
// 번호로 각 월드가 가진 저장소 배열을 직접 인덱싱한다(Dictionary<Type, IStore> 조회 대체).
// 스레드 안전성: Value 초기화는 런타임의 형식 초기화 잠금 안에서 한 번만 돈다. 그 안의 Interlocked.Increment가
// 서로 다른 T끼리도 번호가 겹치지 않게 한다. 등록 뒤 읽기는 잠금 없는 정적 필드 읽기다.
// 리플렉션과 typeof(T)를 쓰지 않으므로 trimming·NativeAOT 분석 대상이 늘지 않는다.
internal static class ComponentRegistry
{
    private static int next = -1;
    internal static int Register() => Interlocked.Increment(ref next);
}

internal static class ComponentId<T> where T : struct
{
    internal static readonly int Value = ComponentRegistry.Register();
}

internal interface IStore { bool[] PresentMask { get; } bool Remove(int index); void Grow(int capacity); }

// 값은 PageSize 크기 페이지에 둔다. 페이지는 처음 쓸 때 할당하고 성장해도 옮기지 않아 Get의 ref가 성장 뒤에도 유효하다.
// Present는 슬롯 수 길이의 평범한 배열이며 성장 때 새로 만든다(외부에 ref로 노출하지 않는다).
// 불변식: Present[i]가 true이면 슬롯 i는 살아 있다(Destroy가 모든 저장소에서 먼저 지우고, Set은 생존 검사 뒤에만 쓴다).
// 불변식: Present.Length >= 월드 용량, Pages.Length == PageCount(Present.Length), Present[i]가 true이면 Pages[i >> PageShift] != null.
internal sealed class ComponentStore<T> : IStore where T : struct
{
    internal const int PageShift = 8;
    internal const int PageSize = 1 << PageShift;
    internal const int PageMask = PageSize - 1;
    internal bool[] Present;
    internal T[]?[] Pages;

    internal ComponentStore(int capacity)
    {
        Present = new bool[capacity];
        Pages = new T[]?[PageCount(capacity)];
    }

    public bool[] PresentMask => Present;

    internal static int PageCount(int capacity) => (capacity + PageSize - 1) >> PageShift;

    /// <summary>Present[index]가 true인 슬롯에만 부른다.</summary>
    internal ref T Slot(int index) => ref Pages[index >> PageShift]![index & PageMask];

    /// <summary>새로 추가했으면 true(구조 변경), 이미 있던 값을 바꿨으면 false.</summary>
    internal bool Write(int index, in T value)
    {
        ref var page = ref Pages[index >> PageShift];
        page ??= new T[PageSize];
        page[index & PageMask] = value;
        if (Present[index]) return false;
        Present[index] = true;
        return true;
    }

    public bool Remove(int index)
    {
        if (!Present[index]) return false;
        Present[index] = false;
        Slot(index) = default;
        return true;
    }

    public void Grow(int capacity)
    {
        if (capacity <= Present.Length) return;
        var nextPages = new T[]?[PageCount(capacity)];
        Array.Copy(Pages, nextPages, Pages.Length);
        var nextPresent = new bool[capacity];
        Array.Copy(Present, nextPresent, Present.Length);
        Pages = nextPages;
        Present = nextPresent;
    }
}
