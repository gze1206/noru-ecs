static class AllocationBudgets
{
    // GH-23 AC-9
    // GH-23 AC-11
    static readonly HashSet<string> KnownExcess = new(StringComparer.Ordinal)
    {
        "set-resource-struct", // #3
        "command-buffer-set", // #26
        "command-create", // #26
        "command-spawn", // #26
        "command-remove", // #26
        "command-destroy", // #26
        "scheduler-update", // #26
    };

    public static void Check(string operation, long allocated, long budget)
    {
        if (allocated < 0 || budget < 0) throw new ArgumentOutOfRangeException();
        if (allocated <= budget) return;
        if (KnownExcess.Contains(operation))
        {
            Console.WriteLine($"  알려진 초과: {operation}, 목표 {budget}B, 측정 {allocated}B / 1000회");
            return;
        }
        throw new InvalidOperationException($"{operation}: 목표 {budget}B, 측정 {allocated}B / 1000회");
    }
}
