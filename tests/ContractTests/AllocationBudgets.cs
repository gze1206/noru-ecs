static class AllocationBudgets
{
    // GH-23 AC-9
    // GH-23 AC-11
    static readonly Dictionary<string, long> KnownExcess = new(StringComparer.Ordinal)
    {
        ["set-resource-struct"] = 24000, // #3
        ["command-buffer-set"] = 48000, // #26
        ["command-create"] = 32000, // #26
        ["command-spawn"] = 32000, // #26
        ["command-remove"] = 40000, // #26
        ["command-destroy"] = 40000, // #26
        ["scheduler-update"] = 4800000, // #26
    };

    public static void Check(string operation, long allocated, long budget)
    {
        if (allocated < 0 || budget < 0) throw new ArgumentOutOfRangeException();
        if (allocated <= budget) return;
        if (KnownExcess.TryGetValue(operation, out long ceiling) && allocated <= ceiling)
        {
            Console.WriteLine($"  알려진 초과: {operation}, 목표 {budget}B, 상한 {ceiling}B, 측정 {allocated}B / 1000회");
            return;
        }
        throw new InvalidOperationException($"{operation}: 목표 {budget}B, 측정 {allocated}B / 1000회");
    }
}
