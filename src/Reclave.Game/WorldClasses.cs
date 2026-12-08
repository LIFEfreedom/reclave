using System.Collections.Frozen;
using Reclave.Engine;

namespace Reclave.Game;

/// <summary>
/// Classes whose objects draw the models in their slots (CWObject_Model and the classes that keep
/// its drawing: analysis/formats/bsp.md §Какие модели видны, analysis/gameplay/world.md §Модели).
/// Until their own behaviour comes (paths, hooks, rotation: stage 2) they are models at rest.
/// </summary>
public static class ModelClasses
{
    public static readonly FrozenSet<string> Names = FrozenSet.ToFrozenSet(
    [
        "Model", "AnimModel", "Static", "MergedSolid", "Model_Toggle", "ObjAnim",
        "Attach", "Hook", "Engine_Path", "Dynamic", "Prefab", "Engine_Rotate", "Engine_Wheel",
        "Hook_NoRotate", "Hook_Projectile", "Hook_To_Circle", "Hook_To_Line", "Hook_To_Target", "Siege",
    ], StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// How <c>worldsky</c> hands the depth fog to clients: in its core, as the original does
/// (GameClasses.dll 1002BE10 writes, 1002C1B0 reads; analysis/gameplay/world.md §Мир). Data words
/// 0–3 are the fog above water — density as 16.16, near, far, colour ARGB — and 4–7 the fog under
/// water; bit 0 of Anim0 (FOG_DISABLE) turns the depth fog on, bit 1 is SKY_INDOOR; Anim2 is
/// XR_FOGCULLOFFSET.
/// </summary>
public static class WorldSkyData
{
    /// <summary>Anim0 bit: fog by depth from the words (every worldsky in the data has it).</summary>
    public const int DepthFog = 1;

    /// <summary>Anim0 bit: SKY_INDOOR.</summary>
    public const int Indoor = 2;

    /// <summary>The fog of the four words from <paramref name="first"/> (0 above water, 4 below).</summary>
    public static (float Near, float Far, uint Color, float Density) Fog(in ObjectCore core, int first) =>
        (core.Data(first + 1), core.Data(first + 2), unchecked((uint)core.Data(first + 3)), core.Data(first) / 65536f);
}

/// <summary>The words of a level's wallmark in its core (GameClasses.dll 10062B10 … 10062790): anim0 the surface resource, anim1 these.</summary>
public static class WallmarkWords
{
    /// <summary>The size and the projection's tolerance, 0…4095.</summary>
    public const int SizeMask = 0xFFF;

    /// <summary>Project it (cleared by the client once done, held back by WAITSPAWN until the impulse).</summary>
    public const int Project = 0x1000;

    /// <summary>SPAWNONCE.</summary>
    public const int SpawnOnce = 0x2000;
}
