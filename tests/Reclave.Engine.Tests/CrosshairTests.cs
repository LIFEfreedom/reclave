using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

public class CrosshairTests
{
    [Theory]
    [InlineData(2, 8)]
    [InlineData(4, 12)]
    [InlineData(4, 16)]
    [InlineData(5, 20)]
    public void SniperZoomAndMouseSensitivityPredictBeforeTheServerReceivesInput(float first, float second)
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("review_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x123"),
                ("ZOOM1", first.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("ZOOM2", second.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            TestWorld.Node("review_ammo", ("RPGCLASS", "sniperammo"), ("ITEMTYPE", "0x123"), ("NUMITEMS", "10"))]));
        Assert.True(actor.Rpg.GiveItem(Assert.IsType<RpgWeapon>(factory.Create("review_bow"))).Accepted);
        Assert.True(actor.Rpg.GiveItem(Assert.IsType<RpgAmmo>(factory.Create("review_ammo"))).Accepted);
        actor.Rpg.Select(0, 0x20, forced: true); actor.Rpg.Select(1, 0x123, forced: true);
        actor.Rpg.Attribute("wait").Current = 0; play.Settle();
        var confirmed = MemoryMarshal.Read<CharacterState>(play.Client[actor.Index]!.State);
        Assert.True(confirmed.SniperMode); Assert.True(confirmed.SniperZoomReady);
        Assert.Equal(first, confirmed.SniperZoom1); Assert.Equal(second, confirmed.SniperZoom2);
        var previous = 1f;
        foreach (var zoom in new[] { first, second, 1f })
        {
            play.Input.Press(ControlButtons.Attack2); play.Input.Update(play.Time.Now);
            play.Client.Prediction.Predict(50, play.Time.Now + 0.05);
            var predicted = MemoryMarshal.Read<CharacterState>(play.Client.Prediction.State);
            Assert.Equal(previous, actor.State.Zoom);
            Assert.True(zoom == predicted.Zoom, $"expected={zoom}, actual={predicted.Zoom}, buttons={predicted.Buttons}, last={predicted.ZoomButtons}, ready={predicted.SniperZoomReady}, mode={predicted.SniperMode}, pending={play.Client.Controls.Milliseconds}, frames={play.Client.Prediction.Frames}");
            Assert.Equal(zoom > 1 ? 1 : 0, predicted.NoForward);
            // Повтор кадра делает rollback/replay, а удержание не меняет зум повторно.
            play.Client.Prediction.Predict(50, play.Time.Now + 0.05);
            Assert.Equal(zoom, MemoryMarshal.Read<CharacterState>(play.Client.Prediction.State).Zoom);
            for (var tick = 0; tick < 4; tick++) { play.Frame(); }
            Assert.Equal(zoom, actor.State.Zoom);

            var angles = actor.Motion.Angles;
            var turn = MathF.Round(8 * play.Input.MouseSpeedX * 65536) / 65536 / zoom;
            play.Input.Look(8, -8); play.Input.Update(play.Time.Now);
            play.Client.Prediction.Predict(50, play.Time.Now + 0.05);
            var look = EngineAngles.FromMatrix(play.Client.Prediction.WorldMatrix);
            Assert.Equal(angles.Y + turn, look.Y, 5);
            Assert.Equal(angles.Z + turn, look.Z, 5);
            Assert.Equal(angles, actor.Motion.Angles);
            play.Client.Prediction.Predict(50, play.Time.Now + 0.05);
            Assert.Equal(look, EngineAngles.FromMatrix(play.Client.Prediction.WorldMatrix));
            for (var tick = 0; tick < 4; tick++) { play.Frame(); }
            Assert.Equal(look.Y, actor.Motion.Angles.Y, 5);
            Assert.Equal(look.Z, actor.Motion.Angles.Z, 5);

            play.Input.Release(ControlButtons.Attack2);
            for (var tick = 0; tick < 4; tick++) { play.Frame(); }
            previous = zoom;
        }
        actor.Rpg.Attribute("wait").Current = 10; play.Frame();
        play.Input.Press(ControlButtons.Attack2); play.Frame(); Assert.Equal(1, actor.State.Zoom);
        Assert.Equal(1, MemoryMarshal.Read<CharacterState>(play.Client.Prediction.State).Zoom);
    }

    [Theory]
    [InlineData(2, 8, 1000, false)]
    [InlineData(4, 12, 1000, false)]
    [InlineData(5, 20, 1000, false)]
    [InlineData(2, 8, 14, false)]
    [InlineData(5, 20, 13, false)]
    [InlineData(2, 8, 60, true)]
    [InlineData(4, 12, 60, true)]
    [InlineData(5, 20, 60, true)]
    public void SecondaryAttackKeepsTheReticleVisibleThroughTheZoomCycle(float first, float second, float distance, bool crouch)
    {
        using var play = GamePlay.In([], world: TestBsp.Level(2000, 200,
            [TestBrush.Box(new Vector3(distance, -100, 0), new Vector3(distance + 10, 100, 200))]));
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("weapon_zoom", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"),
                ("BURST_FLAGS", "aiming+needammo"), ("SNIPER_FLAGS", "aiming+needammo"),
                ("LINKEDITEMTYPES", "0x123"), ("RANGE", "1024"), ("ZOOM1", first.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("ZOOM2", second.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            TestWorld.Node("arrows", ("RPGCLASS", "sniperammo"), ("ITEMTYPE", "0x123"), ("NUMITEMS", "10"))]));
        Assert.True(actor.Rpg.GiveItem(Assert.IsType<RpgWeapon>(factory.Create("weapon_zoom"))).Accepted);
        Assert.True(actor.Rpg.GiveItem(Assert.IsType<RpgAmmo>(factory.Create("arrows"))).Accepted);
        Assert.True(actor.Rpg.Select(0, 0x20, forced: true));
        Assert.True(actor.Rpg.Select(1, 0x123, forced: true));
        actor.Rpg.Attribute("wait").Current = 0;
        play.Settle();
        Assert.NotNull(actor.Rpg.Inventories[0].Equipped);
        foreach (var zoom in new[] { first, second, 1f })
        {
            play.Input.Press(ControlButtons.Attack2);
            if (crouch) { play.Input.Press(ControlButtons.Crouch); }
            for (var tick = 0; tick < 30; tick++)
            {
                play.Frame();
                var marker = Assert.Single(Draw(play).Markers);
                var predictedZoom = MemoryMarshal.Read<CharacterState>(play.Client.Prediction.State).Zoom;
                Assert.True(play.Client.TryGetCamera(out var camera));
                var matrix = camera.Matrix;
                var forward = new Vector3(matrix.M11, matrix.M12, matrix.M13);
                var up = new Vector3(matrix.M31, matrix.M32, matrix.M33);
                var vertical = 2 * MathF.Atan(MathF.Tan(camera.FieldOfView * MathF.PI / 360) * 0.75f);
                var projection = Matrix4x4.CreatePerspectiveFieldOfView(vertical, 4f / 3, 4, camera.FarPlane > 4 ? camera.FarPlane : 65536);
                var clip = Vector4.Transform(new Vector4(marker.Position, 1), Matrix4x4.CreateLookAt(matrix.Translation, matrix.Translation + forward, up) * projection);
                Assert.True(clip.W > 0 && Math.Abs(clip.X) < clip.W && Math.Abs(clip.Y) < clip.W && clip.Z >= 0 && clip.Z <= clip.W,
                    $"zoom={zoom}, fov={camera.FieldOfView}, eye={matrix.Translation}, marker={marker}, clip={clip}");
                if (predictedZoom > 1)
                {
                    Assert.InRange(Math.Abs(clip.X / clip.W), 0, 0.0001f);
                    Assert.InRange(Math.Abs(clip.Y / clip.W), 0, 0.0001f);
                }
            }
            Assert.Equal(zoom, actor.State.Zoom);
            play.Input.Release(ControlButtons.Attack2);
            play.Settle();
        }
    }

    [Theory]
    [InlineData("aiming", 1)]
    [InlineData("autoaim", 1)]
    [InlineData("", 0)]
    public void EquippedWeaponSendsTheReticleFlagOnlyToItsOwner(string flags, int expected)
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("crossbow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("FLAGS", flags))]));
        var weapon = Assert.IsType<RpgWeapon>(factory.Create("crossbow"));
        Assert.True(actor.Rpg.GiveItem(weapon).Accepted);
        actor.Rpg.Select(0, weapon.ItemType); actor.Rpg.Attribute("wait").Current = 0;
        for (var tick = 0; tick < 4; tick++) { play.Frame(); }
        Assert.Equal(expected, actor.State.AimFlags & 1);
        Assert.Equal(expected, MemoryMarshal.Read<CharacterState>(play.Client[actor.Index]!.State).AimFlags & 1);
        Assert.Equal(0, actor.StateFor(ObjectFlags.None).AimFlags);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WallSetsTheReticlePositionEvenWhenThePlayerModelIsHidden(bool predicted)
    {
        using var play = GamePlay.In([TestBrush.Box(new Vector3(60, -100, 0), new Vector3(70, 100, 200))]);
        Configure(play, predicted);
        var sink = Draw(play);
        var marker = Assert.Single(sink.Markers);
        Assert.Equal("CrossHair04", marker.Surface);
        Assert.Equal(50, marker.Position.X, 3);
        Assert.Equal(0, marker.Time);
    }

    [Theory]
    [InlineData(1, 0, 7 * 0.3875f)]
    [InlineData(1, 1, 7 * (0.4f + 150f / 850 * 0.6f))]
    [InlineData(2, 1, 3.5f * (0.15f + 250f / 1950 * 2.85f))]
    [InlineData(4, 1, 2.8f * 0.3875f)]
    [InlineData(8, 1, 2.1f * 0.3875f)]
    [InlineData(20, 1, 0.7f * 0.3875f)]
    public void DistanceZoomAndCameraModeSetTheWorldSize(float zoom, int mode, float radius)
    {
        using var play = GamePlay.In([], world: TestBsp.Level(1000, 200,
            [TestBrush.Box(new Vector3(300, -100, 0), new Vector3(310, 100, 200))]));
        var state = Configure(play, false); state.Zoom = zoom;
        MemoryMarshal.Write(play.Client[play.Client.PlayerObject]!.State, in state);
        CharacterClient.CameraSettings(play.Client).Mode = mode;
        Assert.InRange(Math.Abs(radius - Assert.Single(Draw(play).Markers).Radius), 0, 0.00001f);
    }

    [Theory]
    [InlineData(0x40000u, false)]
    [InlineData(0x80000u, false)]
    [InlineData(0x8000000u, false)]
    [InlineData(0x1000000u, false)]
    [InlineData(0x4000000u, false)]
    [InlineData(0x2000000u, false)]
    [InlineData(0u, true)]
    public void DeathHiddenBlockingControllingAndNoHudSuppressTheReticle(uint flags, bool noHud)
    {
        using var play = GamePlay.In([]);
        var state = Configure(play, false);
        var player = play.Client[play.Client.PlayerObject]!;
        player.Core.Flags |= (ObjectFlags)flags;
        if (noHud) { state.Options |= CharacterOptions.NoHud; MemoryMarshal.Write(player.State, in state); }
        Assert.Empty(Draw(play).Markers);
    }

    [Fact]
    public void CharacterUnderTheRayUsesTheRedSurfaceFrameAndWallOccludesIt()
    {
        using var play = GamePlay.In([], objects: [TestWorld.Node("target", ("CLASSNAME", "Character"),
            ("ORIGIN", "80,0,1"), ("PHYS_WIDTH", "13"), ("PHYS_HEIGHT", "40"), ("PHYS_NOGRAVITY", "1"))]);
        Configure(play, false);
        Assert.Equal(1, Assert.Single(Draw(play).Markers).Time);
        var target = Assert.Single(play.Server.Objects.OfType<CharacterObject>(), o => o.Index != play.Client.PlayerObject);
        var remote = new RecordingSink(); play.Client[target.Index]!.Class.OnRender(play.Client[target.Index]!, play.Client, remote);
        Assert.Empty(remote.Markers);
        play.Server.Create(TestWorld.Node("wall", ("CLASSNAME", "Probe"), ("ORIGIN", "40,0,65"),
            ("PHYSPRIM0", "BOX,2,20,80,0,0,0,,PHYSMODEL,0")));
        for (var tick = 0; tick < 4; tick++) { play.Frame(); }
        Configure(play, false);
        Assert.Equal(0, Assert.Single(Draw(play).Markers).Time);
    }

    [Fact]
    public void PredictedPositionWinsOverTheDelayedServerCopy()
    {
        using var play = GamePlay.In([], lag: 3, world: TestBsp.Level(1000, 200, []));
        play.Input.SetMove(Vector3.UnitX);
        for (var tick = 0; tick < 5; tick++) { play.Frame(); }
        Configure(play, true);
        var player = play.Client[play.Client.PlayerObject]!;
        Assert.True(Math.Abs(play.Head.X - player.WorldMatrix.Translation.X) > 1);
        Assert.Equal(play.Head.X + 540, Assert.Single(Draw(play).Markers).Position.X, 3);
    }

    private static CharacterState Configure(GamePlay play, bool predicted)
    {
        if (!predicted) { play.Client.Prediction.Enabled = false; play.Client.Prediction.Predict(0); }
        var player = play.Client[play.Client.PlayerObject]!;
        var state = MemoryMarshal.Read<CharacterState>(predicted ? play.Client.Prediction.State : player.State);
        state.AimFlags = 1; state.AimRange = 500; state.Zoom = 1; state.Opacity = 255; state.CameraFade = 100;
        MemoryMarshal.Write(predicted ? play.Client.Prediction.State : player.State, in state);
        return state;
    }

    private static RecordingSink Draw(GamePlay play)
    {
        var sink = new RecordingSink(); var player = play.Client[play.Client.PlayerObject]!;
        player.Class.OnRender(player, play.Client, sink);
        return sink;
    }

    private sealed record Marker(string Surface, Vector3 Position, float Radius, float Time);
    private sealed class RecordingSink : IRenderSink
    {
        public List<Marker> Markers { get; } = [];
        public void AddBillboard(string surface, Vector3 position, float radius, float time) => Markers.Add(new(surface, position, radius, time));
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) { }
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }
}
