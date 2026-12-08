using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class Stage68RenderingTests
{
    [Theory]
    [InlineData("0", 1)]
    [InlineData("1", 0)]
    [InlineData("2", 1)]
    public void ReplicatedNoShadowSuppressesShadowWithoutSuppressingBody(string value, int shadows)
    {
        var files = TestWorld.Files();
        files.AddXmd("XMD:shadowbox", CombatTests.Model([], [Vector3.Zero]));
        using var harness = new Harness(1, files: files);
        harness.Load();
        var actor = Assert.IsType<CharacterObject>(harness.World[harness.World.Create(TestWorld.Node("npc",
            ("CLASSNAME", "Character"), ("MODEL", "shadowbox"), ("ORIGIN", "0,0,1"), ("NO_SHADOW", value)))]);
        for (var i = 0; i < 8; i++) { harness.Frame(); }
        var world = harness.Clients[0].World;
        var copy = world[actor.Index]!;
        var sink = new Sink();
        copy.Class.OnRender(copy, world, sink);
        Assert.Equal(1, sink.Bodies);
        Assert.Equal(shadows, sink.Shadows);
        Assert.True(ServerWorld.EvalKey(actor, new RegistryNode("NO_SHADOW", "0")));
        harness.Frame();
        sink = new Sink();
        copy.Class.OnRender(copy, world, sink);
        Assert.Equal(1, sink.Bodies); Assert.Equal(1, sink.Shadows);
    }

    private sealed class Sink : IRenderSink
    {
        public int Bodies { get; private set; }
        public int Shadows { get; private set; }
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Bodies++;
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) => Bodies++;
        public void AddDropShadow(Vector3 position, float alpha)
        { Assert.True(alpha is > 0 and <= 1); Shadows++; }
    }
}
