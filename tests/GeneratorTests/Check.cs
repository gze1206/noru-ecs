using System.Runtime.CompilerServices;

static class Check
{
    public static void True(bool condition, string? what = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (!condition) throw new Exception($"Assertion failed ({Path.GetFileName(file)}:{line}){(what is null ? "" : ": " + what)}");
    }
    public static void Equal<T>(T expected, T actual, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Assertion failed ({Path.GetFileName(file)}:{line}): expected\n{expected}\nactual\n{actual}");
    }
    public static void Contains(string text, string part, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (!text.Contains(part, StringComparison.Ordinal)) throw new Exception($"Assertion failed ({Path.GetFileName(file)}:{line}): missing `{part}` in\n{text}");
    }
    public static void Throws<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }
}
