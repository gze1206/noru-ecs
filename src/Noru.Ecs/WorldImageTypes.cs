using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Noru.Ecs;

/// <summary>월드 이미지의 컴포넌트 형식과 안정 이름이다.</summary>
public abstract class WorldImageType
{
    private protected WorldImageType(string stableName, bool saveValues, ColumnType columnType)
    {
        if (string.IsNullOrEmpty(stableName)) throw new ArgumentException("A stable name is required.", nameof(stableName));
        StableName = stableName;
        SaveValues = saveValues;
        ColumnType = columnType;
        NameBytes = new UTF8Encoding(false, true).GetBytes(stableName);
    }

    /// <summary>프로세스 사이에서 일정한 컴포넌트 이름이다.</summary>
    public string StableName { get; }
    /// <summary>참이면 값을 저장하고 거짓이면 구성만 저장한다.</summary>
    public bool SaveValues { get; }
    internal byte[] NameBytes { get; }
    internal ColumnType ColumnType { get; }
    internal abstract int Size { get; }
    internal abstract void Write(Array column, int row, Span<byte> destination);
    internal abstract void Read(Array column, int row, ReadOnlySpan<byte> source);

    /// <summary>생성된 타입 목록에서 쓰는 형식을 만든다. 참조 필드는 거부하며 패딩은 검사하지 않는다.</summary>
    /// <remarks>호출자는 직접 목록을 조립하지 않고 생성기가 배치를 검사한 목록을 사용한다.</remarks>
    public static WorldImageType Create<T>(string stableName, bool saveValues = true) where T : struct
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>()) throw new ArgumentException("Component contains references.", nameof(T));
        return new ImageType<T>(stableName, saveValues);
    }

    private sealed class ImageType<T>(string name, bool saveValues) : WorldImageType(name, saveValues, ComponentId<T>.Type) where T : struct
    {
        private readonly int size = MemoryMarshal.AsBytes(new T[1].AsSpan()).Length;
        internal override int Size => size;
        internal override void Write(Array column, int row, Span<byte> destination) => MemoryMarshal.AsBytes(((T[])column).AsSpan(row, 1)).CopyTo(destination);
        internal override void Read(Array column, int row, ReadOnlySpan<byte> source) => source.CopyTo(MemoryMarshal.AsBytes(((T[])column).AsSpan(row, 1)));
    }
}

/// <summary>이미지에 저장할 컴포넌트 형식과 안정 이름의 목록이다.</summary>
public sealed class WorldImageTypes
{
    internal readonly WorldImageType[] Items;

    /// <summary>등록된 컴포넌트 형식 수다.</summary>
    public int Count => Items.Length;

    /// <summary>타입 목록을 복사하고 안정 이름 순서로 정렬한다. 중복 형식이나 이름을 거부한다.</summary>
    public WorldImageTypes(params WorldImageType[] types)
    {
        if (types == null) throw new ArgumentNullException(nameof(types));
        Items = (WorldImageType[])types.Clone();
        if (Items.Any(item => item == null)) throw new ArgumentException("A type is null.", nameof(types));
        Array.Sort(Items, (a, b) => StringComparer.Ordinal.Compare(a.StableName, b.StableName));
        for (int i = 0; i < Items.Length; i++)
            for (int j = 0; j < i; j++)
                if (Items[i].StableName == Items[j].StableName || Items[i].ColumnType.Id == Items[j].ColumnType.Id)
                    throw new ArgumentException("Duplicate component type or stable name.", nameof(types));
    }
}
