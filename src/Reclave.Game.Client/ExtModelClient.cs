using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;

namespace Reclave.Game.Client;

/// <summary>
/// <c>Ext_Model</c> and its subclasses on the client (GameClasses.dll 100DDF30 draws, 100DDEA0
/// refreshes): up to three models — procedural or .xmd/.bsp — at the matrix of 100DDD40 (NoRot,
/// ZRot), each with the state of 100DC580 (<see cref="ModelStates.ExtModel"/>), the age with the
/// frame's fraction the same for all three. An Ext_Model without DURATION is NOREFRESH and so drawn
/// where it stands, without interpolation. Once a client tick the slots' instances get the current
/// matrix, the whole ticks of the age and COLORS3.
/// </summary>
public class ExtModelClient : ClientClass
{
    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (!HasModels(obj) || !TryMatrix(obj, world, world.Fraction, out var matrix))
        {
            return;
        }

        var time = world.AnimationTime(obj);
        for (var slot = 0; slot < 3; slot++)
        {
            if (obj.Core.Model(slot) is var model and > 0)
            {
                sink.AddModel(model, matrix, ModelStates.ExtModel(obj, slot, time));
            }
        }
    }

    public override void OnRefresh(ClientObject obj, ClientWorld world)
    {
        if (ModelStates.HasInstances(obj) && TryMatrix(obj, world, 1, out var matrix))
        {
            ModelStates.RefreshInstances(obj, world, ModelStates.RefreshTicks(obj, world), matrix, ExtModelWords.Color(obj.Core, 3));
        }
    }

    /// <summary>The matrix the slots are drawn at, a whole tick at <paramref name="fraction"/> 1; false — none now.</summary>
    protected virtual bool TryMatrix(ClientObject obj, ClientWorld world, float fraction, out Matrix4x4 matrix)
    {
        matrix = ModelStates.ExtModelMatrix(obj, world, fraction);
        return true;
    }

    protected static bool HasModels(ClientObject obj) => obj.Core.Model0 != 0 || obj.Core.Model1 != 0 || obj.Core.Model2 != 0;
}

/// <summary>Вспышка порождения GC:100D7AB0, свет угасает по четвёртой степени.</summary>
public sealed class ExplosionSpawnClient : ExtModelClient
{
    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        var animation = ModelStates.ExtModel(obj, 0, world.AnimationTime(obj));
        if (animation.Time1 > 0)
        {
            var remaining = Math.Max(0, 1 - animation.Time0 / animation.Time1);
            var strength = remaining * remaining * remaining * remaining;
            sink.AddLight(world.InterpolatedMatrix(obj).Translation, new Vector3(1, 1, 0.7f) * strength, 200 * strength);
        }
        base.OnRender(obj, world, sink);
    }
}

/// <summary>
/// <c>AttachModel</c> and <c>StaffShield</c> (GC:100E20A0 for their slots, then 100DDF30): an Ext_Model
/// whose matrix, hung on a node of its carrier, is the local one by that node of the carrier's pose
/// at the frame — nothing while the carrier gives none —, else as any Ext_Model's.
/// </summary>
public sealed class AttachModelClient : ExtModelClient
{
    private readonly ProjectileGlowCache _glows = new();

    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        // Decisions.md 58: a staff's shield that is up lights its carrier in the colour of its models.
        if ((obj.Core.Flags & ExtModelObjectFlags.StaffShieldGlow) != 0
            && obj.ClassName.Equals("StaffShield", StringComparison.OrdinalIgnoreCase)
            && _glows.Largest(obj.Core, world.Resources) is { } glow
            && TryMatrix(obj, world, world.Fraction, out var matrix))
        {
            sink.AddMagicGlow(matrix.Translation, glow.ShieldColor, ProjectileGlow.ShieldRadius);
        }

        base.OnRender(obj, world, sink);
    }

    protected override bool TryMatrix(ClientObject obj, ClientWorld world, float fraction, out Matrix4x4 matrix)
    {
        if (NodeAttachment.Node(obj.Core) == 0)
        {
            return base.TryMatrix(obj, world, fraction, out matrix);
        }

        return NodeAttachClient.TryWorldMatrix(obj, world, out matrix);
    }
}

/// <summary>
/// An RPG item on the ground (<c>Item</c>, GameClasses.dll 10163510; its tick is the <c>model</c>'s,
/// 100696E0 → 10027CB0): at the interpolated matrix — FLAGS rotate turns it by the server's physics,
/// so the matrix turns with it —, slot 0 the item's model with the state of a <c>model</c>
/// (<see cref="ModelStates.Model"/>) but time0 0, slot 1 (the original's Glimmer2) with the age and
/// the box of slot 0's model in COLORS0…2: (i16)min | (i16)max &lt;&lt; 16 for x, y and z. Both take slot
/// 0's instance and client data.
/// </summary>
public sealed class GroundItemClient : ClientClass
{
    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (obj.Core.Model0 == 0)
        {
            return;
        }

        var matrix = world.InterpolatedMatrix(obj);
        for (var slot = 0; slot < 3; slot++)
        {
            if (obj.Core.Model(slot) is not (var model and > 0))
            {
                continue;
            }

            var state = ModelStates.Model(obj, world, slot);
            if (slot == 0)
            {
                state = state with { Time0 = 0 };
            }
            else if (slot == 1)
            {
                var box = obj.Core.Model0 > 0 ? world.Files?.ModelBounds(world.Resources.NameOf(obj.Core.Model0)) : null;
                var min = box?.Min ?? Vector3.Zero;
                var max = box?.Max ?? Vector3.Zero;
                state = state with { Colors0 = Packed(min.X, max.X), Colors1 = Packed(min.Y, max.Y), Colors2 = Packed(min.Z, max.Z) };
            }

            sink.AddModel(model, matrix, state);
        }
    }

    public override void OnRefresh(ClientObject obj, ClientWorld world) =>
        ModelClient.RefreshSlots(obj, world);

    /// <summary>A box's side as Glimmer2 gets it: (i16)min in the low half, (i16)max in the high one.</summary>
    public static uint Packed(float min, float max) => (ushort)(short)min | ((uint)(ushort)(short)max << 16);
}

/// <summary>
/// A level light (<c>light</c>, GameClasses.dll 1002D400): its flare model in slot 0 is drawn every
/// frame with the state <see cref="LightFlare.TryAnimation"/> gives from where the frame looks
/// (<see cref="ClientWorld.Eye"/>) — anim0 the size, anim1 the range, COLORS0 the colour, COLORS1
/// the depth offset —, not at all when it gives none.
/// </summary>
public sealed class LightClient : ClientClass
{
    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (obj.Core.Model0 == 0)
        {
            return;
        }

        var matrix = world.InterpolatedMatrix(obj);
        if (!LightFlare.TryAnimation(obj.Core, matrix, world.Eye, out var flare))
        {
            return;
        }

        sink.AddModel(obj.Core.Model0, matrix, new ModelAnimation
        {
            Time0 = world.AnimationTime(obj),
            Anim0 = flare.Anim0,
            Anim1 = flare.Anim1,
            Colors0 = flare.Colors0,
            Colors1 = flare.Colors1,
            Flags = obj.Core.Flags,
            Slot = 0,
            Instance = obj.ModelInstance(0),
            ClientData = obj.SlotData(0),
        });
    }
}
