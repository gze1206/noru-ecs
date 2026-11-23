namespace Noru.Ecs.Bench;

// 벤치 공용 컴포넌트. 이동 시스템은 앞의 세 개(위치, 속도, 진영)를 쓰고 4종 query는 Health까지 쓴다.
public struct Position { public float X, Y; }
public struct Velocity { public float X, Y; }
public struct Faction { public int Id; }
public struct Health { public float Value; }

/// <summary>결정적 난수(xorshift32). 시나리오 준비에만 쓰고 측정 구간에서는 쓰지 않는다.</summary>
public struct Rng(uint seed)
{
    private uint state = seed == 0 ? 0x9E3779B9u : seed;
    public uint Next()
    {
        state ^= state << 13; state ^= state >> 17; state ^= state << 5;
        return state;
    }
    public float NextFloat() => (Next() >> 8) * (1f / (1 << 24));
    public int Next(int max) => (int)(Next() % (uint)max);

    /// <summary>0..n-1의 Fisher-Yates 순열.</summary>
    public int[] Permutation(int n)
    {
        var p = new int[n];
        for (int i = 0; i < n; i++) p[i] = i;
        for (int i = n - 1; i > 0; i--) { int j = Next(i + 1); (p[i], p[j]) = (p[j], p[i]); }
        return p;
    }
}
