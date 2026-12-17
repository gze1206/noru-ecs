using System.Buffers.Binary;

namespace Noru.Ecs;

public sealed partial class World
{
    private const int ImageMagic = 0x3149454e;
    private int imageSourceWorldId;
    private int[] imageTypeScratch = Array.Empty<int>();
    private int[] imageSlotOffsets = Array.Empty<int>();
    private Archetype[] imageArchetypeScratch = Array.Empty<Archetype>();

    /// <summary>현재 월드 이미지를 저장하는 데 필요한 바이트 수를 반환한다.</summary>
    public int WorldImageSize(WorldImageTypes types)
    {
        EnsureUsable();
        if (types == null) throw new ArgumentNullException(nameof(types));
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("World images require a little-endian target.");
        ValidateImageTypes(types);
        int size = 36;
        checked
        {
            foreach (var type in types.Items) size += 12 + type.NameBytes.Length;
            foreach (var archetype in archetypes)
                if (ImageIncludesArchetype(types, archetype)) size += 4 + types.Items.Length;
            for (int i = 0; i < locations.Length; i++)
            {
                size += 5;
                var chunk = locations[i].Chunk;
                if (chunk == null) continue;
                foreach (var type in types.Items)
                {
                    size++;
                    if (ColumnLookup.Of(chunk.ColumnOf, type.ColumnType.Id) >= 0 && type.SaveValues) size += type.Size;
                }
            }
            size += (free.Count + count) * 4;
        }
        return size;
    }

    /// <summary>호출자가 제공한 배열에 월드 이미지를 쓴다. 반환값은 쓴 바이트 수다.</summary>
    public int SaveWorldImage(WorldImageTypes types, byte[] destination)
    {
        EnsureUsable();
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        return SaveWorldImage(types, destination.AsSpan());
    }

    /// <summary>호출자가 제공한 span에 월드 이미지를 쓴다. 반환값은 쓴 바이트 수다.</summary>
    public int SaveWorldImage(WorldImageTypes types, Span<byte> destination)
    {
        int size = WorldImageSize(types);
        if (destination.Length < size) throw new ArgumentException("Destination is too small.", nameof(destination));
        var writer = new ImageWriter(destination.Slice(0, size));
        writer.Int32(ImageMagic); writer.Int32(1); writer.Int32(id); writer.Int32(locations.Length);
        writer.UInt32(maxGeneration); writer.Int32(maxCapacity); writer.Int32(types.Items.Length); writer.Int32(free.Count);
        int archetypeCount = 0;
        foreach (var archetype in archetypes) if (ImageIncludesArchetype(types, archetype)) archetypeCount++;
        writer.Int32(archetypeCount);
        foreach (var type in types.Items)
        {
            writer.Int32(type.NameBytes.Length); writer.Bytes(type.NameBytes); writer.Int32(type.Size); writer.Int32(type.SaveValues ? 1 : 0);
        }
        foreach (var archetype in archetypes)
        {
            if (!ImageIncludesArchetype(types, archetype)) continue;
            writer.Int32(archetype.Types.Length);
            foreach (var type in types.Items) writer.Byte(archetype.Has(type.ColumnType.Id) ? (byte)1 : (byte)0);
        }
        for (int i = 0; i < locations.Length; i++)
        {
            ref var location = ref locations[i];
            writer.UInt32(location.Generation);
            var chunk = location.Chunk;
            writer.Byte(chunk == null ? (byte)0 : (byte)1);
            if (chunk == null) continue;
            foreach (var type in types.Items)
            {
                int column = ColumnLookup.Of(chunk.ColumnOf, type.ColumnType.Id);
                writer.Byte(column < 0 ? (byte)0 : (byte)1);
                if (column >= 0 && type.SaveValues) type.Write(chunk.Columns[column], location.Row, writer.Take(type.Size));
            }
        }
        foreach (int index in free) writer.Int32(index);
        foreach (var archetype in archetypes)
            for (int c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.Chunks[c]!;
                for (int row = 0; row < chunk.Count; row++) writer.Int32(chunk.Entities[row].Index);
            }
        return size;
    }

    /// <summary>원본 월드 자신에 이미지를 복원한다. 저장 뒤에 얻은 핸들은 버려야 한다.</summary>
    public void RestoreWorldImage(WorldImageTypes types, byte[] image)
    {
        EnsureUsable();
        if (image == null) throw new ArgumentNullException(nameof(image));
        RestoreWorldImage(types, image.AsSpan());
    }

    /// <summary>원본 월드 자신에 지정된 이미지 구간을 복원한다.</summary>
    public void RestoreWorldImage(WorldImageTypes types, ReadOnlySpan<byte> image)
    {
        EnsureUsable();
        var header = InspectImage(types, image);
        if (header.SourceId != id) throw new ArgumentException("The image belongs to another world.", nameof(image));
        if (header.MaxGeneration != maxGeneration || header.MaxCapacity != maxCapacity) throw new ArgumentException("World settings do not match the image.", nameof(image));
        ValidateImageFreeList(types, image, header);
        LoadImage(types, image, header);
    }

    /// <summary>이미지를 새 월드에 복원한다. 새 월드는 별도의 월드 번호를 받는다.</summary>
    public static World FromWorldImage(WorldImageTypes types, byte[] image)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));
        return FromWorldImage(types, image.AsSpan());
    }

    /// <summary>지정된 이미지 구간으로 새 월드를 만든다.</summary>
    public static World FromWorldImage(WorldImageTypes types, ReadOnlySpan<byte> image)
    {
        var header = InspectImage(types, image);
        var world = new World(header.Capacity, header.MaxGeneration, header.MaxCapacity);
        try { world.ValidateImageFreeList(types, image, header); world.LoadImage(types, image, header); return world; }
        catch { world.Dispose(); throw; }
    }

    /// <summary>마지막으로 복원한 이미지의 원본 핸들을 이 월드의 핸들로 바꾼다.</summary>
    public Entity ConvertWorldImageEntity(Entity entity)
    {
        EnsureUsable();
        return imageSourceWorldId != 0 && entity.WorldId == imageSourceWorldId ? new Entity(id, entity.Index, entity.Generation) : entity;
    }

    private void ValidateImageTypes(WorldImageTypes types)
    {
        foreach (var archetype in archetypes)
        {
            if (archetype.Count == 0) continue;
            foreach (var column in archetype.Types)
            {
                bool found = false;
                foreach (var type in types.Items) if (type.ColumnType.Id == column.Id) { found = true; break; }
                if (!found) throw new ArgumentException($"Component {column.DisplayName} is missing from the image type list.", nameof(types));
            }
        }
    }

    private static bool ImageIncludesArchetype(WorldImageTypes types, Archetype archetype)
    {
        foreach (var column in archetype.Types)
        {
            bool found = false;
            foreach (var type in types.Items) if (type.ColumnType.Id == column.Id) { found = true; break; }
            if (!found) return false;
        }
        return true;
    }

    private readonly struct ImageHeader(int sourceId, int capacity, uint maxGeneration, int maxCapacity, int freeCount, int archetypeCount, int archetypesOffset, int slotsOffset, int freeOffset, int liveCount, int orderOffset)
    {
        internal int SourceId { get; } = sourceId;
        internal int Capacity { get; } = capacity;
        internal uint MaxGeneration { get; } = maxGeneration;
        internal int MaxCapacity { get; } = maxCapacity;
        internal int FreeCount { get; } = freeCount;
        internal int ArchetypeCount { get; } = archetypeCount;
        internal int ArchetypesOffset { get; } = archetypesOffset;
        internal int SlotsOffset { get; } = slotsOffset;
        internal int FreeOffset { get; } = freeOffset;
        internal int LiveCount { get; } = liveCount;
        internal int OrderOffset { get; } = orderOffset;
    }

    private static ImageHeader InspectImage(WorldImageTypes types, ReadOnlySpan<byte> image)
    {
        if (types == null) throw new ArgumentNullException(nameof(types));
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("World images require a little-endian target.");
        var reader = new ImageReader(image);
        if (reader.Int32() != ImageMagic || reader.Int32() != 1) throw new ArgumentException("Unsupported world image.", nameof(image));
        int source = reader.Int32(), capacity = reader.Int32();
        uint maxGeneration = reader.UInt32();
        int maxCapacity = reader.Int32(), typeCount = reader.Int32(), freeCount = reader.Int32(), archetypeCount = reader.Int32();
        if (source == 0 || capacity < 1 || capacity > CapacityLimit || maxGeneration == 0 || maxCapacity < capacity || maxCapacity > CapacityLimit || typeCount != types.Items.Length || freeCount < 0 || freeCount > capacity || archetypeCount < 1 || archetypeCount > image.Length / 4)
            throw new ArgumentException("Invalid world image header.", nameof(image));
        foreach (var type in types.Items)
        {
            int length = reader.Int32();
            if (length < 0 || !reader.Take(length).SequenceEqual(type.NameBytes) || reader.Int32() != type.Size || reader.Int32() != (type.SaveValues ? 1 : 0))
                throw new ArgumentException("World image type list does not match.", nameof(image));
        }
        int archetypesOffset = reader.Offset;
        for (int a = 0; a < archetypeCount; a++)
        {
            int flagsOffset = reader.Offset + 4;
            int declared = reader.Int32(), actual = 0;
            for (int t = 0; t < typeCount; t++)
            {
                byte present = reader.Byte();
                if (present > 1) throw new ArgumentException("Invalid archetype flag.", nameof(image));
                actual += present;
            }
            if (declared != actual || (a == 0 && actual != 0)) throw new ArgumentException("Invalid archetype.", nameof(image));
            for (int earlier = 0; earlier < a; earlier++)
            {
                int priorFlags = archetypesOffset + earlier * (4 + typeCount) + 4;
                if (image.Slice(flagsOffset, typeCount).SequenceEqual(image.Slice(priorFlags, typeCount)))
                    throw new ArgumentException("Duplicate archetype in world image.", nameof(image));
            }
        }
        int slotsOffset = reader.Offset;
        int liveCount = 0;
        for (int i = 0; i < capacity; i++)
        {
            uint generation = reader.UInt32();
            byte alive = reader.Byte();
            if (generation == 0 || generation > maxGeneration || alive > 1) throw new ArgumentException("Invalid slot in world image.", nameof(image));
            if (alive == 0) continue;
            liveCount++;
            foreach (var type in types.Items)
            {
                byte present = reader.Byte();
                if (present > 1) throw new ArgumentException("Invalid component flag.", nameof(image));
                if (present == 1 && type.SaveValues) reader.Take(type.Size);
            }
        }
        if (freeCount > capacity - liveCount) throw new ArgumentException("Invalid free slot count.", nameof(image));
        int freeOffset = reader.Offset;
        for (int i = 0; i < freeCount; i++)
            if ((uint)reader.Int32() >= (uint)capacity) throw new ArgumentException("Invalid free slot.", nameof(image));
        int orderOffset = reader.Offset;
        for (int i = 0; i < liveCount; i++)
            if ((uint)reader.Int32() >= (uint)capacity) throw new ArgumentException("Invalid live slot order.", nameof(image));
        if (reader.Offset != image.Length) throw new ArgumentException("Unexpected world image data.", nameof(image));
        return new ImageHeader(source, capacity, maxGeneration, maxCapacity, freeCount, archetypeCount, archetypesOffset, slotsOffset, freeOffset, liveCount, orderOffset);
    }

    private void LoadImage(WorldImageTypes types, ReadOnlySpan<byte> image, ImageHeader header)
    {
        EnsureUsable();
        if (locations.Length < header.Capacity)
        {
            // 용량만 늘린다. Grow의 상한과 기존 ref 계약을 그대로 따른다.
            while (locations.Length < header.Capacity) Grow();
        }
        if (imageTypeScratch.Length < types.Items.Length) imageTypeScratch = new int[types.Items.Length];
        if (imageSlotOffsets.Length < header.Capacity) imageSlotOffsets = new int[header.Capacity];
        if (imageArchetypeScratch.Length < header.ArchetypeCount) imageArchetypeScratch = new Archetype[header.ArchetypeCount];
        var archetypeReader = new ImageReader(image, header.ArchetypesOffset);
        for (int i = 0; i < header.ArchetypeCount; i++)
        {
            int number = archetypeReader.Int32(), found = 0;
            for (int t = 0; t < types.Items.Length; t++) if (archetypeReader.Byte() != 0) imageTypeScratch[found++] = t;
            var current = FindImageArchetype(types, number);
            imageArchetypeScratch[i] = current;
        }
        bool sameArchetypes = archetypes.Count == header.ArchetypeCount;
        for (int i = 0; sameArchetypes && i < header.ArchetypeCount; i++) sameArchetypes = ReferenceEquals(archetypes[i], imageArchetypeScratch[i]);
        foreach (var archetype in archetypes)
        {
            foreach (var chunk in archetype.Chunks)
            {
                if (chunk == null) continue;
                foreach (var column in chunk.Columns) Array.Clear(column, 0, column.Length);
                Array.Clear(chunk.Entities, 0, chunk.Entities.Length);
                chunk.Count = 0;
            }
            archetype.Count = 0; archetype.ChunkCount = 0;
            if (!sameArchetypes)
            {
                Array.Clear(archetype.AddEdges, 0, archetype.AddEdges.Length);
                Array.Clear(archetype.RemoveEdges, 0, archetype.RemoveEdges.Length);
            }
        }
        if (!sameArchetypes)
        {
            archetypes.Clear(); archetypeByKey.Clear();
            for (int i = 0; i < header.ArchetypeCount; i++)
            {
                var archetype = imageArchetypeScratch[i];
                archetype.Index = i; archetypes.Add(archetype); archetypeByKey.Add(new ArchetypeKey(archetype.Ids), archetype);
            }
            emptyArchetype = archetypes[0];
            foreach (var cache in queryCaches) cache?.Reset();
            Array.Clear(spawnPlans, 0, spawnPlans.Length);
        }
        Array.Clear(imageArchetypeScratch, 0, header.ArchetypeCount);
        Array.Clear(locations, 0, locations.Length);
        for (int i = header.Capacity; i < locations.Length; i++) locations[i].Generation = 1;
        count = 0;
        var reader = new ImageReader(image, header.SlotsOffset);
        for (int index = 0; index < header.Capacity; index++)
        {
            imageSlotOffsets[index] = reader.Offset;
            uint generation = reader.UInt32();
            locations[index].Generation = generation;
            if (reader.Byte() == 0) continue;
            foreach (var type in types.Items)
                if (reader.Byte() != 0 && type.SaveValues) reader.Take(type.Size);
        }
        for (int order = 0; order < header.LiveCount; order++)
        {
            int index = BinaryPrimitives.ReadInt32LittleEndian(image.Slice(header.OrderOffset + order * 4, 4));
            reader = new ImageReader(image, imageSlotOffsets[index]);
            uint generation = reader.UInt32();
            reader.Byte();
            int start = reader.Offset, components = 0;
            for (int t = 0; t < types.Items.Length; t++)
            {
                var type = types.Items[t];
                if (reader.Byte() == 0) continue;
                imageTypeScratch[components++] = t;
                if (type.SaveValues) reader.Take(type.Size);
            }
            var archetype = FindImageArchetype(types, components);
            var chunk = archetype.Append(new EntityRef(index, generation), out int row);
            locations[index].Chunk = chunk; locations[index].Row = row; count++;
            var data = new ImageReader(image, start);
            foreach (var type in types.Items)
            {
                if (data.Byte() == 0) continue;
                int column = ColumnLookup.Of(chunk.ColumnOf, type.ColumnType.Id);
                if (type.SaveValues) type.Read(chunk.Columns[column], row, data.Take(type.Size));
            }
        }
        free.Clear();
        for (int i = locations.Length - 1; i >= header.Capacity; i--) free.Push(i);
        for (int i = header.FreeCount - 1; i >= 0; i--)
            free.Push(BinaryPrimitives.ReadInt32LittleEndian(image.Slice(header.FreeOffset + i * 4, 4)));
        imageSourceWorldId = header.SourceId;
        structureVersion++;
    }

    private void ValidateImageFreeList(WorldImageTypes types, ReadOnlySpan<byte> image, ImageHeader header)
    {
        int words = BitWords(header.Capacity);
        ulong[] bits = slotBits.Length >= words ? slotBits : new ulong[words];
        Array.Clear(bits, 0, words);
        try
        {
            var reader = new ImageReader(image, header.SlotsOffset);
            for (int index = 0; index < header.Capacity; index++)
            {
                reader.UInt32();
                if (reader.Byte() == 0) continue;
                bits[index >> 6] |= 1UL << (index & 63);
                foreach (var type in types.Items)
                    if (reader.Byte() != 0 && type.SaveValues) reader.Take(type.Size);
            }
            for (int i = 0; i < header.FreeCount; i++)
            {
                int index = BinaryPrimitives.ReadInt32LittleEndian(image.Slice(header.FreeOffset + i * 4, 4));
                ulong mask = 1UL << (index & 63);
                if ((bits[index >> 6] & mask) != 0) throw new ArgumentException("Free slots are duplicated or alive.", nameof(image));
                bits[index >> 6] |= mask;
            }
            reader = new ImageReader(image, header.SlotsOffset);
            for (int index = 0; index < header.Capacity; index++)
            {
                uint generation = reader.UInt32();
                byte alive = reader.Byte();
                if ((bits[index >> 6] & (1UL << (index & 63))) == 0 && generation != header.MaxGeneration)
                    throw new ArgumentException("A reusable slot is missing from the free list.", nameof(image));
                if (alive == 0) continue;
                foreach (var type in types.Items)
                    if (reader.Byte() != 0 && type.SaveValues) reader.Take(type.Size);
            }
            Array.Clear(bits, 0, words);
            reader = new ImageReader(image, header.SlotsOffset);
            for (int index = 0; index < header.Capacity; index++)
            {
                reader.UInt32();
                if (reader.Byte() == 0) continue;
                bits[index >> 6] |= 1UL << (index & 63);
                foreach (var type in types.Items)
                    if (reader.Byte() != 0 && type.SaveValues) reader.Take(type.Size);
            }
            for (int i = 0; i < header.LiveCount; i++)
            {
                int index = BinaryPrimitives.ReadInt32LittleEndian(image.Slice(header.OrderOffset + i * 4, 4));
                ulong mask = 1UL << (index & 63);
                if ((bits[index >> 6] & mask) == 0) throw new ArgumentException("Live slot order is invalid.", nameof(image));
                bits[index >> 6] &= ~mask;
            }
        }
        finally { Array.Clear(bits, 0, words); }
    }

    private Archetype FindImageArchetype(WorldImageTypes types, int countTypes)
    {
        foreach (var archetype in archetypes)
        {
            if (archetype.Types.Length != countTypes) continue;
            bool match = true;
            for (int i = 0; i < countTypes; i++)
                if (!archetype.Has(types.Items[imageTypeScratch[i]].ColumnType.Id)) { match = false; break; }
            if (match) return archetype;
        }
        var columns = new ColumnType[countTypes];
        for (int i = 0; i < countTypes; i++) columns[i] = types.Items[imageTypeScratch[i]].ColumnType;
        Array.Sort(columns, (a, b) => a.Id.CompareTo(b.Id));
        return GetOrCreateArchetype(columns);
    }

    private ref struct ImageWriter
    {
        private readonly Span<byte> data;
        private int offset;
        internal ImageWriter(Span<byte> data) { this.data = data; offset = 0; }
        internal Span<byte> Take(int length) { var result = data.Slice(offset, length); offset += length; return result; }
        internal void Byte(byte value) => Take(1)[0] = value;
        internal void Int32(int value) => BinaryPrimitives.WriteInt32LittleEndian(Take(4), value);
        internal void UInt32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), value);
        internal void Bytes(ReadOnlySpan<byte> value) => value.CopyTo(Take(value.Length));
    }

    private ref struct ImageReader
    {
        private readonly ReadOnlySpan<byte> data;
        private int offset;
        internal ImageReader(ReadOnlySpan<byte> data, int offset = 0) { this.data = data; this.offset = offset; }
        internal int Offset => offset;
        internal ReadOnlySpan<byte> Take(int length)
        {
            if (length < 0 || length > data.Length - offset) throw new ArgumentException("Truncated world image.");
            var result = data.Slice(offset, length); offset += length; return result;
        }
        internal byte Byte() => Take(1)[0];
        internal int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        internal uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    }
}
