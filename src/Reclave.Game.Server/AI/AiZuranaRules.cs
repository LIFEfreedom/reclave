using System.Numerics;

namespace Reclave.Game.Server.AI;

public static class AiZuranaRules
{
    private static double LengthSquared(Vector3 delta) => (double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z;
    public static bool InGrab(Vector3 delta) => LengthSquared(delta) < 2704;
    public static bool CanStartGrab(Vector3 delta) => LengthSquared(delta) < 160000;
    public static bool InSwat(Vector3 delta) => LengthSquared(delta) < 2304;
    public static bool SteamHit(Vector3 delta) => LengthSquared(delta) < 11025;
    public static bool LiquidLift(Vector3 movement) => LengthSquared(movement) < 4;
    public static Vector3 GrabForce(Vector3 delta, float strength, float lift)
    {
        var length = Math.Sqrt(LengthSquared(delta));
        return length > 0 ? new((float)(delta.X / length * strength), (float)(delta.Y / length * strength), lift) : new(0, 0, lift);
    }
    // GC:10083050. После шестой стадии R15 запрещает повторное включение иммунитета.
    public static bool AdvanceStage(int stage, int tick, int previousTick) => stage < 6 && (long)tick - previousTick > 10;
    public static Vector3 StageOffset(Vector3? playerDelta)
    {
        if (playerDelta is not { } delta) { return Vector3.Zero; }
        var length = Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y);
        return length > 0 ? new((float)(delta.X / length * 52), (float)(delta.Y / length * 52), 280) : new(0, 0, 280);
    }
}
