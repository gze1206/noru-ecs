namespace Noru.Ecs;

// netstandard2.1에는 ThrowIf* 헬퍼가 없어 모든 타깃에서 같은 동작이 되도록 직접 둔다.
internal static class Guard
{
    internal static void NotDisposed(bool disposed, object instance)
    {
        if (disposed) throw new ObjectDisposedException(instance.GetType().FullName);
    }

    internal static void NotNull(object? value, string? name = null)
    {
        if (value is null) throw new ArgumentNullException(name);
    }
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
