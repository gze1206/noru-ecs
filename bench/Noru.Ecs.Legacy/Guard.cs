namespace Noru.Ecs.Legacy;

// 검사 헬퍼. net11.0(NET8_0_OR_GREATER)은 BCL의 ThrowIf*를 그대로 써서 인라인되는 빠른 경로와 분리된 throw 경로를 얻는다.
// netstandard2.1에는 그 API가 없어 같은 모양(검사만 인라인, throw는 별도 메서드)으로 직접 둔다.
internal static class Guard
{
#if NET8_0_OR_GREATER
    internal static void NotDisposed(bool disposed, object instance) => ObjectDisposedException.ThrowIf(disposed, instance);

    internal static void NotNull(object? value, string? name = null) => ArgumentNullException.ThrowIfNull(value, name);
#else
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static void NotDisposed(bool disposed, object instance)
    {
        if (disposed) ThrowDisposed(instance);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static void NotNull(object? value, string? name = null)
    {
        if (value is null) ThrowNull(name);
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowDisposed(object instance) => throw new ObjectDisposedException(instance.GetType().FullName);

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowNull(string? name) => throw new ArgumentNullException(name);
#endif
}

// List<T>와 CollectionsMarshal 없이 이벤트 버퍼를 span으로 노출한다.
internal sealed class EventBuffer<T>
{
    private T[] items = new T[4];
    private int count;

    internal void Add(T value)
    {
        if (count == items.Length) Array.Resize(ref items, items.Length * 2);
        items[count++] = value;
    }

    internal void Clear()
    {
        Array.Clear(items, 0, count);
        count = 0;
    }

    internal ReadOnlySpan<T> AsSpan() => new(items, 0, count);
}
