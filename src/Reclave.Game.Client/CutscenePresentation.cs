using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Game.Characters;

namespace Reclave.Game.Client;

public sealed class GameClient : ClientClass<GameState>
{
    public override void OnCreate(ClientObject obj, ClientWorld world) => OnUpdated(obj, world);
    public override void OnUpdated(ClientObject obj, ClientWorld world) => world.TimeLeap = MemoryMarshal.Read<GameState>(obj.State).TimeLeap;
}

public static class CutscenePresentation
{
    private sealed class CameraQueries { public HashSet<int> Seen { get; } = []; }

    public static bool TryCamera(ClientObject obj, ClientWorld world, out Matrix4x4 matrix)
    {
        matrix = default;
        var seen = world.Service(static _ => new CameraQueries()).Seen;
        if (!seen.Add(obj.Index)) { return false; }
        try
        {
            if (obj.WaitsForParent) { return false; }
            if (obj.Class is AttachClient attach)
            {
                var view = attach.View(obj);
                var now = world.ServerTick + world.Fraction;
                var time = AttachMotion.Time(world.AttachWorld(), view, now);
                if (view.State.JumpTick > 0 && time > view.State.JumpTick * 0.05f && world[view.State.JumpTarget] is { } next
                    && next.Generation == view.State.JumpGeneration)
                { return TryCamera(next, world, out matrix); }
                matrix = AttachClient.FrameMatrix(obj, world); return true;
            }
            if (obj.Class is CharacterClient)
            {
                if (!obj.Class.OnCamera(obj, world, out var camera)) { return false; }
                matrix = camera.Matrix; return true;
            }
            matrix = world.InterpolatedMatrix(obj); return true; // ReviewV9 C9-3: as drawn, over the update's ticks
        }
        finally { seen.Remove(obj.Index); }
    }

    public static bool Cinematic(ClientWorld world)
    {
        var forced = world.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget);
        if (world[forced] is { } camera && camera.Generation == world.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration)) { return true; }
        if (world[world.PlayerObject] is not { Class: CharacterClient } player || (player.Core.Flags & CharacterFlags.CutsceneCamera) == 0) { return false; }
        var state = MemoryMarshal.Read<CharacterState>(player.State);
        return state.CutsceneTarget == 0 || world[state.CutsceneTarget] is { } target && target.Generation == state.CutsceneGeneration;
    }

    // A loop, not FirstOrDefault: the HUD and the fade ask every frame (ReviewV4 #242).
    public static GameState State(ClientWorld world)
    {
        foreach (var obj in world.Objects)
        {
            if (obj.Class is GameClient) { return MemoryMarshal.Read<GameState>(obj.State); }
        }
        return default;
    }

    public static void RenderBorders(ClientWorld world, IOverlaySink sink)
    {
        var settings = world.Files?.Presentation ?? new PresentationSettings();
        var width = settings.BorderX * 320;
        var height = settings.BorderY * 240;
        if (Cinematic(world))
        {
            var start = world[world.PlayerObject] is { Class: CharacterClient } player ? MemoryMarshal.Read<CharacterState>(player.State).CutsceneTick : world.ServerTick - 20;
            height = Math.Min(240, height + 66 * Math.Clamp((world.ServerTick + world.Fraction - start) * 0.05f, 0, 1));
        }
        if (width > 0) { sink.Rectangle(new Vector4(0, 0, width, 480), 0xFF000000); sink.Rectangle(new Vector4(640 - width, 0, width, 480), 0xFF000000); }
        if (height > 0) { sink.Rectangle(new Vector4(0, 0, 640, height), 0xFF000000); sink.Rectangle(new Vector4(0, 480 - height, 640, height), 0xFF000000); }
    }

    public static void RenderFade(ClientWorld world, IOverlaySink sink)
    {
        var color = State(world).Color(world.ServerTick + world.Fraction);
        if ((color >> 24) != 0) { sink.Rectangle(new Vector4(0, 0, 640, 480), color); }
        world.Sound?.SetWorldVolume(1 - (color >> 24) / 255f);
    }
}
