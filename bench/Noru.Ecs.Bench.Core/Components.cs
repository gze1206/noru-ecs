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

// 3단계 혼합 월드(mixed8)용 추가 컴포넌트. 이동 query(위치·속도·진영)와 무관한 컴포넌트를 엔티티마다 무작위로 붙여
// 아키타입 저장에서 일치 아키타입이 여러 개(최대 8개)가 되게 한다.
public struct Extra1 { public int V; }
public struct Extra2 { public int V; }

// 메모리 측정(memstats)의 컴포넌트 조합용 타입 10개. 부분집합 k(10비트)마다 다른 아키타입이 된다.
public struct M0 { public int V; } public struct M1 { public int V; } public struct M2 { public int V; } public struct M3 { public int V; }
public struct M4 { public int V; } public struct M5 { public int V; } public struct M6 { public int V; } public struct M7 { public int V; }
public struct M8 { public int V; } public struct M9 { public int V; }
