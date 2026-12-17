using System.Security.Cryptography;
using Noru.Ecs;

/// <summary>타깃 간 같은 월드 이미지의 해시를 계산한다.</summary>
public static class WorldImageHashScenario
{
    public static string Run()
    {
        using var world = new World(4096);
        var entities = new Entity[2500];
        for (int i = 0; i < entities.Length; i++) entities[i] = world.Spawn(i * 7, i % 2 == 0);
        for (int i = 0; i < entities.Length; i += 7) world.Destroy(entities[i]);
        world.Set(entities[3], 12345); world.Spawn(-81, true);
        world.ParallelEach<int>(static chunk =>
        {
            for (int i = 0; i < chunk.Items.Length; i++)
            {
                chunk.Items[i] += 3;
                chunk.Set(chunk.EntityAt(i), (chunk.Items[i] & 1) == 0);
            }
        });
        var types = new WorldImageTypes(WorldImageType.Create<int>("number"), WorldImageType.Create<bool>("flag"));
        var bytes = new byte[world.WorldImageSize(types)];
        world.SaveWorldImage(types, bytes);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}
