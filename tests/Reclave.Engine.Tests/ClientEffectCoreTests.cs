using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Animations;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Models;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The client core of effects (stage 5.7, step 3): the animation state each carrier hands its models
/// (research-carriers.md §A), the Ext_Model family on the client, model instances per object and
/// slot with their tick, and client-only objects.
/// </summary>
public sealed class ClientEffectCoreTests
{
    private const string Particles = "Particles:FL=ct";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void ReflectedDebrisStaysInRoomForEveryRandomTableStart()
    {
        using var scene = new Scene(files => files.AddWorld("Synthetic.xw", TestBsp.RoomWorld()));
        var x = Vector3.Normalize(new Vector3(1, 0, 1)); var y = Vector3.UnitY; var z = Vector3.Cross(x, y);
        var matrix = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 1, 0, 1, 1);
        for (var seed = 0; seed < 512; seed++)
        {
            var trails = new DebrisTrails(scene.Client.Physics, matrix, seed);
            for (var piece = 0; piece < 4; piece++)
            {
                for (var tick = 0; tick < DebrisTrails.Samples; tick++)
                {
                    trails.Sample(piece, tick * .05f, out var local, out _); var point = Vector3.Transform(local, matrix);
                    Assert.True(point.X >= -100.001f && point.X <= 100.001f && point.Y >= -100.001f && point.Y <= 100.001f
                        && point.Z >= -.001f && point.Z <= 200.001f, $"seed={seed}, piece={piece}, tick={tick}, point={point}");
                }
            }
        }
    }

    [Fact]
    public void AWorldHitCreatesFourPiecesWithTheHitSurfaceAndBouncingTrajectories()
    {
        using var scene = new Scene(files => files.AddWorld("Synthetic.xw", TestBsp.RoomWorld()));
        var count = scene.Client.Resources.Count;
        new ClientDebrisClient().OnClassMessage(scene.Client, Vector3.Zero,
            ClientDebris.DebrisMessage(Vector3.Zero, Vector3.UnitZ, new Vector3(1, 0, -1)));
        var obj = Assert.Single(scene.Client.ClientObjects);
        Assert.Equal(new Vector3(1, 0, 1), obj.WorldMatrix.Translation);
        var sink = new Sink();
        obj.Class.OnRender(obj, scene.Client, sink);
        Assert.Equal(5, sink.NamedModels.Count);
        Assert.Equal("CTM:SurfaceDebris", sink.NamedModels[0].Model);
        var trails = Assert.IsType<DebrisTrails>(sink.NamedModels[0].State.ClientData);
        foreach (var drawn in sink.NamedModels.Skip(1))
        {
            Assert.StartsWith("XMD:Effects\\Scatter", drawn.Model);
            Assert.NotNull(drawn.State.SurfaceOverride);
            Assert.Same(trails, drawn.State.ClientData);
        }
        for (var piece = 0; piece < 4; piece++)
        {
            for (var tick = 0; tick < DebrisTrails.Samples; tick++)
            {
                trails.Sample(piece, tick * .05f, out var local, out _);
                var point = Vector3.Transform(local, obj.WorldMatrix);
                Assert.InRange(point.X, -100.001f, 100.001f);
                Assert.InRange(point.Y, -100.001f, 100.001f);
                Assert.InRange(point.Z, -.001f, 200.001f);
            }
        }
        Assert.Equal(count, scene.Client.Resources.Count);
    }

    [Fact]
    public void BurstSeedMixesTickAndPositionDeterministically()
    {
        // ReviewV3 №192: повтор той же вспышки — тот же seed; разные точки/такты — разные.
        Assert.Equal(ClientDebrisClient.BurstSeed(7, new Vector3(10, 0, 0)), ClientDebrisClient.BurstSeed(7, new Vector3(10, 0, 0)));
        Assert.NotEqual(ClientDebrisClient.BurstSeed(7, new Vector3(10, 0, 0)), ClientDebrisClient.BurstSeed(7, new Vector3(40, 0, 0)));
        Assert.NotEqual(ClientDebrisClient.BurstSeed(7, new Vector3(10, 0, 0)), ClientDebrisClient.BurstSeed(8, new Vector3(10, 0, 0)));
    }

    [Fact]
    public void TwoBurstsInOneTickSpawnIndependently()
    {
        // ReviewV3 №192: две вспышки одного такта в разных точках — два набора обломков.
        using var scene = new Scene(files => files.AddWorld("Synthetic.xw", TestBsp.RoomWorld()));
        scene.Harness.World.SendClassMessage(ClientDebris.ClassName, Vector3.Zero, ClientDebris.DebrisMessage(Vector3.Zero, Vector3.UnitZ, new Vector3(1, 0, -1)));
        scene.Harness.World.SendClassMessage(ClientDebris.ClassName, new Vector3(30, 0, 0), ClientDebris.DebrisMessage(new Vector3(30, 0, 0), Vector3.UnitZ, new Vector3(1, 0, -1)));
        scene.Frame(1);
        var burstObjects = new List<ClientObject>(scene.Client.ClientObjects);
        Assert.Equal(2, burstObjects.Count);
        var sinks = new List<Sink>();
        foreach (var obj in burstObjects)
        {
            var sink = new Sink();
            obj.Class.OnRender(obj, scene.Client, sink);
            Assert.Equal(5, sink.NamedModels.Count);
            sinks.Add(sink);
        }
        // ReviewV4 No.243 (#192): same-tick bursts at different points must scatter
        // differently - a tick-only seed replays identical debris for both.
        Assert.NotEqual(sinks[0].NamedModels.Skip(1).Select(model => model.Model), sinks[1].NamedModels.Skip(1).Select(model => model.Model));
    }

    [Fact]
    public void AppliedUpdateReleasesItsMessageBuffers()
    {
        // ReviewV4 No.245 (N4-6): the reused message buffers must not keep past packets alive.
        using var scene = new Scene(files => files.AddWorld("Synthetic.xw", TestBsp.RoomWorld()));
        scene.Harness.World.SendClassMessage(ClientDebris.ClassName, Vector3.Zero, ClientDebris.DebrisMessage(Vector3.Zero, Vector3.UnitZ, new Vector3(1, 0, -1)));
        scene.Frame(1);
        var messagesField = typeof(ClientWorld).GetField(PrivateMembers.ClientWorld.MessagesUpdateField, Private);
        Assert.NotNull(messagesField);
        var classMessagesField = typeof(ClientWorld).GetField(PrivateMembers.ClientWorld.ClassMessagesUpdateField, Private);
        Assert.NotNull(classMessagesField);
        var messages = ((int, byte[])[])messagesField.GetValue(scene.Client)!;
        var classMessages = ((int, Vector3, byte[])[])classMessagesField.GetValue(scene.Client)!;
        Assert.All(messages, entry => Assert.Null(entry.Item2));
        Assert.All(classMessages, entry => Assert.Null(entry.Item3));
    }

    [Fact]
    public void ABlockCreatesOneLocalSparkWithoutChangingServerResourceNumbersAndExpiresAfter80Ticks()
    {
        using var scene = new Scene();
        scene.Harness.World.SendClassMessage(ClientDebris.ClassName, new Vector3(10, 0, 0), ClientDebris.SparksMessage(new Vector3(10, 0, 0)));
        scene.Frame(1);
        var obj = Assert.Single(scene.Client.ClientObjects);
        Assert.IsType<ClientDebrisClient>(obj.Class);
        var resources = scene.Client.Resources.Count;
        var sink = new Sink();
        obj.Class.OnRender(obj, scene.Client, sink);
        var drawn = Assert.Single(sink.NamedModels);
        Assert.Equal("CTM:SurfaceDebris", drawn.Model);
        Assert.IsType<DebrisTrails>(drawn.State.ClientData);
        Assert.Equal(new Vector3(10, 0, 0), drawn.Matrix.Translation);
        Assert.Equal(resources, scene.Client.Resources.Count);
        scene.Frame(79);
        Assert.Single(scene.Client.ClientObjects);
        scene.Frame(1);
        Assert.Empty(scene.Client.ClientObjects);
    }

    [Fact]
    public void AnExtModelDrawsEverySlotWithTheStateOfItsDataWords()
    {
        using var scene = new Scene();
        var effect = scene.Create("Ext_Model", Matrix4x4.CreateRotationZ(0.5f) * Matrix4x4.CreateTranslation(10, 20, 30),
            ("MODEL0", @"test\a"), ("MODEL1", Particles), ("MODEL2", "Fire:x"), ("COLORS0", "0xff102030"), ("COLORS3", "0x1808"),
            ("ANIMATTR0", "8"), ("ANIMATTR1", "2.5"), ("DURATION", "4"), ("RANDANIM0", ""));
        scene.Frame(3);
        var (client, copy) = scene.Copy(effect);
        Assert.IsType<ExtModelClient>(copy.Class);
        client.Fraction = 0.25f;

        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);

        // The .xmd slot draws too: the Ext_Model had no client class before.
        Assert.Equal([copy.Core.Model0, copy.Core.Model1, copy.Core.Model2], sink.Models.Select(model => model.Model));
        Assert.Equal(@"XMD:test\a", client.Resources.NameOf(sink.Models[0].Model), ignoreCase: true);
        var time = (client.ServerTick - effect.Core.AnimationTick + 0.25f) * 0.05f;
        for (var slot = 0; slot < 3; slot++)
        {
            var state = sink.Models[slot].State;
            Assert.Equal(time, state.Time0, 5);
            Assert.Equal(80 * 0.05f, state.Time1, 5);
            Assert.Equal(effect.Core.Anim0, state.Anim0);
            Assert.Equal(effect.Core.Anim1, state.Anim1);
            Assert.Equal(8f, state.Attribute0);
            Assert.Equal(2.5f, state.Attribute1);
            Assert.Equal(0xff102030u, state.Colors0);
            Assert.Equal(uint.MaxValue, state.Colors1);
            Assert.Equal(uint.MaxValue, state.Colors2);
            Assert.Equal(0x1808u, state.Colors3);
            Assert.Equal(slot, state.Slot);
            Assert.Equal(copy.Core.Flags, state.Flags);
        }

        AssertNear(client.InterpolatedMatrix(copy), sink.Models[0].Matrix);
    }

    [Fact]
    public void AnExtModelWithoutDurationHasNoTimeOneAndIsNotInterpolated()
    {
        using var scene = new Scene();
        var effect = scene.Create("Ext_Model", Matrix4x4.CreateTranslation(1, 2, 3), ("MODEL", @"test\a"));
        scene.Frame(2);
        var (client, copy) = scene.Copy(effect);
        client.Fraction = 0.5f;
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);

        var drawn = Assert.Single(sink.Models);
        Assert.Equal(0, drawn.State.Time1);
        Assert.Equal(ObjectFlags.NoRefresh, copy.Core.Flags & ObjectFlags.NoRefresh);
        Assert.Equal(copy.WorldMatrix, copy.PreviousWorldMatrix);
        AssertNear(Matrix4x4.CreateTranslation(1, 2, 3), drawn.Matrix);
    }

    [Theory]
    [InlineData("NoRot")]
    [InlineData("ZRot")]
    public void RenderFlagsTakeTheRotationOrAllButTheHeadingAway(string flag)
    {
        var rotation = Matrix4x4.CreateRotationX(0.7f) * Matrix4x4.CreateRotationZ(1.2f);
        using var scene = new Scene();
        var effect = scene.Create("Ext_Model", rotation * Matrix4x4.CreateTranslation(5, 6, 7), ("MODEL", @"test\a"), ("RENDERFLAGS", flag), ("DURATION", "9"));
        scene.Frame(1);
        var (client, copy) = scene.Copy(effect);
        client.Fraction = 1;
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);
        var matrix = Assert.Single(sink.Models).Matrix;

        Assert.Equal(new Vector3(5, 6, 7), matrix.Translation);
        if (flag == "NoRot")
        {
            AssertNear(Matrix4x4.CreateTranslation(5, 6, 7), matrix);
        }
        else
        {
            // Z up, X and Y in the plane, the heading of the original Y kept: a turn about Z by 1.2.
            AssertNear(Matrix4x4.CreateRotationZ(1.2f) * Matrix4x4.CreateTranslation(5, 6, 7), matrix);
        }
    }

    [Fact]
    public void KeepingTheHeadingMakesTheAxesFromYAndUp()
    {
        var tilted = Matrix4x4.CreateRotationY(0.4f) * Matrix4x4.CreateRotationZ(-0.8f);
        var kept = ModelStates.KeepHeading(tilted);
        Assert.Equal(Vector3.UnitZ, new Vector3(kept.M31, kept.M32, kept.M33));
        Assert.Equal(0, Vector3.Dot(new Vector3(kept.M11, kept.M12, kept.M13), Vector3.UnitZ), 5);
        AssertNear(Matrix4x4.CreateRotationZ(-0.8f), kept);

        // Y along Z leaves no heading: the original's normalize of a zero vector.
        var upright = ModelStates.KeepHeading(new Matrix4x4(1, 0, 0, 0, 0, 0, 1, 0, 0, -1, 0, 0, 0, 0, 0, 1));
        Assert.Equal(Vector3.Zero, new Vector3(upright.M11, upright.M12, upright.M13));
    }

    [Fact]
    public void RandomPerModelSeedsTheSlotsApartAndAlikeEveryFrame()
    {
        using var scene = new Scene();
        var effect = scene.Create("Ext_Model", Matrix4x4.Identity, ("MODEL0", Particles), ("MODEL1", Particles + ",SZ=2"), ("RANDPERMODEL", ""), ("DURATION", "9"));
        scene.Frame(1);
        var (client, copy) = scene.Copy(effect);
        var first = new Sink();
        copy.Class.OnRender(copy, client, first);
        var second = new Sink();
        client.Fraction = 0.75f;
        copy.Class.OnRender(copy, client, second);

        var anim0 = effect.Core.Anim0;
        Assert.Equal([unchecked((short)(ushort)(anim0 + 41)), unchecked((short)(ushort)(anim0 + 18467))], first.Models.Select(model => model.State.Anim0));
        Assert.Equal(first.Models.Select(model => model.State.Anim0), second.Models.Select(model => model.State.Anim0));
    }

    [Fact]
    public void ExplosionsColoursAreItsDataWordsAsTheServerLeftThem()
    {
        using var scene = new Scene();
        var explosion = scene.Create("Explosion", Matrix4x4.Identity, ("MODEL", Particles), ("RADIUS", "50"), ("LIGHTCOLOR", "0xff8000"), ("COLORS3", "0x7"));
        scene.Frame(1);
        var (client, copy) = scene.Copy(explosion);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);

        var state = Assert.Single(sink.Models).State;
        Assert.Equal(~50u, state.Colors0);
        Assert.Equal(0xff8000u, state.Colors2);
        Assert.Equal(7u, state.Colors3);
    }

    [Theory]
    [InlineData("Ext_Model", typeof(ExtModelClient))]
    [InlineData("Damage", typeof(ExtModelClient))]
    [InlineData("Explosion", typeof(ExtModelClient))]
    [InlineData("Explosion_Spawn", typeof(ExplosionSpawnClient))]
    [InlineData("PainBox", typeof(ExtModelClient))]
    [InlineData("FireWall", typeof(ExtModelClient))]
    [InlineData("StaffShockwave", typeof(ExtModelClient))]
    [InlineData("AttachModel", typeof(AttachModelClient))]
    [InlineData("StaffShield", typeof(AttachModelClient))]
    [InlineData("Item", typeof(GroundItemClient))]
    [InlineData("light", typeof(LightClient))]
    [InlineData("Model", typeof(ModelClient))]
    public void TheCarriersHaveTheirClientClasses(string name, Type type)
    {
        var registry = new ClientClassRegistry();
        GameClientClasses.Register(registry);
        Assert.IsType(type, registry.Find(name));
    }

    [Fact]
    public void AModelsSlotsShareSlotZerosInstanceAndTakeTheRenderParameter()
    {
        using var scene = new Scene();
        var model = scene.Create("model", Matrix4x4.Identity, ("MODEL0", Particles), ("MODEL1", Particles + ",SZ=3"), ("ANIM0", "77"), ("ANIM2", "40"));
        // The render parameter as 0x1012 leaves it (~P0 in m_Data[3], GC:10027C00).
        model.Core.Data3 = ~0x55;
        scene.Frame(2);
        var (client, copy) = scene.Copy(model);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);

        Assert.Equal(2, sink.Models.Count);
        Assert.NotNull(copy.ModelInstance(0));
        Assert.NotSame(copy.ModelInstance(0), copy.ModelInstance(1));
        Assert.All(sink.Models, drawn => Assert.Same(copy.ModelInstance(0), drawn.State.Instance));
        Assert.Equal([0, 1], sink.Models.Select(drawn => drawn.State.Slot));
        Assert.All(sink.Models, drawn =>
        {
            Assert.Equal(0x55u, drawn.State.Colors3);
            Assert.Equal(uint.MaxValue, drawn.State.Colors0);
            Assert.Equal(0, drawn.State.Attribute0);
            Assert.Equal(model.Core.Anim0, drawn.State.Anim0);
            Assert.Equal((ushort)model.Core.Anim2 * 0.05f, drawn.State.Time1, 5);
        });

        // Its tick hands every instance the current matrix, the age's ticks and the parameter.
        var refresh = ((FakeInstance)copy.ModelInstance(1)!).Refreshes[^1];
        Assert.Equal(0x55u, refresh.Flags);
        Assert.Equal(client.ServerTick - (int)model.Core.AnimationTick, refresh.Ticks);
        Assert.Same(copy, refresh.Owner);
    }

    [Fact]
    public void AnInstanceIsMadeWhenItsSlotGetsTheModelAndRefreshedOnceAClientTick()
    {
        using var scene = new Scene();
        var effect = scene.Create("Ext_Model", Matrix4x4.CreateTranslation(3, 0, 0), ("MODEL0", @"test\a"), ("COLORS3", "0x24"), ("DURATION", "50"));
        scene.Frame(1);
        var (client, copy) = scene.Copy(effect);
        Assert.Null(copy.ModelInstance(0));

        effect.Core.SetModel(1, scene.Harness.World.Resources.Model(Particles));
        scene.Frame(1);
        var instance = Assert.IsType<FakeInstance>(copy.ModelInstance(1));
        Assert.Equal((1, copy.Core.Model1), (instance.Request.Slot, instance.Request.Resource));
        Assert.Same(copy, instance.Request.Owner);
        Assert.Single(scene.Models.Created);
        Assert.Empty(instance.Refreshes);

        scene.Frame(3);
        Assert.Equal(3, instance.Refreshes.Count);
        var age = client.ServerTick - (int)effect.Core.AnimationTick;
        Assert.Equal([age - 2, age - 1, age], instance.Refreshes.Select(refresh => refresh.Ticks));
        Assert.All(instance.Refreshes, refresh => Assert.Equal(0x24u, refresh.Flags));
        Assert.All(instance.Refreshes, refresh => Assert.Equal(new Vector3(3, 0, 0), refresh.Matrix.Translation));
        Assert.Same(instance, copy.ModelInstance(1));

        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);
        Assert.Same(instance, sink.Models[1].State.Instance);
        Assert.Null(sink.Models[0].State.Instance);
    }

    [Fact]
    public void AnInstanceGoesWithItsModelItsObjectAndItsWorld()
    {
        using var scene = new Scene();
        var effect = scene.Create("Ext_Model", Matrix4x4.Identity, ("MODEL0", Particles), ("DURATION", "50"));
        var other = scene.Create("Ext_Model", Matrix4x4.Identity, ("MODEL0", Particles + ",SZ=1"), ("DURATION", "50"));
        scene.Frame(1);
        var (client, copy) = scene.Copy(effect);
        var first = Assert.IsType<FakeInstance>(copy.ModelInstance(0));

        // Another model in the slot: a new instance, the old one disposed of.
        effect.Core.SetModel(0, scene.Harness.World.Resources.Model(Particles + ",SZ=9"));
        scene.Frame(1);
        Assert.True(first.Disposed);
        var second = Assert.IsType<FakeInstance>(copy.ModelInstance(0));
        Assert.False(second.Disposed);

        // The object removed: its class hears it, then the instance goes.
        scene.Harness.World.Destroy(effect.Index);
        scene.Frame(1);
        Assert.True(second.Disposed);
        Assert.True(copy.IsDestroyed);
        Assert.Null(client[effect.Index]);

        // A new world: every copy's instances go.
        var third = Assert.IsType<FakeInstance>(client[other.Index]!.ModelInstance(0));
        scene.ChangeWorld();
        Assert.True(third.Disposed);
        Assert.All(scene.Models.Created, instance => Assert.True(instance.Disposed));
    }

    [Fact]
    public void ANewObjectInThePlaceOfAnotherTakesNoneOfItsInstances()
    {
        using var scene = new Scene();
        var effect = scene.Create("Ext_Model", Matrix4x4.Identity, ("MODEL0", Particles), ("DURATION", "50"));
        scene.Frame(1);
        var old = Assert.IsType<FakeInstance>(scene.Copy(effect).Copy.ModelInstance(0));
        var index = effect.Index;
        scene.Harness.World.Destroy(index);
        var replaced = scene.Create("Ext_Model", Matrix4x4.Identity, ("MODEL0", Particles), ("DURATION", "50"));
        Assert.Equal(index, replaced.Index);
        scene.Frame(1);

        Assert.True(old.Disposed);
        var (_, copy) = scene.Copy(replaced);
        Assert.Equal(replaced.Generation, copy.Generation);
        Assert.NotSame(old, copy.ModelInstance(0));
    }

    [Fact]
    public void AProjectileDrawsItsSlotsAsAnExtModelWithTheMuzzleOffset()
    {
        var core = new ObjectCore { Data6 = 0x08602080 };
        var offset = new Vector3((0x60 / 64f - 1) * 127, (0x20 / 64f - 1) * 127, (0x80 / 64f - 1) * 127);
        Assert.Equal(offset, ProjectileClient.MuzzleOffset(core, 0));

        // Over d = 8 · 0.125 s the weight u + 0.75 (u² − u) of u = 1 − t/d goes from 1 to 0.
        var u = 1 - (0.5f / 1);
        Assert.Equal(offset * (u + (0.75f * ((u * u) - u))), ProjectileClient.MuzzleOffset(core, 0.5f));
        Assert.Equal(Vector3.Zero, ProjectileClient.MuzzleOffset(core, 2));
        Assert.Equal(offset, ProjectileClient.MuzzleOffset(core with { Data6 = 0x00602080 }, 5));

        using var scene = new Scene();
        var shot = scene.Create("Projectile", Matrix4x4.CreateTranslation(0, 0, 50), ("MODEL0", @"test\a"), ("MODEL1", Particles), ("COLORS3", "0x3"), ("ANIMATTR0", "4"));
        scene.Frame(1);
        var (client, copy) = scene.Copy(shot);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);
        Assert.Equal(2, sink.Models.Count);
        Assert.All(sink.Models, drawn =>
        {
            Assert.Equal(3u, drawn.State.Colors3);
            Assert.Equal(4f, drawn.State.Attribute0);
        });
        Assert.Same(copy.ModelInstance(1), sink.Models[1].State.Instance);
    }

    [Fact]
    public void AStaffShotGlowsInTheColourOfItsParticlesBrighterTheLargerTheyAre()
    {
        // Decisions.md 58: the hue of CO, the strength and reach by the largest SZ.
        var fire = ProjectileGlow.Of("CTM:Particles:MP=200,CO=0x80C06020,SZ0=20,SZ1=30,SZ2=30,SZ3=40")!.Value;
        Assert.Equal(40, fire.Size);
        Assert.Equal(new Vector3(1, 0x60 / 192f, 0x20 / 192f) * 0.8f, fire.Color);
        Assert.Equal(164, fire.Radius);
        var big = ProjectileGlow.Of("CTM:Particles:MP=120,CO=255 64 16,SZ0=50,SZ1=75,SZ2=5,SZ3=20")!.Value;
        var small = ProjectileGlow.Of("CTM:Particles:CO=0x8020F020,SZ0=15,SZ1=15,SZ2=1,SZ3=1")!.Value;
        Assert.True(big.Color.X > fire.Color.X && fire.Color.X > small.Color.Y);
        Assert.True(big.Radius > fire.Radius && fire.Radius > small.Radius);
        Assert.True(Vector3.Distance(new Vector3(1, 64 / 255f, 16 / 255f) * 1.2f, big.Color) < 1e-5f);
        Assert.Equal(64 + (2.5f * 75), big.Radius);

        // Smoke, a colour left to the surface and a model that is no particles give none.
        Assert.Null(ProjectileGlow.Of("CTM:Particles:CO=0xFF000000,SZ3=80"));
        Assert.Null(ProjectileGlow.Of("CTM:Particles:SU=ahp,SZ0=20,SZ1=40"));
        Assert.Null(ProjectileGlow.Of("CTM:ExpandSphere:CO0=0xF02080F0"));

        // On the client, only a flying shot with the bit, at the drawn place, by its largest glowing slot.
        using var scene = new Scene();
        var shot = scene.Create("Projectile", Matrix4x4.CreateTranslation(0, 0, 50),
            ("MODEL0", "Particles:CO=0xFF000000,SZ3=80"), ("MODEL1", "Particles:FL=ct,CO=0x80C06020,SZ3=40"),
            ("MODEL2", "Particles:FL=ct,CO=0x80C06020,SZ3=20"));
        scene.Frame(1);
        var (client, copy) = scene.Copy(shot);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);
        Assert.Empty(sink.Lights);

        shot.Core.Flags |= ProjectileObjectFlags.StaffGlow;
        scene.Frame(1);
        copy.Class.OnRender(copy, client, sink);
        var light = Assert.Single(sink.Lights);
        Assert.Equal(fire.Color, light.Color);
        Assert.Equal(fire.Radius, light.Radius);
        Assert.Equal(sink.Models[^1].Matrix.Translation, light.Position);

        sink.Lights.Clear();
        shot.Core.Flags |= ProjectileObjectFlags.Stopped;
        scene.Frame(1);
        copy.Class.OnRender(copy, client, sink);
        Assert.Empty(sink.Lights);
    }

    [Fact]
    public void AStaffShieldGlowsInItsColourWhileItIsUp()
    {
        // A sphere by CO0 and RA0/RA1; a grey tint of a surface and a dark colour give none.
        var aura = ProjectileGlow.Of("CTM:Sphere:SU=SphereMap01,RA0=40,RA1=45,CO0=0xC0F08020,CO1=0x00F0F000")!.Value;
        Assert.Equal(45, aura.Size);
        Assert.Equal(new Vector3(1, 0x80 / 240f, 0x20 / 240f), aura.Hue);
        Assert.Null(ProjectileGlow.Of("CTM:Sphere:SU=Electric1,RA0=40,CO0=0xFFFFFFFF"));
        Assert.Null(ProjectileGlow.Of("CTM:Particles:SU=ahp,CO=0xF0F0F0F0,SZ0=23"));
        Assert.Null(ProjectileGlow.Of("CTM:Particles:SU=cloudball,CO=0x80111011,SZ0=30"));
        Assert.NotNull(ProjectileGlow.Of("CTM:Particles:CO=0xF0F0F0F0,SZ0=23"));

        using var scene = new Scene();
        var shield = scene.Create("StaffShield", Matrix4x4.CreateTranslation(0, 0, 50),
            ("MODEL0", "Particles:FL=ct,CO=0x80F06020,SZ0=20"), ("MODEL1", "Sphere:SU=SphereMap01,RA0=40,RA1=45,CO0=0xC0F08020"),
            ("DESTROYDELAY", "1"));
        Assert.NotEqual(ObjectFlags.None, shield.Core.Flags & ExtModelObjectFlags.StaffShieldGlow);
        scene.Frame(1);
        var (client, copy) = scene.Copy(shield);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);
        var light = Assert.Single(sink.Lights);
        Assert.Equal(aura.ShieldColor, light.Color);
        Assert.Equal(ProjectileGlow.ShieldRadius, light.Radius);
        Assert.Equal(new Vector3(0, 0, 50), light.Position);

        // Let go: it fades without its light; raised again in time: the light is back.
        scene.Harness.World.Send(shield.Index, new ObjectMessage(GameMessages.StaffShield, 0));
        scene.Frame(1);
        sink.Lights.Clear();
        copy.Class.OnRender(copy, client, sink);
        Assert.Empty(sink.Lights);
        scene.Harness.World.Send(shield.Index, new ObjectMessage(GameMessages.StaffShield, 1));
        scene.Frame(1);
        copy.Class.OnRender(copy, client, sink);
        Assert.Single(sink.Lights);
    }

    [Fact]
    public void AnInstantStaffBeamGetsAFaintLightAlongItThatFadesOverItsDuration()
    {
        Assert.Equal(0, ProjectileGlow.BeamLightCount(0));
        Assert.Equal(1, ProjectileGlow.BeamLightCount(100));
        Assert.Equal(4, ProjectileGlow.BeamLightCount(500));
        Assert.Equal(6, ProjectileGlow.BeamLightCount(5000));
        Assert.Equal(64, ProjectileGlow.BeamLightRadius(20, 1));
        Assert.Equal(160, ProjectileGlow.BeamLightRadius(5000, 6));
        Assert.Equal(0.5f, ProjectileGlow.BeamFade(0.3f, 0.6f));
        Assert.Equal(0, ProjectileGlow.BeamFade(1, 0));

        // A beam that hits nothing ends at the far plane (500 without a character) and runs back to its start.
        using var scene = new Scene();
        var beam = scene.Create("Projectile_Instant", Matrix4x4.CreateTranslation(0, 0, 50),
            ("MODEL0", "Particles:FL=ct,CO=0xFF5060F0,SZ3=15"), ("DURATION", "1"), ("DESTROYDELAY", "2"));
        beam.Core.Flags |= ProjectileObjectFlags.StaffGlow;
        scene.Frame(1);
        var (client, copy) = scene.Copy(beam);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);

        Assert.Equal(4, sink.Lights.Count);
        var end = sink.Models[^1].Matrix.Translation;
        Assert.Equal(500, end.X, 3);
        Assert.All(sink.Lights, light =>
        {
            Assert.Equal(end.Y, light.Position.Y, 3);
            Assert.Equal(end.Z, light.Position.Z, 3);
            Assert.InRange(light.Position.X, 0, 500);
            Assert.Equal(ProjectileGlow.BeamLightRadius(500, 4), light.Radius);
            Assert.True(light.Color.Z > light.Color.X && light.Color.Z <= 0.4f);
        });
        Assert.Equal(500 - 62.5f, sink.Lights[0].Position.X, 3);

        // Past its duration the beam no longer lights anything.
        sink.Lights.Clear();
        scene.Frame(TickTime.PerSecond);
        copy.Class.OnRender(copy, client, sink);
        Assert.Empty(sink.Lights);
    }

    [Fact]
    public void AGroundItemDrawsItsModelAtTimeZeroAndTheSecondSlotWithTheBoxOfTheFirst()
    {
        using var scene = new Scene();
        var item = scene.Create("Item", Matrix4x4.CreateTranslation(0, 0, 8), ("MODEL0", @"test\box"), ("FLAGS", "nofall"));
        Assert.Equal("CTM:Glimmer2", scene.Harness.World.Resources.NameOf(item.Core.Model1));
        scene.Frame(4);
        var (client, copy) = scene.Copy(item);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);

        Assert.Equal(2, sink.Models.Count);
        Assert.Equal(0, sink.Models[0].State.Time0);
        Assert.True(sink.Models[1].State.Time0 > 0);
        var box = client.Files!.ModelBounds(@"XMD:test\box")!.Value;
        Assert.Equal(GroundItemClient.Packed(box.Min.X, box.Max.X), sink.Models[1].State.Colors0);
        Assert.Equal(GroundItemClient.Packed(box.Min.Z, box.Max.Z), sink.Models[1].State.Colors2);
        Assert.Equal(0x0001FFFFu, GroundItemClient.Packed(-1, 1));
        Assert.Equal(0xFFFF0001u, GroundItemClient.Packed(1, -1));
        Assert.Equal(uint.MaxValue, sink.Models[0].State.Colors0);
        Assert.Equal("CTM:Glimmer2", client.Resources.NameOf(sink.Models[1].Model));
        item.Core.Model0 = 0;
        scene.Frame(1);
        var empty = new Sink(); copy.Class.OnRender(copy, client, empty);
        Assert.Empty(empty.Models);
    }

    [Fact]
    public void GroundItemKeepsAnExplicitSecondModelInsteadOfItsDefaultGlow()
    {
        using var scene = new Scene();
        var item = scene.Create("Item", Matrix4x4.Identity, ("MODEL0", @"test\box"), ("MODEL1", Particles), ("FLAGS", "nofall"));
        Assert.Equal("CTM:" + Particles, scene.Harness.World.Resources.NameOf(item.Core.Model1));
        scene.Frame(1);
        var (client, copy) = scene.Copy(item);
        Assert.Equal("CTM:" + Particles, client.Resources.NameOf(copy.Core.Model1));
    }

    [Fact]
    public void ALightsFlareIsDrawnWithTheStateFromWhereTheFrameLooks()
    {
        using var scene = new Scene();
        var index = scene.Harness.World.Create(TestWorld.Node("light", ("CLASSNAME", "light"), ("ORIGIN", "100,0,0"), ("LIGHT_FLARE", "120"),
            ("LIGHT_COLOR", "0xffffcc80"), ("LIGHT_FLARESIZE", "400"), ("LIGHT_FLARERANGE", "1000")));
        scene.Frame(1);
        var client = scene.Client;
        var copy = client[index]!;
        Assert.IsType<LightClient>(copy.Class);
        var sink = new Sink();
        client.Render(sink, new Vector3(100, 100, 0));

        var flare = Assert.Single(sink.Models, drawn => drawn.Model == copy.Core.Model0);
        Assert.True(LightFlare.TryAnimation(copy.Core, copy.WorldMatrix, new Vector3(100, 100, 0), out var expected));
        Assert.Equal((expected.Anim0, expected.Anim1, expected.Colors0, expected.Colors1), (flare.State.Anim0, flare.State.Anim1, flare.State.Colors0, flare.State.Colors1));
        Assert.Equal(new Vector3(100, 100, 0), client.Eye);

        // Out of its range nothing.
        var far = new Sink();
        client.Render(far, new Vector3(5000, 0, 0));
        Assert.DoesNotContain(far.Models, drawn => drawn.Model == copy.Core.Model0);
    }

    [Theory]
    [InlineData("static", "2", 1f)]
    [InlineData("static", "1", 0f)]
    [InlineData("static", "0", 0f)]
    [InlineData("mergedsolid", "2", 1f)]
    [InlineData("model", "2", 0f)]
    public void StaticAndMergedSolidPutLightingModeTwoIntoTheFirstAttribute(string className, string lightingMode, float attribute0)
    {
        // #31: GC 1002BB90 / 10021020 write 1.0 to ANIMATTR0 for LIGHTINGMODE 2, so a BSP model draws
        // without lightmaps; a plain model ignores the key's word.
        using var scene = new Scene();
        var model = scene.Create(className, Matrix4x4.Identity, ("MODEL0", Particles), ("LIGHTINGMODE", lightingMode));
        scene.Frame(2);
        var (client, copy) = scene.Copy(model);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);
        var drawn = Assert.Single(sink.Models);
        Assert.Equal(attribute0, drawn.State.Attribute0);
        Assert.Equal(attribute0 > 0, Reclave.Rendering.SceneRenderer.DrawsWithoutLightmaps(drawn.State));
    }

    [Theory]
    [InlineData(false, 0, 9f, 1.5f)]
    [InlineData(true, 0, 1.5f, 1.5f)]
    [InlineData(false, 1, 9f, 0f)]
    [InlineData(true, 2, 1.5f, 1f)]
    public void APathRunsModelsThatTakeItsTimeByThePathAndOthersByTheClock(bool takesCarrierTime, int lightingMode, float time0, float attribute0)
    {
        using var scene = new Scene();
        var index = scene.Harness.World.Create(TestWorld.Node("engine_path", ("CLASSNAME", "engine_path"), ("MODEL0", Particles), ("RESOURCEDATA", "7"),
            ("TYPE", "2"), ("LIGHTINGMODE", lightingMode.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        scene.Harness.World.Send(index, new ObjectMessage(GameMessages.ModelParameter, 0x31));
        scene.Frame(1);
        var copy = scene.Client[index]!;
        var attach = Assert.IsType<AttachClient>(copy.Class);

        var state = attach.Animation(copy, scene.Client, 0, new FakeModel(takesCarrierTime, null), 1.5f, 9f);
        Assert.Equal(time0, state.Time0);
        Assert.Equal(attribute0, state.Attribute0);
        Assert.Equal((short)7, state.Anim0);
        Assert.Equal((short)2, state.Anim1);
        Assert.Equal(takesCarrierTime ? 0u : 0x31u, state.Colors3);
        Assert.Same(copy.ModelInstance(0), state.Instance);
    }

    [Fact]
    public void FuseReceivesAWorldPathThatUpdatesWithTheCarrierState()
    {
        using var scene = new Scene(files => files.AddWorld("Synthetic.xw", TestBsp.RoomWorld(
            [[[new Reclave.Formats.Worlds.PathKey(0, Vector3.Zero, Quaternion.Identity),
               new Reclave.Formats.Worlds.PathKey(1, new Vector3(200, 0, 0), Quaternion.Identity)]]])));
        scene.Client.Models.Register("Fuse", (_, _) => new Reclave.Rendering.FuseModel());
        var server = scene.Create("engine_path", Matrix4x4.Identity, ("MODEL0", "Fuse"), ("RESOURCEDATA", "0"), ("TYPE", "0"));
        scene.Frame(1);
        var copy = scene.Client[server.Index]!;
        var attach = Assert.IsType<AttachClient>(copy.Class);
        var model = scene.Client.Models.Find(scene.Client.Resources, copy.Core.Model0);
        var animation = attach.Animation(copy, scene.Client, 0, model, 0.3f, 9);
        var path = Assert.IsAssignableFrom<IModelPath>(animation.ClientData);
        Assert.Equal(0.3f, animation.Time0);
        Assert.Equal(1, path.Duration); Assert.Equal(2, path.KeyCount);
        Assert.True(path.TryMatrix(0.5f, out var matrix)); Assert.Equal(100, matrix.M41);
        copy.Core.Anim0 = -1;
        var next = attach.Animation(copy, scene.Client, 0, model, 0.5f, 9);
        Assert.Same(path, next.ClientData);
        Assert.Equal(0, path.KeyCount);
        Assert.False(path.TryMatrix(0.5f, out _));
    }

    [Theory]
    [InlineData(0x31, 0x31u)]
    [InlineData(1, 2u)]
    public void APathsTickHandsAClockModelTheWorldsTickAndItsParameter(int parameter, uint flags)
    {
        // 1001C600: a model not taking the path's time is refreshed by the world's tick with ~m_Data[3],
        // 1 given as 2.
        using var scene = new Scene();
        var index = scene.Harness.World.Create(TestWorld.Node("engine_path", ("CLASSNAME", "engine_path"), ("MODEL0", Particles)));
        scene.Harness.World.Send(index, new ObjectMessage(GameMessages.ModelParameter, parameter));
        scene.Frame(2);
        var refresh = Assert.IsType<FakeInstance>(scene.Client[index]!.ModelInstance(0)).Refreshes[^1];
        Assert.Equal(flags, refresh.Flags);
        Assert.Equal(scene.Client.ServerTick, refresh.Ticks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoViewModelHidesTheItemAndItsAttachmentsInEitherHand(bool secondary)
    {
        using var scene = new Scene(files =>
            files.AddXmd(@"XMD:players\node", CombatTests.Model([], [Vector3.Zero], articulated: true)));
        var character = Assert.IsType<CharacterObject>(scene.Create("Character", Matrix4x4.Identity,
            ("MODEL", @"players\node"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "0")));
        var world = scene.Harness.World;
        character.State.WeaponModel = (ushort)world.Resources.Model(@"weapons\bow");
        character.State.ShieldModel = (ushort)world.Resources.Model(@"weapons\arrow");
        character.State.WeaponNode = character.State.ShieldNode = 1;
        character.State.WeaponAttachModel0 = (ushort)world.Resources.Model("Particles:bow");
        character.State.ShieldAttachModel0 = (ushort)world.Resources.Model("Particles:arrow");
        scene.Frame(8);
        var (client, copy) = scene.Copy(character);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);
        Assert.Contains(sink.Models, drawn => drawn.Model == character.State.WeaponModel);
        Assert.Contains(sink.Models, drawn => drawn.Model == character.State.ShieldModel);

        // Боеприпас хранит MODEL для других целей, но noviewmodel запрещает предмет в руке.
        if (secondary) { character.State.ShieldFlags = (byte)Reclave.Game.Server.Rpg.RpgItemFlags.NoViewModel; }
        else { character.State.WeaponFlags = (byte)Reclave.Game.Server.Rpg.RpgItemFlags.NoViewModel; }
        scene.Frame(2);
        sink.Models.Clear();
        copy.Class.OnRender(copy, client, sink);
        var hidden = secondary ? character.State.ShieldModel : character.State.WeaponModel;
        var attached = secondary ? character.State.ShieldAttachModel0 : character.State.WeaponAttachModel0;
        var visible = secondary ? character.State.WeaponModel : character.State.ShieldModel;
        Assert.DoesNotContain(sink.Models, drawn => drawn.Model == hidden || drawn.Model == attached);
        Assert.Contains(sink.Models, drawn => drawn.Model == visible);
    }

    [Theory]
    [InlineData(1, "burstammo")]
    [InlineData(5, "burstammo")]
    [InlineData(1, "sniperammo")]
    public void LoadedArrowsFollowTheBowStringAndReplicateToObservers(int loaded, string ammoClass)
    {
        var nock = new Vector3(-12.5f, 0, 0);
        var stringPoint = new Vector3(-8.5f, -0.2f, 25.5f);
        using var scene = new Scene(files =>
        {
            files.AddXmd(@"XMD:players\node", CombatTests.Model([], [Vector3.Zero], articulated: true));
            files.AddXmd(@"XMD:weapons\bow", CombatTests.Model([], [stringPoint]));
            files.AddXmd(@"XMD:weapons\arrow", CombatTests.Model([], [nock]));
        });
        var world = scene.Harness.World;
        var character = Assert.IsType<CharacterObject>(scene.Create("Character", Matrix4x4.Identity,
            ("MODEL", @"players\node"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "0")));
        var factory = new Reclave.Game.Server.Rpg.RpgFactory(Reclave.Formats.Registry.TemplateLibrary.FromNodes([
            TestWorld.Node("loaded_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x120"),
                ("MODEL", @"weapons\bow"), ("ATTACHROTTRACK", "1"), ("ATTACHANGLES", "0,0.25,0.6")),
            TestWorld.Node("loaded_ammo", ("RPGCLASS", ammoClass), ("ITEMTYPE", "0x120"), ("NUMITEMS", "20"),
                ("MODEL", @"weapons\arrow"), ("FLAGS", "noviewmodel"))]));
        var ammo = Assert.IsType<Reclave.Game.Server.Rpg.RpgAmmo>(factory.Create("loaded_ammo"));
        Assert.True(ammo.Load(loaded));
        var bowItem = Assert.IsType<Reclave.Game.Server.Rpg.RpgWeapon>(factory.Create("loaded_bow"));
        Assert.True(character.Rpg.GiveItem(bowItem).Accepted); Assert.True(character.Rpg.GiveItem(ammo).Accepted);
        character.Rpg.Select(0, 0x20, forced: true); character.Rpg.Select(1, 0x120, forced: true);
        character.Rpg.Attribute("wait").Current = 0;
        character.Rpg.Tick();
        world.Send(character.Index, new ObjectMessage(GameMessages.EquipmentChanged));
        scene.Frame(8);
        var (client, copy) = scene.Copy(character);
        var state = MemoryMarshal.Read<CharacterState>(copy.State);
        Assert.Equal(loaded, state.LoadedArrowCount);
        Assert.Equal(character.State.LoadedArrowModel, state.LoadedArrowModel);
        Assert.Equal(loaded, character.State.ForOthers().LoadedArrowCount);
        var sink = new Sink(); copy.Class.OnRender(copy, client, sink);
        var bow = Assert.Single(sink.Models, draw => draw.Model == state.WeaponModel);
        var arrows = sink.Models.Where(draw => draw.Model == state.LoadedArrowModel).ToArray();
        Assert.Equal(loaded, arrows.Length);
        var center = Vector3.Transform(stringPoint, bow.Matrix);
        Assert.All(arrows, arrow =>
        {
            Assert.InRange(Vector3.Distance(center, Vector3.Transform(nock, arrow.Matrix)), 0, 1);
            Assert.Equal(Vector3.TransformNormal(Vector3.UnitX, bow.Matrix), Vector3.TransformNormal(Vector3.UnitX, arrow.Matrix));
        });
        if (loaded > 1) { Assert.NotEqual(arrows[0].Matrix, arrows[^1].Matrix); }
        while (ammo.Fire()) { }
        while (ammo.Consume()) { }
        world.Send(character.Index, new ObjectMessage(GameMessages.EquipmentChanged));
        scene.Frame(2); sink.Models.Clear(); copy.Class.OnRender(copy, client, sink);
        Assert.Equal(0, MemoryMarshal.Read<CharacterState>(copy.State).LoadedArrowCount);
        Assert.DoesNotContain(sink.Models, draw => draw.Model == state.LoadedArrowModel);
        Assert.Contains(sink.Models, draw => draw.Model == state.WeaponModel);
    }

    [Fact]
    public void TheItemsInHandCarryTheirAttachModelsWithTheItemsSkeletonAndTheEventsStates()
    {
        using var scene = new Scene(files =>
        {
            files.AddXmd(@"XMD:players\node", CombatTests.Model([], [Vector3.Zero], articulated: true));
            files.AddXmd(@"XMD:weapons\blade", CombatTests.Model([], [Vector3.Zero, new Vector3(0, 0, 5), new Vector3(0, 0, 10), new Vector3(0, 0, 40)]));
        });
        var world = scene.Harness.World;
        var character = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("carrier", ("CLASSNAME", "Character"), ("MODEL", @"players\node"),
            ("PHYS_WIDTH", "13"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1")))]);
        scene.Frame(1);
        character.Rpg.GiveItem(new Reclave.Game.Server.Rpg.RpgItem("blade", "item"));
        character.Rpg.Select(0, 0, forced: true);
        character.Rpg.Attribute("wait").Current = 0;
        character.Rpg.Tick();
        character.State.WeaponModel = (ushort)world.Resources.Model(@"weapons\blade");
        character.State.WeaponNode = 1;
        character.State.WeaponTurnsY = 0.25f;
        character.State.WeaponAttachModel0 = (ushort)world.Resources.Model("DoubleTrail:Trail_Sword02,2,3");
        character.State.WeaponAttachModel1 = (ushort)world.Resources.Model(Particles);
        scene.Frame(8);
        var (client, copy) = scene.Copy(character);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);

        var weapon = Assert.Single(sink.Models, drawn => drawn.Model == character.State.WeaponModel);
        Assert.Equal(0, weapon.State.Slot);
        var attached = sink.Models.Where(drawn => drawn.State.Anim0 == HeldItemModels.AttachAnimation).ToList();
        Assert.Equal([character.State.WeaponAttachModel0, character.State.WeaponAttachModel1], attached.Select(drawn => drawn.Model));
        Assert.All(attached, drawn =>
        {
            Assert.Equal(weapon.Matrix, drawn.Matrix);
            Assert.Equal(0.25f, drawn.State.Attribute0);
            Assert.Equal(uint.MaxValue, drawn.State.Colors0);
            Assert.Equal(0u, drawn.State.Colors3);
            Assert.Equal(4, drawn.State.Skeleton!.AttachPoints.Count);
            Assert.Equal(weapon.State.Time0, drawn.State.Time0);
        });
        Assert.Equal([1, 2], attached.Select(drawn => drawn.State.Slot));

        // The trail's instance (made without an owner) asks the character each tick and records only
        // while the attack's flag stands.
        var trail = Assert.IsType<FakeInstance>(attached[0].State.Instance);
        Assert.Null(trail.Request.Owner);
        Assert.Empty(trail.Refreshes);

        // Particles in hand want every tick: by the character's own tick, its matrix, the slot's state.
        var particles = Assert.IsType<FakeInstance>(attached[1].State.Instance);
        Assert.NotEmpty(particles.Refreshes);
        Assert.All(particles.Refreshes, refresh => Assert.Equal(0u, refresh.Flags));
        Assert.Equal(0, copy.Class.OnMessage(copy, client, new ObjectMessage(GameMessages.ClientTrail)));
        character.State.WeaponFlags |= CharacterItemFlags.EvolveClientTrail;
        scene.Frame(2);
        Assert.Equal(1, copy.Class.OnMessage(copy, client, new ObjectMessage(GameMessages.ClientTrail)));
        Assert.NotEmpty(trail.Refreshes);
        Assert.All(trail.Refreshes, refresh => Assert.Same(copy, refresh.Owner));
    }

    [Fact]
    public void TheFullBodyAnimationsEventsSetTheStatesOfAllFourSlots()
    {
        // 10131CB0: type 1 → 1, 2 → 0, 10 → its C, into the item's slot and its three attach slots.
        var attack = Sequence([0.1f, 0.1f, 0.1f, 0.1f, 0.1f], [(1, 1, 0), (2, 10, 3), (3, 2, 0)]);
        var source = new Source { [50] = attack };
        var held = new HeldItemModels();
        using var scene = new Scene();
        var client = scene.Client;
        held.SetModels(client, 1, 0, 0, 0);
        var states = new List<uint>();
        for (var tick = 0; tick < 12; tick++)
        {
            held.Events(source, 50, 0, CharacterState.Default, tick);
            states.Add(held.State(2));
            Assert.Equal(held.State(0), held.State(3));
        }

        // A tick looks half a tick ahead: (tick + 0.5)·0.05 reaches 0.1 at tick 2.
        Assert.Equal([0u, 0u, 1u, 1u, 3u, 3u, 0u, 0u, 0u, 0u, 0u, 0u], states);

        // Without a model in hand nothing changes.
        var empty = new HeldItemModels();
        empty.Events(source, 50, 0, CharacterState.Default, 3);
        Assert.Equal(0u, empty.State(0));
    }

    [Fact]
    public void AClassMessageMakesClientObjectsThatLiveTheirTicksAndGo()
    {
        using var scene = new Scene();
        var client = scene.Client;
        var digests = new List<ulong>();
        client.UpdateApplied = record => digests.Add(record.Digest);
        scene.Harness.World.Resources.Model(Particles);
        scene.Harness.World.SendClassMessage(SparkSpawnerClient.Name, new Vector3(10, 0, 0), [3, 2]);
        scene.Frame(1);

        var sparks = client.ClientObjects.ToList();
        Assert.Equal(2, sparks.Count);
        Assert.Equal(2, client.ClientObjectCount);
        Assert.Equal([WorldLimits.Objects, WorldLimits.Objects + 1], sparks.Select(spark => spark.Index));
        Assert.All(sparks, spark =>
        {
            Assert.True(spark.IsClientOnly);
            Assert.Same(spark, client[spark.Index]);
            Assert.Equal(client.ServerTick, spark.Core.AnimationTick);
            Assert.Equal(new Vector3(10, 0, 0), spark.WorldMatrix.Translation);
            Assert.IsType<FakeInstance>(spark.ModelInstance(0));
        });
        Assert.DoesNotContain(client.Objects, obj => obj.IsClientOnly);

        // They draw after the server's copies, with a model's state counted from their own tick.
        client.Fraction = 0.5f;
        var sink = new Sink();
        client.Render(sink, Vector3.Zero);
        var drawn = sink.Models.Where(model => model.State.Anim0 == 3).ToList();
        Assert.Equal(2, drawn.Count);
        Assert.All(drawn, model => Assert.Equal(0.5f * 0.05f, model.State.Time0, 5));

        // Refreshed once a client tick, moving up; gone by themselves after three; their instances with them.
        var instance = (FakeInstance)sparks[0].ModelInstance(0)!;
        scene.Frame(2);
        Assert.Equal(2, SparkClient.Refreshes(sparks[0]));
        Assert.Equal(new Vector3(10, 0, 2), sparks[0].WorldMatrix.Translation);
        Assert.Equal(new Vector3(10, 0, 1), sparks[0].PreviousWorldMatrix.Translation);
        scene.Frame(1);
        Assert.Equal(0, client.ClientObjectCount);
        Assert.All(sparks, spark => Assert.True(spark.IsDestroyed));
        Assert.True(instance.Disposed);
        Assert.Null(client[WorldLimits.Objects]);

        // The digest saw none of it: the server's and the client's agree all along.
        Assert.Equal(scene.ServerDigests, digests);
    }

    [Fact]
    public void ThePlacesOfClientObjectsRunOutWithoutACrashAndOneLine()
    {
        using var scene = new Scene();
        var client = scene.Client;
        var log = new List<string>();
        client.Log = log.Add;
        for (var i = 0; i < ClientWorld.ClientObjectSlots; i++)
        {
            Assert.NotNull(client.CreateClientObject(SparkClient.Name, Matrix4x4.Identity, 1000));
        }

        Assert.Null(client.CreateClientObject(SparkClient.Name, Matrix4x4.Identity, 1000));
        Assert.Null(client.CreateClientObject(SparkClient.Name, Matrix4x4.Identity, 1000));
        Assert.Single(log, line => line.Contains("client object places", StringComparison.Ordinal));
        Assert.Equal(ClientWorld.ClientObjectSlots, client.ClientObjectCount);
        Assert.NotNull(client[WorldLimits.Objects + ClientWorld.ClientObjectSlots - 1]);
        Assert.Null(client[WorldLimits.Objects + ClientWorld.ClientObjectSlots]);

        // A freed place is taken again, by a new generation.
        var first = client[WorldLimits.Objects]!;
        client.DestroyClientObject(first);
        var again = client.CreateClientObject(SparkClient.Name, Matrix4x4.Identity, 1000)!;
        Assert.Equal(first.Index, again.Index);
        Assert.NotEqual(first.Generation, again.Generation);

        // A new world takes them all, and the log may speak once more.
        scene.ChangeWorld();
        Assert.Equal(0, client.ClientObjectCount);
        Assert.Empty(client.ClientObjects);
        Assert.True(again.IsDestroyed);
    }

    private static void AssertNear(in Matrix4x4 expected, in Matrix4x4 actual)
    {
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                Assert.InRange(MathF.Abs(expected[row, column] - actual[row, column]), 0, 1e-3f);
            }
        }
    }

    private static AnimationSequence Sequence(float[] durations, (int Key, int Type, int C)[] events)
    {
        var bytes = AnimationBuilder.Sequence(0, 0, 0,
            [.. durations.Select((duration, key) =>
            {
                var e = events.FirstOrDefault(found => found.Key == key);
                return new TestKey(duration, [Quaternion.Identity], [Vector3.Zero], Type: e.Type, C: e.C);
            })]);
        using var file = DataFile.Read(new MemoryStream(AnimationBuilder.Set(bytes)));
        return AnimationSet.Read(file).Sequences[0];
    }

    /// <summary>A server, one client in the game, and fake procedural models of "Particles" and "DoubleTrail" on the client.</summary>
    private sealed class Scene : IDisposable
    {
        public Scene(Action<ResourceManager>? files = null)
        {
            var resources = TestWorld.Files();
            resources.AddXmd(@"XMD:test\box", CombatTests.Model([], [Vector3.Zero]));
            files?.Invoke(resources);
            Harness = new Harness(1, files: resources, level: [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
            Harness.Network.UpdateWritten = record => ServerDigests.Add(record.Digest);
            Client.Models.Register("Particles", (_, parameters) => new FakeModel(!parameters.Contains("ct", StringComparison.OrdinalIgnoreCase), Models));
            Client.Models.Register("DoubleTrail", (_, _) => new FakeModel(false, Models, asksOwner: true));
            Harness.Load();
            ServerDigests.Clear();
        }

        public Harness Harness { get; }

        public ClientWorld Client => Harness.Clients[0].World;

        public Instances Models { get; } = new();

        public List<ulong> ServerDigests { get; } = [];

        public ServerObject Create(string className, in Matrix4x4 matrix, params (string Key, string Value)[] keys) =>
            Harness.World[Harness.World.Create(TestWorld.Node("fx", [("CLASSNAME", className), .. keys]), matrix)]!;

        // Another world, until the client is in it.
        public void ChangeWorld()
        {
            Harness.World.ChangeWorld("Second", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
            for (var i = 0; i < 20 && Client.WorldName != "Second"; i++)
            {
                Harness.Frame(0);
            }

            Harness.Load();
            Assert.Equal("Second", Client.WorldName);
        }

        public void Frame(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                Harness.Frame();
            }
        }

        public (ClientWorld Client, ClientObject Copy) Copy(ServerObject obj) => (Client, Client[obj.Index]!);

        public void Dispose() => Harness.Dispose();
    }

    private sealed class Instances
    {
        public List<FakeInstance> Created { get; } = [];
    }

    private sealed class FakeModel(bool takesCarrierTime, Instances? instances, bool asksOwner = false) : IClientModel
    {
        public bool TakesCarrierTime => takesCarrierTime;

        public IModelInstance? CreateInstance(in ModelInstanceRequest request)
        {
            var instance = new FakeInstance(request, asksOwner);
            instances?.Created.Add(instance);
            return instance;
        }
    }

    private sealed class FakeInstance(ModelInstanceRequest request, bool asksOwner) : IModelInstance
    {
        public ModelInstanceRequest Request { get; } = request;

        public List<ModelInstanceRefresh> Refreshes { get; } = [];

        public bool Disposed { get; private set; }

        // A trail's 10123F60: the owner says whether an attack runs.
        public bool NeedsRefresh(ClientObject? owner, ClientWorld world) =>
            !asksOwner || (owner is not null && owner.Class.OnMessage(owner, world, new ObjectMessage(GameMessages.ClientTrail)) != 0);

        public void Refresh(in ModelInstanceRefresh refresh) => Refreshes.Add(refresh);

        public void Dispose() => Disposed = true;
    }

    private sealed class Source : Dictionary<int, AnimationSequence>, IAnimationSource
    {
        public AnimationSequence? Find(int animation) => TryGetValue(animation, out var sequence) ? sequence : null;
    }

    private sealed class Sink : IRenderSink
    {
        public List<(int Model, Matrix4x4 Matrix, ModelAnimation State)> Models { get; } = [];
        public List<(string Model, Matrix4x4 Matrix, ModelAnimation State)> NamedModels { get; } = [];
        public List<(Vector3 Position, Vector3 Color, float Radius)> Lights { get; } = [];

        public void AddLight(Vector3 position, Vector3 color, float radius, bool force = false) => Lights.Add((position, color, radius));

        public void AddWorld(int model) { }

        public void AddSky(int model, int flags) { }

        public void SetFog(in ViewFog fog) { }

        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Models.Add((model, matrix, animation));
        public void AddModel(string model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => NamedModels.Add((model, matrix, animation));

        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }
}

/// <summary>
/// A class message's class on the client (stage 5.7, step 3): data [anim0, count] makes count
/// <see cref="SparkClient"/> objects at the point, each living three client ticks.
/// </summary>
internal sealed class SparkSpawnerClient : ClientClass
{
    public const string Name = "SparkSpawner";

    public override void OnClassMessage(ClientWorld world, Vector3 point, ReadOnlySpan<byte> data)
    {
        for (var i = 0; i < data[1]; i++)
        {
            world.CreateClientObject(SparkClient.Name, Matrix4x4.CreateTranslation(point), (int)data[0]);
        }
    }
}

/// <summary>A client-only object with a Particles model in slot 0 that rises a unit a tick and goes after three.</summary>
internal sealed class SparkClient : ClientClass
{
    public const string Name = "Spark";

    public static int Refreshes(ClientObject obj) => ((Data)obj.ClassData!).Refreshes;

    public override void OnCreateClientObject(ClientObject obj, ClientWorld world, object? data)
    {
        obj.ClassData = new Data();
        obj.Core.Anim0 = (short)(int)data!;
        obj.Core.Model0 = (ushort)FindParticles(world);
    }

    public override void OnRefresh(ClientObject obj, ClientWorld world)
    {
        var data = (Data)obj.ClassData!;
        data.Refreshes++;
        if (data.Refreshes >= 3)
        {
            world.DestroyClientObject(obj);
            return;
        }

        world.PlaceClientObject(obj, obj.WorldMatrix * Matrix4x4.CreateTranslation(0, 0, 1));
    }

    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (obj.Core.Model0 != 0)
        {
            sink.AddModel(obj.Core.Model0, world.InterpolatedMatrix(obj), ModelStates.Model(obj, world, 0));
        }
    }

    private static int FindParticles(ClientWorld world)
    {
        for (var number = 1; number < world.Resources.Count; number++)
        {
            if (world.Resources.NameOf(number).StartsWith("CTM:Particles", StringComparison.OrdinalIgnoreCase))
            {
                return number;
            }
        }

        return 0;
    }

    private sealed class Data
    {
        public int Refreshes { get; set; }
    }
}
