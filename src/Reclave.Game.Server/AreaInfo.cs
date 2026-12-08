using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>GC:10080550/10080690: невидимый объём AI_AREA с проверкой мирового бокса.</summary>
public sealed class AreaInfoObject : ServerObject
{
    private int _brush;
    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key != "BSPMODELINDEX") { return base.OnEvalKey(key, node); }
        _brush = World.Resources.WorldModel(KeyFlags.Number(node.Value)); return true;
    }
    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (_brush == 0) { return; }
        var state = PhysicsState.Default;
        state.SetPrimitive(PrimitiveType.Model, Vector3.Zero, model: _brush);
        state.Collision = CollisionFlags.Static;
        World.Physics.SetPhysics(Index, state);
    }
    public bool Contains(Vector3 point) => Overlaps(new(point, point));
    public bool Overlaps(Box3 box)
    {
        var bounds = World.Physics.Bounds(Index);
        // GC:10080810: нижняя граница исключена, верхняя включена.
        return box.Max.X > bounds.Min.X && box.Max.Y > bounds.Min.Y && box.Max.Z > bounds.Min.Z
            && box.Min.X <= bounds.Max.X && box.Min.Y <= bounds.Max.Y && box.Min.Z <= bounds.Max.Z;
    }
    protected override int OnMessage(in ObjectMessage message) => message.Code switch
    {
        0x6501 when message.Data is Vector3 point => Contains(point) ? 1 : 0,
        0x6502 when message.Data is Box3 box => Overlaps(box) ? 1 : 0,
        0x6503 => World[message.Param0] is not null && Overlaps(World.Physics.Bounds(message.Param0)) ? 1 : 0,
        _ => base.OnMessage(message),
    };
}
