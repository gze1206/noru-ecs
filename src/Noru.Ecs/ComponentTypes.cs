using System.Runtime.CompilerServices;

namespace Noru.Ecs;

// 컴포넌트 타입마다 프로세스 전체에서 한 번 부여되는 0부터의 정수 번호. 여러 월드가 같은 번호를 공유하고,
// 번호로 아키타입의 열 위치 표(Archetype.ColumnOf)를 직접 인덱싱한다(Dictionary<Type, ...> 조회 없음).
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
    // Value 다음에 초기화한다(정적 필드 초기화식은 선언 순서대로 돈다).
    internal static readonly ColumnType Type = new ColumnType<T>(Value);
}

/// <summary>
/// 아키타입 이동(형식 모르는 복사·지우기)과 청크 열 할당에 쓰는 형식 정보. 컴포넌트 타입마다 하나다.
/// Size는 청크 행 수를 정할 때만 쓰는 추정치다(정확할 필요는 없다).
/// </summary>
internal abstract class ColumnType
{
    internal readonly int Id;
    internal readonly int Size;

    protected ColumnType(int id, int size)
    {
        Id = id;
        Size = size;
    }

    internal abstract Array NewColumn(int length);
    internal abstract string DisplayName { get; }

    /// <summary>
    /// 행 하나를 꺼낸다: destination이 있으면 (column, row) 값을 그리로 복사하고, swap이면 (last, lastRow) 값을 (column, row)로 옮긴 뒤,
    /// 참조를 담은 형식이면 (last, lastRow)를 기본값으로 지운다. 아키타입 이동과 파괴가 열마다 한 번 부른다.
    /// </summary>
    internal abstract void TakeOut(Array column, int row, Array? destination, int destinationRow, Array last, int lastRow, bool swap);
}

internal sealed class ColumnType<T> : ColumnType where T : struct
{
    internal override string DisplayName => typeof(T).FullName ?? typeof(T).Name;
    internal ColumnType(int id) : base(id, EstimateSize()) { }

    internal override Array NewColumn(int length) => new T[length];

    internal override void TakeOut(Array column, int row, Array? destination, int destinationRow, Array last, int lastRow, bool swap)
    {
        var values = (T[])column;
        if (destination != null) ((T[])destination)[destinationRow] = values[row];
        var lastValues = (T[])last;
        if (swap) values[row] = lastValues[lastRow];
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>()) lastValues[lastRow] = default;   // JIT 시점 상수
    }

    private static int EstimateSize()
    {
#if NET8_0_OR_GREATER
        return Unsafe.SizeOf<T>();
#else
        // netstandard2.1에는 Unsafe.SizeOf가 없다. 마샬링 크기로 추정하고, 제네릭 struct 등 실패하면 16바이트로 둔다.
        try { return Math.Max(1, System.Runtime.InteropServices.Marshal.SizeOf<T>()); }
        catch (Exception) { return 16; }
#endif
    }
}
