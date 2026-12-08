using System.Numerics;

namespace Reclave.Game.Server.AI;

/// <summary>GC:100A39F0: лучшая дистанция, а не только продвижение последнего такта.</summary>
public sealed class AiStuck
{
    public byte Counter { get; private set; }
    public float Best { get; private set; } = -1;
    public void Reset() { Counter = 0; Best = -1; }
    public bool Check(Vector3 position, Vector3 waypoint, bool moveFree, bool bypass = false, Vector3? alternative = null)
    {
        if (!moveFree) { return false; }
        var point = bypass ? alternative ?? new(float.MaxValue) : waypoint;
        var distance = point == new Vector3(float.MaxValue) ? float.MaxValue : AiPerception.DistanceSquared(position, point);
        if (Best == -1 || distance < Best - .1d) { Counter = 0; Best = (float)distance; }
        else { Counter = unchecked((byte)(Counter + 1)); }
        return Counter > 3;
    }
}
