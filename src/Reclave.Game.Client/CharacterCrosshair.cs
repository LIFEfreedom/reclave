using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;
using Reclave.Game.Characters;

namespace Reclave.Game.Client;

/// <summary>GC:1015BB40/100F1AB0: CrossHair04 на луче оружия, размер по дистанции и зуму.</summary>
internal static class CharacterCrosshair
{
    public static void Render(ClientWorld world, int index, in ObjectCore core, in CharacterState state,
        in Matrix4x4 aim, CharacterCameraSettings settings, IRenderSink sink)
    {
        if ((state.AimFlags & 1) == 0 || state.Opacity == 0 || (state.Options & CharacterOptions.NoHud) != 0
            || (core.Flags & (CharacterFlags.Dead | CharacterFlags.Noclip | CharacterFlags.Blocking
                | CharacterFlags.Controlling | CharacterFlags.CutsceneCamera | (ObjectFlags)0x2000000)) != 0
            || CutscenePresentation.Cinematic(world)) { return; }

        var direction = new Vector3(aim.M11, aim.M12, aim.M13);
        var origin = aim.Translation;
        var range = state.AimRange * 1.1f;
        var point = origin + direction * range;
        var hit = CollisionInfo.Create() with { TraceMode = 2 };
        world.Physics.IntersectLine(origin, point, CollisionFlags.None, (CollisionFlags)0x27, (MediumFlags)3, index, true, ref hit);
        if (hit.IsHit) { point = hit.Point; range *= hit.Time; }
        var radius = Radius(range, state.Zoom, CharacterCamera.ModeOf(core, state, settings.Mode) == 0);
        if (radius <= 0) { return; }
        // Вблизи отступ не должен уводить точку за камеру или её ближнюю плоскость.
        // Кадры 0/1 самой поверхности — зелёный/красный.
        sink.AddBillboard("CrossHair04", point - direction * Math.Min(10, range * 0.5f), radius,
            hit.IsHit && world[hit.Object]?.Class is CharacterClient ? 1 : 0);
    }

    private static float Radius(float distance, float zoom, bool firstPerson)
    {
        if (zoom == 1 && !firstPerson)
        {
            return 7 * (distance <= 50 ? Between(distance, 0, 50, 0.15f, 0.2f)
                : distance <= 150 ? Between(distance, 50, 150, 0.2f, 0.4f)
                : distance <= 1000 ? Between(distance, 150, 1000, 0.4f, 1)
                : distance <= 2000 ? Between(distance, 1000, 2000, 1, 2) : 1);
        }
        if (zoom == 2)
        {
            return 3.5f * (distance <= 15 ? Between(distance, 0, 15, 0, 0.02f)
                : distance <= 20 ? Between(distance, 15, 20, 0.02f, 0.03f)
                : distance <= 50 ? Between(distance, 20, 50, 0.03f, 0.15f)
                : distance <= 2000 ? Between(distance, 50, 2000, 0.15f, 3) : 1);
        }
        var scale = zoom switch { 1 => 7, 3 or 4 or 5 => 2.8f, 8 => 2.1f, 12 => 1.4f, 16 => 1.05f, 20 => 0.7f, _ => 7 };
        if (zoom != 1 && scale == 7) { return scale; }
        return scale * (distance <= 20 ? Between(distance, 0, 20, 0, 0.02f)
            : distance <= 50 ? Between(distance, 20, 50, 0.02f, 0.1f)
            : distance <= 200 ? Between(distance, 50, 200, 0.1f, 0.3f)
            : distance <= 1000 ? Between(distance, 200, 1000, 0.3f, 1)
            : zoom == 20 && distance <= 1500 ? Between(distance, 1000, 1500, 1, 2)
            : zoom == 20 && distance <= 2000 ? Between(distance, 1500, 2000, 2, 3) : 1);
    }

    private static float Between(float value, float start, float end, float low, float high) =>
        low + (high - low) * Math.Clamp((value - start) / (end - start), 0, 1);
}
