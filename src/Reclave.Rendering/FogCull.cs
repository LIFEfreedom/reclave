using Reclave.Engine.Client;

namespace Reclave.Rendering;

/// <summary>
/// How far the world is drawn under depth fog (XR_FOGCULLOFFSET; analysis/engine/client.md §Мир, небо,
/// туман). <c>worldsky</c> (GameClasses.dll 1002C1B0) sets the engine's variable 19 to the level's
/// XR_FOGCULLOFFSET, plus max(0, back plane − fog end) when the eye is in a liquid or a depthfog
/// medium, truncated to an integer; the world's BSP (MXR.dll 100C9530) then pulls its view's back
/// plane in to min(back plane, variable 19 + fog end) while the depth fog is on, and its portals,
/// faces and the objects behind them are culled there. A console XR_FOGCULLOFFSET that is not 0 would
/// replace variable 19 (MXR.dll 10079D20); the remake has no such command.
/// </summary>
public static class FogCull
{
    /// <summary>The engine's variable 19 as worldsky sets it.</summary>
    public static float Offset(in ViewFog fog, float backPlane) =>
        (int)(fog.CullOffset + (fog.InMedium ? Math.Max(0, backPlane - fog.Far) : 0));

    /// <summary>The world's back plane: the view's, or nearer by the fog when the fog is on.</summary>
    public static float BackPlane(in ViewFog fog, bool fogOn, float backPlane) =>
        fogOn && fog.Enabled ? Math.Min(backPlane, Offset(fog, backPlane) + fog.Far) : backPlane;
}
