using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Animations;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Registry;
using Reclave.Formats.Tests;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class ProjectileRenderingTests
{
    [Theory]
    [InlineData(0f, 0f, 0f, 0x08404040)]
    [InlineData(127f, -127f, 63.5f, 0x08800060)]
    [InlineData(-63.5f, 63.5f, -127f, 0x08206000)]
    [InlineData(-0.1f, 0.1f, 1.99f, 0x083F4041)]
    public void MuzzleOffsetUsesTheOriginalBiasedAxisBytes(float x, float y, float z, int packed)
    {
        using var scene = Scene(new Vector3(x, y, z));
        var shot = Shot(scene, 24);

        Assert.Equal(packed, shot.Core.Data6);
        Assert.Equal(Vector3.Zero, shot.Core.Position);
        Assert.Equal(~0x12345678, shot.Core.Data3);
    }

    [Theory]
    [InlineData(0f, 1.5f, 0)]
    [InlineData(1f, 1.5f, 12)]
    [InlineData(16f, 1.5f, 12)]
    [InlineData(24f, 1.5f, 8)]
    [InlineData(48f, 1.5f, 4)]
    [InlineData(96f, 1.5f, 2)]
    [InlineData(100f, 1.5f, 1)]
    [InlineData(24f, 0.3f, 2)]
    public void MuzzleBlendIsSpeedLimitedCappedAndTruncatedToEighths(float speed, float cap, int eighths)
    {
        using var scene = Scene(new Vector3(63.5f, -63.5f, 127));
        var shot = Shot(scene, speed, ("MAXRENDEROFFSETBLENDTIME", cap.ToString(CultureInfo.InvariantCulture)));

        Assert.Equal((eighths << 24) | 0x602080, shot.Core.Data6);
    }

    [Theory]
    [InlineData("Projectile")]
    [InlineData("Tracer")]
    [InlineData("BurstArrow")]
    [InlineData("Homing")]
    [InlineData("Bomb")]
    public void TrueOffsetMovesEveryMovingFamilyToTheMuzzleWithoutARenderOffset(string className)
    {
        var muzzle = new Vector3(31, 17, 9);
        using var scene = Scene(muzzle);
        var matrix = Matrix4x4.CreateRotationZ(MathF.PI / 2);
        matrix.Translation = new Vector3(100, 200, 300);
        var shot = Shot(scene, 24, matrix, className, ("FLAGS", "TRUEOFFSET"),
            ("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,0"));

        Assert.Equal(muzzle, shot.Core.Position);
        Assert.InRange(Vector3.Distance(Vector3.UnitY * 24, shot.Core.Velocity), 0, 1e-5f);
        Assert.InRange(Vector3.Distance(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitX,
            scene.Harness.World.WorldMatrix(shot.Index))), 0, 1e-5f);
        Assert.Equal(PrimitiveType.Point, shot.Core.Primitive);
        Assert.Equal(0x00404040, shot.Core.Data6);
    }

    [Fact]
    public void TrueOffsetSamplesAnimationOneTenthOfASecondAheadAndDoesNotPoisonTheCurrentPose()
    {
        using var scene = Scene(new Vector3(31, 17, 9), animated: true);
        scene.Harness.Frame();
        var before = Shot(scene, 24);
        var future = Shot(scene, 24, ("FLAGS", "TRUEOFFSET"));
        var after = Shot(scene, 24);

        var rotations = new Quaternion[2];
        var moves = new Vector3[2];
        // Текущая серверная поза — конец первого тика; TRUEOFFSET опережает её ещё на 0.1 с.
        scene.Character.Animations.Find((ushort)scene.Character.Core.Anim2)!.Evaluate(TickTime.Seconds + 0.1f, rotations, moves);
        var expected = Vector3.Transform(new Vector3(31, 17, 9), EngineRotation.ToMatrix(rotations[1]));
        Assert.True(Vector3.Distance(expected, new Vector3(31, 17, 9)) > 0.1f);
        Assert.InRange(Vector3.Distance(expected, future.Core.Position), 0, 1e-4f);
        Assert.Equal(before.Core.Data6, after.Core.Data6);
        Assert.Equal(Vector3.Zero, after.Core.Position);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingMuzzleKeepsTheLaunchPositionAndNoRenderOffset(bool trueOffset)
    {
        using var scene = Scene(Vector3.One, point: 9);
        var matrix = Matrix4x4.CreateTranslation(30, 40, 50);
        var shot = Shot(scene, 24, matrix, "Projectile", ("FLAGS", trueOffset ? "TRUEOFFSET" : ""));

        Assert.Equal(matrix.Translation, shot.Core.Position);
        Assert.Equal(0x00404040, shot.Core.Data6);
    }

    [Theory]
    [InlineData(8, 0f, 1f)]
    [InlineData(8, 0.25f, 0.609375f)]
    [InlineData(8, 0.5f, 0.3125f)]
    [InlineData(8, 1f, 0f)]
    [InlineData(8, 1.5f, 0f)]
    [InlineData(0, 0f, 1f)]
    [InlineData(0, 2f, 1f)]
    [InlineData(160, 5f, 0.609375f)]
    public void ClientDrawsAllModelsWithTheOriginalOffsetAndCurveWithoutMovingPhysics(int eighths, float time, float factor)
    {
        using var scene = Scene(Vector3.Zero);
        var origin = new Vector3(100, 200, 300);
        var shot = Shot(scene, 0, Matrix4x4.CreateTranslation(origin), "Projectile",
            ("MODEL", @"weapons\muzzle"), ("MODEL1", @"weapons\muzzle"), ("MODEL2", @"weapons\muzzle"));
        // Независимый эталон слова, не результат упаковщика сервера.
        shot.Core.Data6 = (eighths << 24) | 0x602080;
        scene.Harness.Frame();
        var ticks = (int)(time / TickTime.Seconds);
        for (var tick = 0; tick < ticks; tick++) scene.Harness.Frame();
        var world = scene.Harness.Clients[0].World;
        world.Fraction = (time / TickTime.Seconds) - ticks;
        var copy = Assert.IsType<ClientObject>(world[shot.Index]);
        copy.Core.AnimationTick = world.ServerTick - ticks;
        Assert.Equal(time, world.AnimationTime(copy), 4);
        Assert.Equal(shot.Core.Data6, copy.Core.Data6);
        var core = copy.Core;
        var matrix = copy.WorldMatrix;
        var sink = new Models();

        copy.Class.OnRender(copy, world, sink);

        Assert.Equal(3, sink.Matrices.Count);
        var expected = origin + (new Vector3(63.5f, -63.5f, 127) * factor);
        Assert.All(sink.Matrices, rendered => Assert.InRange(Vector3.Distance(expected, rendered.Translation), 0, 1e-4f));
        Assert.Equal(core, copy.Core);
        Assert.Equal(matrix, copy.WorldMatrix);
        Assert.Equal(origin, shot.Core.Position);
    }

    [Fact]
    public void ComposedRotationVelocityAndTheTurnedFrameReachTheClient()
    {
        using var scene = Scene(Vector3.Zero);
        var shot = Shot(scene, 0, Matrix4x4.Identity, "Bouncer", ("ROTVELOCITY", "0.1,0.2,0.3"),
            ("PHYSPRIM0", "BOX,1,1,1,0,0,0,,PROJECTILE,0"), ("MODEL", @"weapons\muzzle"));
        for (var tick = 0; tick < 3; tick++) scene.Harness.Frame();
        var world = scene.Harness.Clients[0].World;
        var copy = Assert.IsType<ClientObject>(world[shot.Index]);

        Assert.InRange(Vector3.Distance(shot.Core.RotationAxis, copy.Core.RotationAxis), 0, 1e-5f);
        Assert.Equal(shot.Core.RotationSpeed, copy.Core.RotationSpeed, 5);
        Assert.InRange(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX, scene.Harness.World.WorldMatrix(shot.Index)),
            Vector3.TransformNormal(Vector3.UnitX, copy.WorldMatrix)), 0, 1e-3f);
        world.Fraction = 1;
        var sink = new Models();
        copy.Class.OnRender(copy, world, sink);
        Assert.Single(sink.Matrices);
        Assert.InRange(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX, copy.WorldMatrix),
            Vector3.TransformNormal(Vector3.UnitX, sink.Matrices[0])), 0, 1e-3f);
    }

    private static ProjectileObject Shot(SceneData scene, float speed, params (string Key, string Value)[] keys) =>
        Shot(scene, speed, Matrix4x4.Identity, "Projectile", keys);

    private static ProjectileObject Shot(SceneData scene, float speed, Matrix4x4 matrix, string className,
        params (string Key, string Value)[] keys) => Assert.IsAssignableFrom<ProjectileObject>(scene.Harness.World[
            scene.Harness.World.Create(ObjectPlacement.WithMatrix(TestWorld.Node("shot", [("CLASSNAME", className),
                ("VELOCITY", speed.ToString(CultureInfo.InvariantCulture)), ("COLORS3", "0x12345678"), .. keys]), matrix),
                owner: scene.Character.Index, data: new EffectPassport { MuzzleWeapon = scene.Weapon })]);

    private static SceneData Scene(Vector3 muzzle, int point = 2, bool animated = false)
    {
        var weaponKeys = TestWorld.Node("weapon", ("RPGCLASS", "summon"), ("MODEL", @"weapons\muzzle"),
            ("ATTACHROTTRACK", animated ? "1" : "0"), ("ATTACHPOINT", "0"), ("MUZZLEATTACHPOINT", point.ToString(CultureInfo.InvariantCulture)));
        var weapon = Assert.IsAssignableFrom<RpgItem>(new RpgFactory(TemplateLibrary.FromNodes([weaponKeys])).Create("weapon"));
        var files = TestWorld.Files();
        files.AddXmd(@"XMD:players\muzzle", CombatTests.Model([], [Vector3.Zero], articulated: animated));
        files.AddXmd(@"XMD:weapons\muzzle", CombatTests.Model([], [Vector3.Zero, Vector3.One, muzzle]));
        if (animated)
        {
            using var file = DataFile.Read(new MemoryStream(AnimationBuilder.Set(AnimationBuilder.Sequence(0, 0, 0,
                new TestKey(1, [Quaternion.Identity, Quaternion.Identity], [Vector3.Zero, Vector3.Zero]),
                new TestKey(1, [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2)], [Vector3.Zero, Vector3.Zero])))));
            files.AddAnimationSet("Muzzle", AnimationSet.Read(file));
        }

        var harness = new Harness(1, files: files, level: []);
        harness.Load();
        var characterKeys = TestWorld.Node("owner", ("CLASSNAME", "Character"), ("MODEL", @"players\muzzle"),
            ("PHYS_WIDTH", "13"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"));
        if (animated) characterKeys.SetValue("FORCEANIM", "Muzzle:0");
        var character = Assert.IsType<CharacterObject>(harness.World[harness.World.Create(characterKeys)]);
        harness.World.Physics.PlaceAt(character.Index, Vector3.Zero);
        return new SceneData(harness, character, weapon);
    }

    private sealed record SceneData(Harness Harness, CharacterObject Character, RpgItem Weapon) : IDisposable
    {
        public void Dispose() => Harness.Dispose();
    }

    private sealed class Models : IRenderSink
    {
        public List<Matrix4x4> Matrices { get; } = [];
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Matrices.Add(matrix);
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }
}
