using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Game.Characters;

namespace Reclave.Game.Client;

public static class MusicBlock
{
    public static void Update(ClientWorld world, bool loaded)
    {
        if (loaded) { world.Music?.UpdateMusic(world.Registry.Get(ClientRegistry.Main, "MUSIC"), Intensity(world)); }
    }

    /// <summary>GW100EC040/GC10154B20: интенсивность только подтверждённого героя, без предсказания.</summary>
    public static float Intensity(ClientWorld world) => world[world.PlayerObject] is { Class: CharacterClient } player
        ? MemoryMarshal.Read<CharacterState>(player.State).BattleIntensity / 255f : 0;
}
