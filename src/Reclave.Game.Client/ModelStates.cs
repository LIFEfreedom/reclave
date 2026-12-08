using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;

namespace Reclave.Game.Client;

/// <summary>
/// The animation states the carriers' drawings share (analysis/work/stage57/research-carriers.md §A):
/// a <c>model</c>'s (GameClasses.dll 10037A80), an Ext_Model's (100DC580) and its matrix (100DDD40),
/// and the client tick that hands the slots' instances the carrier's matrix (100DDEA0, 10027C40).
/// </summary>
public static class ModelStates
{
    /// <summary>
    /// The per-slot offsets of RANDPERMODEL's seeds: the first three numbers of rand() from seed 1
    /// (41, 18 467, 6 334). The original adds a fresh rand() of the client to anim0 at every slot of
    /// every frame, so the seed changes each frame; the remake keeps the seed per slot instead. No data
    /// sets RANDPERMODEL.
    /// </summary>
    public static int RandomPerModelOffset(int slot) => MFloatRandom.Words[slot];

    /// <summary>
    /// 10037A80, the state of a <c>model</c>: time0 the age with the frame's fraction, time1 ANIM2
    /// (unsigned ticks)·0.05, anim0/1 ANIM0/1, COLORS3 the model's render parameter (~m_Data[3], 0x1012),
    /// the other colours white; the instance and the client data of <paramref name="instanceSlot"/>
    /// — always 0 for a <c>model</c>, whose three slots share slot 0's.
    /// </summary>
    public static ModelAnimation Model(ClientObject obj, ClientWorld world, int slot, int instanceSlot = 0) => new()
    {
        Time0 = world.AnimationTime(obj),
        Time1 = (ushort)obj.Core.Anim2 * TickTime.Seconds,
        Anim0 = obj.Core.Anim0,
        Anim1 = obj.Core.Anim1,
        Colors3 = ~(uint)obj.Core.Data3,
        Flags = obj.Core.Flags,
        Slot = slot,
        Instance = obj.ModelInstance(instanceSlot),
        ClientData = obj.SlotData(instanceSlot),
    };

    /// <summary>
    /// 100DC580, the state of an Ext_Model's <paramref name="slot"/> at <paramref name="time"/> (its
    /// age with the fraction, the same for the three slots): time1 DURATION as ticks·0.05 (0 without
    /// one), anim0 — with RANDPERMODEL plus <see cref="RandomPerModelOffset"/>, a sum in 16 bits —,
    /// anim1, ANIMATTR0/1 and COLORS0…3 from the data words (<see cref="ExtModelWords"/>; an Explosion's
    /// first three are its RADIUS, WALLMARK and ~LIGHTCOLOR, as its data words hold them), the slot's
    /// own instance and client data.
    /// </summary>
    public static ModelAnimation ExtModel(ClientObject obj, int slot, float time)
    {
        ref readonly var core = ref obj.Core;
        var anim0 = core.Anim0;
        if ((core.Flags & ExtModelObjectFlags.RandomPerModel) != 0)
        {
            anim0 = unchecked((short)(ushort)(anim0 + RandomPerModelOffset(slot)));
        }

        return new ModelAnimation
        {
            Time0 = time,
            Time1 = (ushort)core.Anim2 * TickTime.Seconds,
            Anim0 = anim0,
            Anim1 = core.Anim1,
            Attribute0 = ExtModelWords.AnimationAttribute(core, 0),
            Attribute1 = ExtModelWords.AnimationAttribute(core, 1),
            Colors0 = ExtModelWords.Color(core, 0),
            Colors1 = ExtModelWords.Color(core, 1),
            Colors2 = ExtModelWords.Color(core, 2),
            Colors3 = ExtModelWords.Color(core, 3),
            Flags = core.Flags,
            Slot = slot,
            Instance = obj.ModelInstance(slot),
            ClientData = obj.SlotData(slot),
        };
    }

    /// <summary>
    /// 100DDD40: the matrix an Ext_Model draws its slots at — the current one at a whole tick, else the
    /// one interpolated between the last two —, then with NoRot the identity's axes (the translation
    /// stays) or with ZRot only its heading: Z = (0, 0, 1) and the axes made again from it and Y
    /// (<see cref="KeepHeading"/>).
    /// </summary>
    public static Matrix4x4 ExtModelMatrix(ClientObject obj, ClientWorld world, float fraction)
    {
        var matrix = ExtModelAxes(obj.Core.Flags, fraction >= 1 ? obj.WorldMatrix : world.InterpolatedMatrix(obj));
        // Hung on the character a guest predicts (the staff's shield): with its model, not the server's copy.
        matrix.Translation += world.PredictionLead(obj, fraction >= 1);
        return matrix;
    }

    /// <summary>NoRot and ZRot of 100DDD40 applied to a matrix.</summary>
    public static Matrix4x4 ExtModelAxes(ObjectFlags flags, Matrix4x4 matrix)
    {
        if ((flags & ExtModelObjectFlags.NoRotation) != 0)
        {
            var translation = matrix.Translation;
            matrix = Matrix4x4.Identity;
            matrix.Translation = translation;
        }
        else if ((flags & ExtModelObjectFlags.ZRotation) != 0)
        {
            matrix = KeepHeading(matrix);
        }

        return matrix;
    }

    /// <summary>
    /// Row 2 := (0, 0, 1), then RecreateMatrix(2, 1) (GameClasses.dll 100204C0): X = norm(Y × Z),
    /// Y = Z × X — what is left is the heading. A Y along Z leaves X and Y zero, as the original's.
    /// </summary>
    public static Matrix4x4 KeepHeading(in Matrix4x4 matrix)
    {
        var z = Vector3.UnitZ;
        var y = new Vector3(matrix.M21, matrix.M22, matrix.M23);
        var x = Vector3.Cross(y, z);
        var length = x.Length();
        x = length == 0 ? Vector3.Zero : x / length;
        y = Vector3.Cross(z, x);
        return new Matrix4x4(
            x.X, x.Y, x.Z, matrix.M14,
            y.X, y.Y, y.Z, matrix.M24,
            z.X, z.Y, z.Z, matrix.M34,
            matrix.M41, matrix.M42, matrix.M43, matrix.M44);
    }

    /// <summary>
    /// A client tick of the slots' instances (vt+28 from 100DDEA0 and 10027C40): each one there gets
    /// the carrier, the whole ticks of its time, <paramref name="matrix"/>, 1 and <paramref name="flags"/>,
    /// when it wants a refresh.
    /// </summary>
    public static void RefreshInstances(ClientObject obj, ClientWorld world, int ticks, in Matrix4x4 matrix, uint flags)
    {
        for (var slot = 0; slot < 3; slot++)
        {
            if (obj.ModelInstance(slot) is { } instance && instance.NeedsRefresh(obj, world))
            {
                instance.Refresh(new ModelInstanceRefresh(obj, world, ticks, matrix, 1, flags));
            }
        }
    }

    /// <summary>Whether any slot of the object keeps an instance (a refresh that needs work first can skip it).</summary>
    public static bool HasInstances(ClientObject obj) => obj.ModelInstance(0) is not null || obj.ModelInstance(1) is not null || obj.ModelInstance(2) is not null;

    /// <summary>Whole ticks of the carrier's age at the tick being refreshed: (int)(tick − animation tick).</summary>
    public static int RefreshTicks(ClientObject obj, ClientWorld world) => (int)(world.RefreshTick - obj.Core.AnimationTick);
}
