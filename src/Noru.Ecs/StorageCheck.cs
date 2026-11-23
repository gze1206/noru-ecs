namespace Noru.Ecs;

public sealed partial class World
{
    /// <summary>
    /// 계약 테스트·퍼즈용 저장 불변식 검사. 어긋난 곳이 있으면 설명을, 없으면 null을 돌려준다. 공개 API가 아니며 런타임 경로에서 부르지 않는다.
    /// 슬롯 표와 청크가 서로를 가리키는지, 청크가 빽빽한지(마지막 청크만 덜 참), 청크 크기 순서, 비트 집합이 비어 있는지를 본다.
    /// </summary>
    internal string? ValidateStorage()
    {
        if (disposed) return null;
        int live = 0;
        for (int slot = 0; slot < locations.Length; slot++)
        {
            var location = locations[slot];
            if (location.Chunk == null) continue;
            live++;
            var chunk = location.Chunk;
            if ((uint)location.Row >= (uint)chunk.Count) return $"slot {slot}: row {location.Row} outside chunk count {chunk.Count}";
            var e = chunk.Entities[location.Row];
            if (e.Index != slot || e.Generation != location.Generation) return $"slot {slot}: chunk row holds ({e.Index},{e.Generation})";
            var archetype = chunk.Archetype;
            if (archetype.Index >= archetypes.Count || archetypes[archetype.Index] != archetype) return $"slot {slot}: archetype not registered";
            bool active = false;
            for (int c = 0; c < archetype.ChunkCount; c++) if (archetype.Chunks[c] == chunk) active = true;
            if (!active) return $"slot {slot}: chunk is not active in its archetype";
        }
        if (live != count) return $"live slots {live} != count {count}";
        int total = 0;
        foreach (var archetype in archetypes)
        {
            int sum = 0;
            for (int c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.Chunks[c];
                if (chunk == null) return $"archetype {archetype.Index}: active chunk {c} is null";
                if (chunk.Capacity != archetype.RowsOfChunk(c)) return $"archetype {archetype.Index}: chunk {c} capacity {chunk.Capacity}";
                if (chunk.Count < 1) return $"archetype {archetype.Index}: active chunk {c} is empty";
                if (c < archetype.ChunkCount - 1 && chunk.Count != chunk.Capacity) return $"archetype {archetype.Index}: chunk {c} not full";
                if (chunk.Columns.Length != archetype.Types.Length) return $"archetype {archetype.Index}: column count";
                for (int r = 0; r < chunk.Count; r++)
                {
                    var e = chunk.Entities[r];
                    if ((uint)e.Index >= (uint)locations.Length || locations[e.Index].Chunk != chunk || locations[e.Index].Row != r)
                        return $"archetype {archetype.Index}: chunk {c} row {r} not referenced by slot table";
                }
                for (int r = chunk.Count; r < chunk.Capacity; r++)
                    if (chunk.Entities[r].Index != 0 || chunk.Entities[r].Generation != 0) return $"archetype {archetype.Index}: stale entity after count";
                sum += chunk.Count;
            }
            for (int c = archetype.ChunkCount; c < archetype.Chunks.Length; c++)
                if (archetype.Chunks[c] is { Count: not 0 }) return $"archetype {archetype.Index}: spare chunk {c} not empty";
            if (sum != archetype.Count) return $"archetype {archetype.Index}: count {archetype.Count} != rows {sum}";
            total += sum;
        }
        if (total != count) return $"archetype rows {total} != count {count}";
        foreach (ulong word in slotBits) if (word != 0) return "slot bit set left dirty";
        return null;
    }
}
