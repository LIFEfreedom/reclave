using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Xunit;
using static Reclave.Engine.Tests.PhysicsTests;

namespace Reclave.Engine.Tests;

/// <summary>
/// $player with two players (decisions.md 62; ReviewV10 W-1): a level's script takes the controls and
/// gives them back in records seconds apart, so they all have to reach one and the same hero.
/// </summary>
public sealed class CoopScriptTests
{
    private const int Note = 0x4000;

    private static RegistryNode Path(string name, params (string Key, string Value)[] keys) => TestWorld.Node(name,
        [("CLASSNAME", "engine_path"), ("TARGETNAME", name), ("ORIGIN", "0,0,50"), .. keys]);

    // Two players, the first far from the paths and the second beside them, and a character nobody plays.
    private static (ServerWorld World, ProbeObject Far, ProbeObject Near, ProbeObject Npc) Start(params RegistryNode[] objects)
    {
        var world = Room(null, "Probe", [.. objects, Probe("far", "80,0,50", ""), Probe("near", "10,0,50", ""), Probe("npc", "0,10,50", "")]);
        var far = Find(world, "far");
        var near = Find(world, "near");
        world.SetPlayerObject(0, far.Index);
        world.SetPlayerObject(1, near.Index);
        return (world, far, near, Find(world, "npc"));
    }

    private static void Impulse(ServerWorld world, string path, ServerObject sender, int value = 1) =>
        world.Send(world.FindAll(path).Single().Index, new ObjectMessage(ObjectMessages.Impulse, value, 0, sender.Index));

    private static void Place(ServerWorld world, ServerObject who, float x) =>
        world.Physics.Arrange(who.Index, Matrix4x4.CreateTranslation(x, 0, 50), default);

    private static int[] Notes(ProbeObject probe) => [.. probe.Messages.Where(m => m.Code == Note).Select(m => m.Param0)];

    private static void Run(ServerWorld world, int ticks) { for (var i = 0; i < ticks; i++) { world.Simulate(); } }

    [Fact]
    public void ARunIsAboutThePlayerWhoStartedIt()
    {
        var (world, far, near, _) = Start(Path("scene", ("TIMEDMESSAGE0", "0;0x4000;$player;1"), ("TIMEDMESSAGE1", "0.5;0x4000;$player;2")));
        Impulse(world, "scene", far);
        Run(world, 5);
        // The partner walks into the same trigger while the scene is on.
        Impulse(world, "scene", near);
        Run(world, 10);
        Assert.Equal([1, 2], Notes(far));
        Assert.Empty(Notes(near));
    }

    [Fact]
    public void ARunNoPlayerStartedKeepsTheNearestUntilItBeginsAgain()
    {
        var (world, far, near, npc) = Start(Path("scene", ("TIMEDMESSAGE0", "0;0x4000;$player;1"), ("TIMEDMESSAGE1", "0.5;0x4000;$player;2"), ("FLAGS", "autoreset")));
        Impulse(world, "scene", npc);
        Run(world, 5);
        Place(world, near, 90);
        Place(world, far, 5);
        Run(world, 10);
        Assert.Equal([1, 2], Notes(near));
        Assert.Empty(Notes(far));

        Assert.False(((AttachObject)world.FindAll("scene").Single()).IsRunning);
        Impulse(world, "scene", npc);
        Run(world, 15);
        Assert.Equal([1, 2], Notes(near));
        Assert.Equal([1, 2], Notes(far));
    }

    [Theory]
    [InlineData("TIMEDMESSAGE1", "0.2;0x110;next;1")]
    [InlineData("JUMP", "0.2,next")]
    public void APathStartedByARunKeepsItsPlayer(string key, string value)
    {
        var (world, far, near, npc) = Start(Path("scene", ("TIMEDMESSAGE0", "0;0x4000;$player;1"), (key, value)),
            Path("next", ("TIMEDMESSAGE0", "0.1;0x4000;$player;2")));
        Impulse(world, "scene", npc);
        Run(world, 1);
        Place(world, near, 90);
        Place(world, far, 5);
        Run(world, 12);
        Assert.Equal([1, 2], Notes(near));
        Assert.Empty(Notes(far));
    }

    [Fact]
    public void APathThatWaitsIsAboutThePlayerWhoLetsItGo()
    {
        // The checkpoints' CP1count: it starts with the level, stops and waits for a hero.
        var (world, far, near, _) = Start(Path("scene", ("TIMEDMESSAGE0", "0;1;;5"), ("TIMEDMESSAGE1", "0.1;0x4000;$player;1"),
            ("TIMEDMESSAGE2", "0.4;0x4000;$player;2"), ("FLAGS", "autostart")));
        Run(world, 3);
        Impulse(world, "scene", far, 5);
        Run(world, 10);
        Assert.Equal([1, 2], Notes(far));
        Assert.Empty(Notes(near));
    }

    [Fact]
    public void ARunFollowsItsPlayerIntoANewBodyAndLeavesOneWhoLeft()
    {
        var (world, far, near, npc) = Start(Path("scene", ("TIMEDMESSAGE0", "0;0x4000;$player;1"), ("TIMEDMESSAGE1", "0.3;0x4000;$player;2"),
            ("TIMEDMESSAGE2", "0.6;0x4000;$player;3")));
        Impulse(world, "scene", far);
        Run(world, 2);
        world.SetPlayerObject(0, npc.Index);
        Run(world, 6);
        Assert.Equal([1], Notes(far));
        Assert.Equal([2], Notes(npc));

        world.RemovePlayer(world.Players[0]!);
        Run(world, 7);
        Assert.Equal([2], Notes(npc));
        Assert.Equal([3], Notes(near));
    }

    private static int Harms(ProbeObject probe) => probe.Messages.Count(m => m is { Code: GameMessages.AiImpulse, Param0: 7 });

    // ReviewV11 W11-3: the shark of Ark_Amar bites 13.5 s after the guest swam out. He left, and the bite
    // killed the host on dry land. The rest of the script still goes on with the one who stayed.
    [Theory]
    [InlineData("path", false)]
    [InlineData("path", true)]
    [InlineData("chain", false)]
    [InlineData("chain", true)]
    [InlineData("jump", false)]
    [InlineData("jump", true)]
    [InlineData("relay", false)]
    [InlineData("relay", true)]
    [InlineData("trigger", false)]
    [InlineData("trigger", true)]
    public void TheHarmOfAScriptIsForTheOneWhoStartedItAndForNobodyElse(string way, bool leaves)
    {
        const string Harm = "0x111;$player;7;5000";
        RegistryNode[] objects = way switch
        {
            "path" => [Path("scene", ("TIMEDMESSAGE0", "0.4;0x4000;$player;1"), ("TIMEDMESSAGE1", "0.6;" + Harm))],
            // The run has already gone over to the other player when it starts the next one.
            "chain" => [Path("scene", ("TIMEDMESSAGE0", "0.4;0x4000;$player;1"), ("TIMEDMESSAGE1", "0.5;0x110;next;1")),
                Path("next", ("TIMEDMESSAGE0", "0.1;" + Harm))],
            "jump" => [Path("scene", ("TIMEDMESSAGE0", "0.4;0x4000;$player;1"), ("JUMP", "0.5,next")),
                Path("next", ("TIMEDMESSAGE0", "0.1;" + Harm))],
            // Sanctuary's levers: the path begins when the trigger's delay is over.
            "relay" => [TestWorld.Node("scene", ("CLASSNAME", "Trigger_Ext"), ("TARGETNAME", "scene"), ("DELAY", "0.4"),
                    ("MESSAGE_DELAYED0", "0x4000;$player;1"), ("MESSAGE_DELAYED1", "0x110;next;1")),
                Path("next", ("TIMEDMESSAGE0", "0.1;" + Harm))],
            // The abyss of The_Guardian.
            _ => [TestWorld.Node("scene", ("CLASSNAME", "Trigger_Ext"), ("TARGETNAME", "scene"), ("DELAY", "0.4"),
                ("MESSAGE_DELAYED0", "0x4000;$player;1"), ("MESSAGE_DELAYED1", Harm))],
        };
        var (world, far, near, _) = Start(objects);
        Impulse(world, "scene", far);
        Run(world, 2);
        if (leaves) { world.RemovePlayer(world.Players[0]!); world.Destroy(far.Index); }
        Run(world, 30);
        Assert.Equal(leaves ? [] : [1], Notes(far));
        Assert.Equal(leaves ? [1] : [], Notes(near));
        Assert.Equal(leaves ? 0 : 1, Harms(far));
        Assert.Equal(0, Harms(near));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheHarmOfAScriptNoPlayerStartedIsForTheNearest(bool trigger)
    {
        var (world, far, near, npc) = Start(trigger
            ? TestWorld.Node("scene", ("CLASSNAME", "Trigger_Ext"), ("TARGETNAME", "scene"), ("DELAY", "0.4"), ("MESSAGE_DELAYED0", "0x111;$player;7;5000"))
            : Path("scene", ("TIMEDMESSAGE0", "0.4;0x111;$player;7;5000"), ("FLAGS", "autoreset")));
        Impulse(world, "scene", npc);
        Run(world, 20);
        Assert.Equal(1, Harms(near));
        Assert.Equal(0, Harms(far));
        // A new run is about its own player, whoever left the one before.
        Impulse(world, "scene", far);
        Run(world, 20);
        Assert.Equal(1, Harms(far));
    }

    [Fact]
    public void ARecordOutsideAPathGoesToThePlayerBehindIt()
    {
        var (world, far, near, npc) = Start();
        // A trigger's damage is for whoever stepped into it.
        SimpleMessage.Parse("0x4000;$player;1").Send(world, npc.Index, far.Index);
        Assert.Equal([1], Notes(far));
        Assert.Empty(Notes(near));
        // Set off by a character nobody plays, or by nobody, it is the nearest as in the original.
        SimpleMessage.Parse("0x4000;$player;2").Send(world, npc.Index, npc.Index);
        SimpleMessage.Parse("0x4000;$player;3").Send(world, npc.Index, 0);
        Assert.Equal([2, 3], Notes(near));
        Assert.Equal([1], Notes(far));
    }
}
