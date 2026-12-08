using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Tests;
using Reclave.Game.Client;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class PredictedAttachmentTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void AStaffShieldOnAWalkingPredictedHeroStaysWithTheDrawnModel(int lag)
    {
        // The staff's shield hangs on its carrier as an ordinary child (node 0): its matrix is composed
        // from the server's copy of the hero, which a guest far behind the server draws ahead by the
        // whole lead. The shield used to trail the walking model by that lead.
        using var play = GamePlay.With([("MODEL", "shieldbox"), ("CAMERA_FADE_OFFSET", "0")], files =>
        {
            files.AddXmd("XMD:shieldbox", CombatTests.Model([], [Vector3.Zero]));
            files.AddXmd("XMD:shieldfx", CombatTests.Model([], [Vector3.Zero]));
        }, lag: lag);
        play.Settle();
        var hero = play.Client.PlayerObject;
        var shield = play.Server.Create(TestWorld.Node("fx", ("CLASSNAME", "StaffShield"), ("MODEL0", "shieldfx")), play.Server.WorldMatrix(hero), hero);
        play.Server.SetParent(shield, hero);
        play.Input.SetMove(Vector3.UnitX);
        for (var i = 0; i < 8; i++) { play.Frame(); }

        Assert.True(play.Client.Prediction.HasHead);
        var copy = play.Client[hero]!;
        var lead = play.Client.Prediction.WorldMatrix.Translation - copy.WorldMatrix.Translation;
        Assert.True(lag == 0 || lead.X > 20, $"lead {lead}");
        var model = play.Client.Prediction.WorldMatrix.Translation + play.Client.Prediction.VisualOffset;

        var shieldCopy = play.Client[shield]!;
        var sink = new Sink();
        shieldCopy.Class.OnRender(shieldCopy, play.Client, sink);
        var drawn = Assert.Single(sink.Matrices).Translation;
        Assert.True(Vector3.Distance(model, drawn) < 0.01f, $"shield {drawn}, model {model}, lead {lead}");
        Assert.True(Vector3.Distance(model, ModelStates.ExtModelMatrix(shieldCopy, play.Client, 1).Translation) < 0.01f);
    }

    private sealed class Sink : IRenderSink
    {
        public List<Matrix4x4> Matrices { get; } = [];
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Matrices.Add(matrix);
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }
}
