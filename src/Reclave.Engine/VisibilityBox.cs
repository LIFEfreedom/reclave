using System.Numerics;
using Reclave.Engine.Physics;

namespace Reclave.Engine;

/// <summary>
/// The visibility box an object keeps of its model's local box (slot 43, GW:100DAD90, into
/// +96…+101): every bound in units of 8 — fistp of v/8 − 0.5 for the minimum and of v/8 + 0.5 for the
/// maximum, rounding half to even, so the minimum goes down and the maximum up to a multiple of 8 and
/// a bound already on one stays. The scene graph links the object by this box, moved or turned as the
/// object is (GW:100DC8D0), so an object a unit in front of a portal is linked on that side: the
/// magic barrier of The_Guardian (fps_saver_gfx, 0.5 in front of user portal 1) is drawn while the
/// portal is closed. The original keeps the units in int8 (±1 024); the remake does not clip them, so a
/// larger box stays whole and is never culled where the original's would draw.
/// </summary>
public static class VisibilityBox
{
    public static Box3 Of(in Box3 local) => new(
        new Vector3(Down(local.Min.X), Down(local.Min.Y), Down(local.Min.Z)),
        new Vector3(Up(local.Max.X), Up(local.Max.Y), Up(local.Max.Z)));

    private static float Down(float value) => MathF.Round(value * 0.125f - 0.5f, MidpointRounding.ToEven) * 8;

    private static float Up(float value) => MathF.Round(value * 0.125f + 0.5f, MidpointRounding.ToEven) * 8;
}
