using System.Numerics;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Engine;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CameraShakeTests
{
    [Fact]
    public void ShakeIsDeterministicOrthonormalAndEndsWithItsDuration()
    {
        var state = new CharacterState { Clock = 112, ShakeStart = 100, ShakeDuration = 40, ShakeStrength = 12, ShakeSpeed = 5 };
        var original = Matrix4x4.CreateRotationX(25 * MathF.PI / 180) * Matrix4x4.CreateRotationZ(40 * MathF.PI / 180);
        original.Translation = new(12, -30, 7);
        var shaken = CharacterCamera.Shake(original, state, 0.25f);
        Assert.Equal(shaken, CharacterCamera.Shake(original, state, 0.25f));
        Assert.NotEqual(original.Translation, shaken.Translation);
        var x = new Vector3(shaken.M11, shaken.M12, shaken.M13);
        var y = new Vector3(shaken.M21, shaken.M22, shaken.M23);
        var z = new Vector3(shaken.M31, shaken.M32, shaken.M33);
        Assert.Equal(1, x.Length(), 6); Assert.Equal(1, y.Length(), 6); Assert.Equal(1, z.Length(), 6);
        Assert.Equal(0, Vector3.Dot(x, y), 6); Assert.Equal(0, Vector3.Dot(y, z), 6);
        Assert.Equal(original, CharacterCamera.Shake(original, state with { Clock = 141 }, 0));
        Assert.Equal(original.Translation, CharacterCamera.Shake(original, state with { Clock = 100 }, 0).Translation);
    }

    [Fact]
    public void CutsceneCameraUsesTheCharactersShakeForEveryConsumer()
    {
        using var play = GamePlay.In([], objects: [TestWorld.Node("cam", ("CLASSNAME", "engine_path"), ("TARGETNAME", "cam"), ("ORIGIN", "80,0,50"))]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var cam = Assert.Single(play.Server.FindAll("cam"));
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, cam.Index));
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CameraShake));
        play.Frame(8);
        Assert.True(play.Client.TryGetCamera(out var first));
        Assert.True(play.Client.TryGetCamera(out var second));
        Assert.Equal(first, second);
        Assert.NotEqual(play.Server.WorldMatrix(cam.Index).Translation, first.Matrix.Translation);
    }

    [Fact]
    public void ItemFlagsAndLightDoNotOverwriteEachOther()
    {
        var state = new CharacterState { WeaponFlags = 0xA4, WeaponLight = 73, ShieldFlags = 8, ShieldLight = 211 };
        state.WeaponFlags &= unchecked((byte)~CharacterItemFlags.EvolveClientTrail);
        state.ShieldLight = 0;
        Assert.Equal((byte)0xA0, state.WeaponFlags);
        Assert.Equal((byte)73, state.WeaponLight);
        Assert.Equal((byte)8, state.ShieldFlags);
    }
}
