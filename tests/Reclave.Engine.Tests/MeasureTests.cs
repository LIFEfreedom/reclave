using Reclave.Engine.Server;
using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Game;
using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Formats.Registry;
using Reclave.Game.Server;
using Reclave.Protocol;
using Reclave.Diagnostics;
using Xunit;

namespace Reclave.Engine.Tests;

public class MeasureTests
{
    [Fact]
    public void WrittenRecordsExcludeOrdinaryBudgetRollbackAndMeasureExactUpdateSize()
    {
        using var harness = new Harness(1, new ServerNetworkOptions { UpdateBudget = 1 }, TestWorld.Level(stopTick: 1));
        harness.Load();
        var records = new List<ObjectDeltaMeasure>();
        harness.Network.RecordWritten = (_, record) => records.Add(record);
        var updates = 0;
        harness.Network.UpdateMeasured = (session, bytes) =>
        {
            Assert.Equal(session.LastRecords, records.Count);
            // Тип + длина + UpdateHeader + четыре счётчика, без звуков и сообщений.
            Assert.Equal(records.Sum(r => r.Bytes) + 5 + 9 + 4 * 2, bytes);
            records.Clear(); updates++;
        };
        harness.Frame();
        var session = Assert.Single(harness.Network.Sessions);
        Assert.Equal(1, session.LastRecords);
        Assert.True(harness.World.Objects.OfType<CounterObject>().Any(o => harness.Clients[0].World[o.Index] is not { } copy
            || MemoryMarshal.Read<CounterState>(copy.State).Counter != o.State.Counter), "После отката состояние счётчика ещё не дошло до клиента");
        for (var i = 1; i < 10; i++) { harness.Frame(); }
        Assert.Equal(10, updates);
    }

    [Fact]
    public void WrittenRecordsExcludeDeletionBudgetRollbackAndCountDeletionOnce()
    {
        using var harness = new Harness(1, new ServerNetworkOptions { UpdateBudget = 1 }, TestWorld.Level(stopTick: 1));
        harness.Load();
        var deleted = harness.World.Objects.OfType<CounterObject>().Take(2).ToArray();
        Assert.Equal(2, deleted.Length);
        Assert.All(deleted, o => Assert.NotNull(harness.Clients[0].World[o.Index]));
        var deletions = new List<ObjectDeltaMeasure>();
        var records = new List<ObjectDeltaMeasure>();
        harness.Network.RecordWritten = (_, record) => { records.Add(record); if (record.Deleted) { deletions.Add(record); } };
        harness.Network.UpdateMeasured = (session, bytes) =>
        {
            Assert.Equal(session.LastRecords, records.Count);
            Assert.Equal(records.Sum(r => r.Bytes) + 22, bytes);
            records.Clear();
        };
        foreach (var obj in deleted) { harness.World.Destroy(obj.Index); }
        harness.Frame();
        Assert.Equal(1, Assert.Single(harness.Network.Sessions).LastRecords);
        Assert.True(deleted.Any(o => harness.Clients[0].World[o.Index] is not null), "Удаление откатилось и осталось на клиенте");
        for (var i = 0; i < 80; i++) { harness.Frame(); }
        foreach (var obj in deleted)
        {
            var deletion = Assert.Single(deletions, r => r.Index == obj.Index);
            Assert.Equal(obj.ClassNumber, deletion.ClassNumber);
            Assert.Equal(2, deletion.Bytes);
            Assert.Null(harness.Clients[0].World[obj.Index]);
        }
    }

    [Fact]
    public void MeasurementExcludesLoadingAndResetStartsANewWindow()
    {
        using var harness = new Harness(1);
        var measured = new InterestMeasure(harness.World);
        measured.Attach(harness.Network);
        harness.Load();
        Assert.Equal(0, measured.Updates);
        Assert.Equal(0, measured.DeltaBytes);
        harness.Frame();
        Assert.Equal(1, measured.Updates);
        Assert.True(measured.Objects > 0);
        Assert.True(measured.DeltaBytes > 0);
        Assert.True(measured.UpdateBytes > measured.DeltaBytes);
        var session = Assert.Single(harness.Network.Sessions);
        Assert.Equal(SessionState.InGame, session.State);
        measured.Reset();
        Assert.Equal(0, measured.Updates);
        Assert.Equal(0, measured.Objects);
        Assert.Equal(0, measured.DeltaBytes);
        harness.Frame();
        Assert.Equal(1, measured.Updates);
    }

    [Fact]
    public void PercentileUsesNearestRank()
    {
        Assert.Equal(95, TickMeasure.Percentile(Enumerable.Range(1, 100).Select(i => (double)i).ToArray(), .95));
        Assert.Equal(7, TickMeasure.Percentile([7], .95));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.2f)]
    [InlineData(1)]
    public void StandHorizontalDirectionIsFiniteAndUnitLength(float horizontal)
    {
        var at = Matrix4x4.Identity; at.M11 = horizontal; at.M12 = 0;
        var forward = BossMeasureStand.HorizontalForward(at);
        Assert.True(float.IsFinite(forward.X) && float.IsFinite(forward.Y));
        Assert.Equal(1, forward.Length(), precision: 6);
        Assert.Equal(400, (forward * 400).Length(), precision: 4);
    }

    [Fact]
    public void DisabledMeasurementStillSimulates()
    {
        using var harness = new Harness(1); harness.Load();
        using var measured = new TickMeasure("synthetic", enabled: false);
        var tick = harness.World.Tick;
        measured.Simulate(harness.World);
        Assert.Equal(tick + 1, harness.World.Tick);
    }

    [Fact]
    public void EffectDeletionRetainsItsCategoryAfterWindowReset()
    {
        using var harness = new Harness(1); harness.Load();
        harness.World.Classes.Register("Ext_Model", static () => new ExtModelObject());
        var measured = new InterestMeasure(harness.World); measured.Attach(harness.Network);
        var keys = new RegistryNode("effect", ""); keys.SetValue("CLASSNAME", "Ext_Model");
        var index = harness.World.Create(keys);
        harness.Frame();
        Assert.True(measured.EffectBytes > 2);
        Assert.True(measured.Effects > 0);
        measured.Reset(); harness.World.Destroy(index); harness.Frame();
        Assert.Equal(2, measured.EffectBytes);
        Assert.Equal(2, measured.ProjectileExplosionEffectBytes);
        Assert.Equal(0, measured.ProjectileExplosionBytes);
        Assert.Equal(0, measured.Effects);
    }

    [Fact]
    public void BossStandKeepsAnImmortalTargetRelativeToTheActiveBoss()
    {
        var files = TestWorld.Files(); files.AddWorld("Vatar.xw", TestBsp.Level(1000, 1000, []));
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
        var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Vatar", [TestWorld.Node("boss", ("CLASSNAME", "Character"), ("TARGETNAME", "vatar"), ("AI_TYPE", "Vatar"), ("AI_BEHAVIOUR", "Vatar"))]);
        var slot = world.AddPlayer(0);
        var player = (CharacterObject)world[world.Create(TestWorld.Node("player", ("CLASSNAME", "Character")), parameters: [slot.Slot])]!;
        world.SetPlayerObject(slot.Slot, player.Index); world.Simulate();
        var stand = new BossMeasureStand(world);
        var boss = world.FindAll("vatar").OfType<CharacterObject>().Single();
        stand.BeforeTick();
        Assert.True(stand.Active); Assert.True(player.IsImmune);
        Assert.Equal(world.WorldMatrix(boss.Index).Translation + new Vector3(0, 400, 80), world.WorldMatrix(player.Index).Translation);
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
        Assert.False(stand.Active);
    }

    [Theory]
    [InlineData("Engine_Path")]
    [InlineData("Static")]
    [InlineData("Attach")]
    public void ProceduralEffectsAreCountedOnEveryModelCarrier(string carrier)
    {
        using var harness = new Harness(1); harness.Load();
        GameServerClasses.Register(harness.World.Classes);
        var keys = new RegistryNode("carrier", ""); keys.SetValue("CLASSNAME", carrier); keys.SetValue("MODEL", "Particles");
        var index = harness.World.Create(keys);
        Assert.Equal(3, InterestMeasure.Classify(harness.World[index]!));
        var measured = new InterestMeasure(harness.World); measured.Attach(harness.Network);
        harness.Frame(); Assert.True(measured.Effects > 0); Assert.True(measured.EffectBytes > 0);
    }
}
