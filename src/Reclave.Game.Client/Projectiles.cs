using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;

namespace Reclave.Game.Client;

/// <summary>
/// A projectile on the client (GameClasses.dll 100E03B0 draws, 100E0250 refreshes): extrapolated by its
/// server velocity; its models drawn as an Ext_Model's (<see cref="ModelStates.ExtModel"/>, NoRot and
/// ZRot) with the muzzle offset added to the translation, which fades over its first moments. Stuck in
/// a carrier's node, only slot 0, by the node, with the state of a <c>model</c> (100D8850).
/// </summary>
public class ProjectileClient : ClientClass
{
    private readonly ProjectileGlowCache _glows = new();

    protected sealed class Data(Matrix4x4 matrix, Vector3 velocity)
    {
        public Matrix4x4 Matrix = matrix;
        public Vector3 Velocity = velocity;
    }

    public override void OnCreate(ClientObject obj, ClientWorld world) => obj.ClassData = new Data(obj.CoreMatrix, obj.Core.Velocity);

    /// <summary>#30: its extrapolation decides where it is drawn and is reset by each update, so it never waits.</summary>
    public override bool RefreshesOutOfView => true;

    public override void OnRefresh(ClientObject obj, ClientWorld world)
    {
        if ((obj.Core.Flags & (ProjectileObjectFlags.Stopped | ProjectileObjectFlags.Attached)) != 0)
        {
            RefreshInstances(obj, world);
            return;
        }

        if (obj.ClassData is Data data)
        {
            Step(obj, data);
            data.Matrix.Translation += data.Velocity;
        }

        RefreshInstances(obj, world);
    }

    public override void OnUpdated(ClientObject obj, ClientWorld world)
    {
        if (obj.ClassData is Data data)
        {
            data.Matrix = obj.CoreMatrix;
            data.Velocity = obj.Core.Velocity;
        }
    }

    public override bool TryPlace(ClientObject obj, ClientWorld world, out Matrix4x4 matrix)
    {
        if (obj.ClassData is Data data)
        {
            matrix = data.Matrix;
            return true;
        }

        matrix = default;
        return false;
    }

    protected virtual void Step(ClientObject obj, Data data)
    {
    }

    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (obj.ClassName.Equals("Weapon_Rocket", StringComparison.OrdinalIgnoreCase)
            || obj.ClassName.Equals("Projectile_Rocketlauncher", StringComparison.OrdinalIgnoreCase))
            sink.AddLight(world.InterpolatedMatrix(obj).Translation, new Vector3(0.9f, 0.7f, 0.5f), 96);
        else if (obj.ClassName.Equals("Spell_FireBolt", StringComparison.OrdinalIgnoreCase))
            sink.AddLight(world.InterpolatedMatrix(obj).Translation, new Vector3(0.63f, 0.63f, 0.42000002f), 128);
        if (obj.Core.Model0 == 0 && obj.Core.Model1 == 0 && obj.Core.Model2 == 0)
        {
            return;
        }

        // Stuck on a node of its carrier (100D8850): only MODEL0, by the node of the carrier's pose;
        // nothing while the carrier has no pose to give.
        if (NodeAttachment.Node(obj.Core) > 0)
        {
            if (obj.Core.Model0 != 0 && NodeAttachClient.TryWorldMatrix(obj, world, out var stuck))
            {
                sink.AddModel(obj.Core.Model0, stuck, ModelStates.Model(obj, world, 0));
            }

            return;
        }

        var time = world.AnimationTime(obj);
        var matrix = ModelStates.ExtModelMatrix(obj, world, world.Fraction);
        matrix.Translation += MuzzleOffset(obj.Core, time);
        var glowFlags = obj.Core.Flags & (ProjectileObjectFlags.StaffGlow | ProjectileObjectFlags.Stopped | ProjectileObjectFlags.Attached);
        if (glowFlags == ProjectileObjectFlags.StaffGlow && _glows.Largest(obj.Core, world.Resources) is { } glow)
        {
            sink.AddMagicGlow(matrix.Translation, glow.Color, glow.Radius);
        }
        else if (glowFlags == (ProjectileObjectFlags.StaffGlow | ProjectileObjectFlags.Stopped) && IsInstant(obj)
            && _glows.Largest(obj.Core, world.Resources) is { } beam)
        {
            AddBeamGlow(sink, matrix, obj.Core.Anim1 * 0.1f, beam, ModelStates.ExtModel(obj, 0, time));
        }

        for (var slot = 0; slot < 3; slot++)
        {
            if (obj.Core.Model(slot) is var model and > 0)
            {
                sink.AddModel(model, matrix, ModelStates.ExtModel(obj, slot, time));
            }
        }
    }

    /// <summary>
    /// 100DBBB0: the muzzle offset of m_Data[6] — x, y, z from bytes 2, 1, 0 as (b/64 − 1)·127 — times
    /// u + 0.75·(u² − u), u = 1 − t/d over the d = byte 3 · 0.125 s it fades in (u = 1 without one).
    /// </summary>
    public static Vector3 MuzzleOffset(in ObjectCore core, float time)
    {
        var offset = DecodeOffset(core.Data6);
        if (offset == Vector3.Zero)
        {
            return Vector3.Zero;
        }

        var duration = (byte)(core.Data6 >> 24) * 0.125f;
        var s = 1 - (duration > 0 ? Math.Clamp(time / duration, 0, 1) : 0);
        return offset * (s + (0.75f * ((s * s) - s)));
    }

    // 100E0250: the instances get the matrix with the offset by the age in whole ticks, and ~m_Data[3].
    private static void RefreshInstances(ClientObject obj, ClientWorld world)
    {
        if (!ModelStates.HasInstances(obj))
        {
            return;
        }

        var ticks = ModelStates.RefreshTicks(obj, world);
        Matrix4x4 matrix;
        if (NodeAttachment.Node(obj.Core) > 0)
        {
            if (!NodeAttachClient.TryWorldMatrix(obj, world, out matrix))
            {
                return;
            }
        }
        else
        {
            matrix = ModelStates.ExtModelMatrix(obj, world, 1);
            matrix.Translation += MuzzleOffset(obj.Core, ticks * TickTime.Seconds);
        }

        ModelStates.RefreshInstances(obj, world, ticks, matrix, ExtModelWords.Color(obj.Core, 3));
    }

    private static bool IsInstant(ClientObject obj) =>
        obj.ClassName.Equals("Projectile_Instant", StringComparison.OrdinalIgnoreCase)
        || obj.ClassName.Equals("Instant", StringComparison.OrdinalIgnoreCase);

    // Decisions.md 58: an instant staff's beam (lightning, ice) runs anim1 / 10 along −X of the drawn
    // matrix, as its Electric or InstantTrail does; it gets a faint light along it, fading over DURATION.
    private static void AddBeamGlow(IRenderSink sink, in Matrix4x4 matrix, float length, ProjectileGlow glow, in ModelAnimation animation)
    {
        var fade = ProjectileGlow.BeamFade(animation.Time0, animation.Time1);
        var count = ProjectileGlow.BeamLightCount(length);
        if (fade <= 0 || count == 0)
        {
            return;
        }

        var back = -Vector3.Normalize(new Vector3(matrix.M11, matrix.M12, matrix.M13));
        var color = glow.BeamColor * fade;
        var radius = ProjectileGlow.BeamLightRadius(length, count);
        for (var i = 0; i < count; i++)
        {
            sink.AddMagicGlow(matrix.Translation + (back * (length * (i + 0.5f) / count)), color, radius);
        }
    }

    private static Vector3 DecodeOffset(int packed) => new(
        (((byte)(packed >> 16) / 128f) - 0.5f) * 254,
        (((byte)(packed >> 8) / 128f) - 0.5f) * 254,
        (((byte)packed / 128f) - 0.5f) * 254);
}

/// <summary>Client extrapolation for gravity arrows, including their velocity alignment (100BC2F0: GRAVITY in +376).</summary>
public sealed class BurstArrowClient : ProjectileClient
{
    protected override void Step(ClientObject obj, Data data)
    {
        var gravity = obj.Core.Friction;
        data.Velocity.Z -= gravity;
        if (data.Velocity.LengthSquared() <= 0)
        {
            return;
        }

        var x = Vector3.Normalize(data.Velocity);
        var helper = MathF.Abs(Vector3.Dot(x, Vector3.UnitZ)) < 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        var y = Vector3.Normalize(Vector3.Cross(helper, x));
        var z = Vector3.Cross(x, y);
        data.Matrix = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0,
            data.Matrix.M41, data.Matrix.M42, data.Matrix.M43, 1);
    }
}

/// <summary>
/// An object hung on a skeleton node of its parent (<see cref="NodeAttachment"/>): its matrix is the
/// local one by the node of the parent's pose at the frame, which the parent's copy gives
/// (<see cref="NodeAttachment.NodeMatrixMessage"/>).
/// </summary>
public static class NodeAttachClient
{
    public static bool TryWorldMatrix(ClientObject obj, ClientWorld world, out Matrix4x4 matrix)
    {
        matrix = default;
        var node = NodeAttachment.Node(obj.Core);
        if (node <= 0 || world[obj.Core.Parent] is not { } parent)
        {
            return false;
        }

        // A box a depth of nesting, kept by the world (review V9, C9-6): one a frame for every attached
        // object was garbage; a parent hung on its own parent asks again from inside this call. Not a
        // static: a server and a client of one process share no state (rule 4).
        var kept = world.Service(static _ => new MatrixBoxes());
        var answer = kept.Depth < kept.Boxes.Length ? kept.Boxes[kept.Depth] ??= new() : new();
        kept.Depth++;
        try
        {
            if (parent.Class.OnMessage(parent, world, new ObjectMessage(NodeAttachment.NodeMatrixMessage, node, Data: answer)) == 0)
            {
                return false;
            }

            matrix = NodeAttachment.WorldMatrix(obj.Core, answer.Value);
            return true;
        }
        finally { kept.Depth--; }
    }

    private sealed class MatrixBoxes
    {
        public readonly System.Runtime.CompilerServices.StrongBox<Matrix4x4>?[] Boxes = new System.Runtime.CompilerServices.StrongBox<Matrix4x4>?[8];
        public int Depth;
    }
}
