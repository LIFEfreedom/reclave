using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The Particles class of stage 5.7, step 5 (GameClasses.dll CXR_Model_Particles;
/// analysis/work/stage57/research-particles.md): its keys and their defaults, the emitter's history,
/// the cells of births and the stages of a batch, the vertices — on the CPU, without a device.
/// </summary>
public sealed class ParticleTests
{
    // The camera 200 units behind the origin along −Y, looking down +Y with Z up: right is +X.
    private static readonly GeometryView Camera = new(new Vector3(0, -200, 0), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, 4000, default) { ViewportScale = 640 };

    [Fact]
    public void TheDefaultsAreTheOriginals()
    {
        var p = ParticleParameters.Parse("");
        Assert.Equal(("DotParticle", 0f, 500), (p.Surface, p.SurfacePriority, p.MaxParticles));
        Assert.Equal((1f, 0f, 3f, 0f), (p.TimeScale, p.TimeOffset, p.Duration, p.DurationNoise));
        Assert.Equal((0.01f, 1, 1f, 0f), (p.TimeCell, p.ParticlesPerCell, p.TimeCellSpread, p.EmitStop));
        Assert.Equal(new Vector4(255), p.Color);
        Assert.Equal((1f, 1f), (p.SpreadA, p.SpreadB));
        Assert.Equal(3f, p.LifeAverage);
        Assert.Equal(0.2f, p.HistoryStep, 6);

        // AL0 = 1, AL1 = 0: a particle fades out linearly over its life; SZ 10 everywhere is constant.
        Assert.Equal(ParticleBlockMode.Linear, p.Alpha.Mode);
        Assert.Equal(ParticleBlockMode.Constant, p.Size.Mode);
        Assert.Equal((ParticleBlockMode.None, 100f), (p.Move.Mode, p.Move.Scale));
        Assert.Equal(ParticleBlockMode.None, p.Rotation.Mode);

        // SPA = SPB = 1 make the cone of directions, and DIS 0 is not 1: the shape scale is on.
        Assert.Equal(ParticleSetup.Directions | ParticleSetup.ShapeScale, p.Setup);
        Assert.Equal(-0.5f, p.EmitterSpeedFactor, 6);
    }

    [Fact]
    public void KeysAreReadAsTheClassReadsThem()
    {
        var p = ParticleParameters.Parse("SU=p_fireblob02#3,MP=0x20,DU=2,DUN=1,CO=0x80402010,CON=10,LO=5,DIS=1 2,FL=QD+al+CT,DI=Sphere,HO=1,DR=10,MV4=20,LS=50,FI=0.25,UNKNOWN=7");
        Assert.Equal(("p_fireblob02", 3f, 32), (p.Surface, p.SurfacePriority, p.MaxParticles));
        Assert.Equal(new Vector4(0x40, 0x20, 0x10, 0x80), p.Color);

        // One number is all four channels; a vector repeats its last number.
        Assert.Equal(new Vector4(10), p.ColorNoise);
        Assert.Equal(new Vector3(5), p.LocalOffset);
        Assert.Equal(new Vector3(10, 20, 20), p.ShapeSize);

        // Flags and shapes ignore case; both name tables apply.
        Assert.Equal(ParticleFlags.Quads | ParticleFlags.Align | ParticleFlags.ClientTime, p.Flags);
        Assert.Equal((ParticleShape.Sphere, true), (p.Shape, p.Hollow));
        Assert.Equal(new Vector3(1), p.Rotate);
        Assert.Equal(2f, p.Move.Frequency, 6);
        Assert.Equal(0.5f, p.Stretch, 6);
        Assert.Equal(0.5 - 50, p.EmitterSpeedFactor, 4);
        Assert.Equal((4f, 0.5f, 0.5f), (p.FadeInInverse, p.SystemFadeIn, p.SystemFadeOut));
        Assert.Equal(2.5f, p.LifeAverage);
        Assert.Equal(ParticleSetup.Directions | ParticleSetup.ShapeScale | ParticleSetup.LocalOffset | ParticleSetup.ColorNoise, p.Setup);
        Assert.False(ProceduralModelClasses.CreateDefault().Create("Particles", "FL=ct")!.TakesCarrierTime);
        Assert.True(ProceduralModelClasses.CreateDefault().Create("Particles", "FL=hf")!.TakesCarrierTime);
    }

    [Theory]
    [InlineData("1 2 3", 1, 2, 3, 255)]
    [InlineData("7", 7, 7, 7, 7)]
    [InlineData("1,2", 1, 2, 30, 40)]
    [InlineData("1 2 3 4", 1, 2, 3, 4)]
    [InlineData("", 0, 0, 0, 0)]
    public void AColourGivesItsChannelsAsTheOriginalCounts(string value, float r, float g, float b, float a) =>
        Assert.Equal(new Vector4(r, g, b, a), ParticleParameters.ParseColor(value, new Vector4(10, 20, 30, 40)));

    [Fact]
    public void AeAndAsqTurnAlignOnAndTheBlocksTakeTheirModes()
    {
        Assert.Equal(ParticleFlags.Align | ParticleFlags.AlignExtended, ParticleParameters.Parse("FL=ae").Flags);
        Assert.Equal(ParticleFlags.Align | ParticleFlags.AlignSquare, ParticleParameters.Parse("FL=asq").Flags);
        Assert.Equal(ParticleBlockMode.None, ParticleParameters.Parse("AL0=0,AL1=0").Alpha.Mode);
        Assert.Equal(ParticleBlockMode.Constant, ParticleParameters.Parse("AL0=0.5,AL1=0.5").Alpha.Mode);
        Assert.Equal(ParticleBlockMode.Random, ParticleParameters.Parse("SZ1=20").Size.Mode);
        Assert.Equal(ParticleBlockMode.Noise, ParticleParameters.Parse("SZ1=20,SZ4=3").Size.Mode);
        Assert.Equal(ParticleBlockMode.Linear, ParticleParameters.Parse("SZ2=20,SZ3=20").Size.Mode);
        Assert.Equal(ParticleShape.Unknown, ParticleParameters.ParseShape("blob"));
        Assert.Equal(ParticleShape.Cylinder, ParticleParameters.ParseShape("4"));
    }

    [Theory]
    [InlineData(2.7f, 2)]
    [InlineData(3.0f, 2)]
    [InlineData(2.5f, 2)]
    [InlineData(4.0f, 4)]
    [InlineData(0.2f, 0)]
    [InlineData(-1.7f, -1)]
    public void ACellIsFistpOfHalfLess(float x, int cell) => Assert.Equal(cell, ParticlesModel.CellOf(x));

    [Fact]
    public void TheColourPacksAsArgbRoundedToEvenAndSaturated() =>
        Assert.Equal(0x80FF0002u, ParticlesModel.PackArgb(new Vector4(300, -5, 2.5f, 127.5f)));

    [Fact]
    public void TheHistoryStampsTheNewestWhenItMakesARecordAndStartsAgainWhenTimeRunsBack()
    {
        var history = new ParticleHistory(0.1f);
        history.Push(At(0, 0, 0), 0.5f, 7);

        // An empty ring at a time past 0 gets the matrix at time 0 first.
        Assert.Equal((2, 0.5f, 0f), (history.Count, history[history.Head].Time, history[history.Tail].Time));

        // Past a step from the record before the newest, the newest is stamped with the new time —
        // keeping its old place — and a new one made; within a step the newest is overwritten.
        history.Push(At(1, 0, 0), 0.6f, 7);
        Assert.Equal(3, history.Count);
        Assert.Equal((Vector3.Zero, 0.6f), (Previous(history).Position, Previous(history).Time));
        history.Push(At(2, 0, 0), 0.65f, 0);
        Assert.Equal(3, history.Count);
        history.Push(At(3, 0, 0), 0.75f, 0);
        Assert.Equal(4, history.Count);
        Assert.Equal((new Vector3(2, 0, 0), 0.75f, 0u), (Previous(history).Position, Previous(history).Time, Previous(history).Flag));

        // The flag at a time is the record's at or before it; the place between two records.
        Assert.Equal(7u, history.FlagAt(0.3f));
        Assert.Equal(0u, history.FlagAt(0.75f));
        Assert.Equal(2 * (0.1f / 0.15f), history.PositionAt(0.7f).Position.X, 5);
        Assert.False(history.IsStill());

        // More than 0.2 s back: a new ring.
        history.Push(At(0, 0, 0), 0.5f, 0);
        Assert.Equal(2, history.Count);
    }

    [Fact]
    public void ASimpleSystemBornsItsCellsAtTheEmitter()
    {
        // DU 1, TC 0.1: at t = 2 the cells 19…10 are alive (cell 20 is born at 2.0 + jitter, 0 is too old).
        var (frame, model) = Frame("DU=1,TC=0.1,FL=nl,SPA=0,SPB=0");
        var batches = Capture(frame);
        model.Render(frame, new ModelAnimation { Time0 = 2, Anim0 = 0 }, Matrix4x4.CreateTranslation(10, 20, 30));

        var batch = Assert.Single(batches);
        Assert.InRange(batch.Count, 8, 11);
        Assert.All(batch.Positions, position => Assert.Equal(new Vector3(10, 20, 30), position));
        Assert.All(batch.Ages, age => Assert.InRange(age, 0, 1));

        // Triangles of three vertices; the corners c − u − v, c + 3u − v, c − u + 3v of a size 10.
        Assert.Equal(3 * batch.Count, frame.Geometry.VertexCount);
        var first = frame.Geometry.Vertices[0];
        Assert.Equal(new Microsoft.Xna.Framework.Vector3(5, 20, 35), first.Position);
        Assert.Equal(new Microsoft.Xna.Framework.Vector2(2, 0), frame.Geometry.Vertices[1].Texel);
    }

    [Fact]
    public void TheSamePictureComesForTheSameTimeAndSeedAndAnotherForAnotherSeed()
    {
        const string Fire = "DU=1.5,DUN=1,TC=0.02,VE=40,VEN=20,SPA=0.3,SPB=0.2,OFB=0.25,DI=sphere,DIS=2,SZ0=8,SZ1=20,SZ2=4,SZ3=12,CON=40,RT1=6,RT3=-6,AX=0 0 30,MV1=5,MV3=10,MV4=8,FL=al";
        float[] Run(short seed)
        {
            var (frame, model) = Frame(Fire);
            model.Render(frame, new ModelAnimation { Time0 = 3.3f, Anim0 = seed }, Matrix4x4.CreateRotationZ(0.4f) * Matrix4x4.CreateTranslation(0, 100, 0));
            var result = new float[frame.Geometry.VertexCount * 3];
            for (var i = 0; i < frame.Geometry.VertexCount; i++)
            {
                var v = frame.Geometry.Vertices[i].Position;
                (result[3 * i], result[(3 * i) + 1], result[(3 * i) + 2]) = (v.X, v.Y, v.Z);
            }

            return result;
        }

        var a = Run(17);
        Assert.NotEmpty(a);
        Assert.Equal(a, Run(17));
        Assert.NotEqual(a, Run(18));
    }

    [Fact]
    public void NormalizedParticleAgeUsesTheExactLifetimeReciprocal()
    {
        var (frame, model) = Frame("DU=3,TC=0.1,FL=nl,SPA=0,SPB=0");
        var count = 0;
        frame.Particles.Output = (workspace, _) =>
        {
            count += workspace.Count;
            for (var i = 0; i < workspace.Count; i++)
            {
                Assert.InRange(MathF.Abs(workspace.Tau[i] - workspace.Age[i] / 3f), 0, 1e-7f);
            }
        };
        model.Render(frame, new ModelAnimation { Time0 = 2 }, Matrix4x4.Identity);
        Assert.True(count > 0);
    }

    [Fact]
    public void FarSystemsDropTheirLevelOfDetailGroupsAndBeyond4000NothingIsDrawn()
    {
        var (frame, model) = Frame("DU=1,TC=0.01,SPA=0,SPB=0");
        var batches = Capture(frame);
        model.Render(frame, new ModelAnimation { Time0 = 5 }, Matrix4x4.CreateTranslation(0, 1500, 0));

        // At 1 700 groups 0…2 are gone: only ids with none of bits 0…2 are born.
        Assert.NotEmpty(batches);
        Assert.All(batches.SelectMany(batch => batch.Ids), id => Assert.Equal(0, id & 7));
        Assert.Equal(7, frame.Particles.LodMask);

        var (far, farModel) = Frame("DU=1,TC=0.01,SPA=0,SPB=0");
        farModel.Render(far, new ModelAnimation { Time0 = 5 }, Matrix4x4.CreateTranslation(0, 4000, 0));
        Assert.Equal(0, far.Geometry.VertexCount);
    }

    [Fact]
    public void MpStopsTheSystemAndTheBatchesAreDrawnFromTheLastBack()
    {
        var (frame, model) = Frame("DU=2,TC=0.01,MP=100,VE=10,FL=nl,SPA=0,SPB=0");
        var batches = Capture(frame);
        model.Render(frame, new ModelAnimation { Time0 = 5 }, Matrix4x4.Identity);

        Assert.Equal(100, batches[0].Count + batches[1].Count);
        Assert.InRange(batches[0].Count, 60, 64);
        Assert.All(batches.Skip(2), batch => Assert.Equal(0, batch.Count));
        Assert.True(frame.Particles.Overflow);
        Assert.Equal(100, frame.Geometry.Particles);

        // The chain's last batch comes first: its first particle's corners lead the vertices.
        var second = batches[1].Positions[0];
        var drawn = frame.Geometry.Vertices[0].Position;
        Assert.Equal(second.X - 5, drawn.X, 3);
    }

    [Fact]
    public void QuadsComeWithASizeOver15AndTheFlagStays()
    {
        var (frame, model) = Frame("DU=1,TC=0.1,SZ0=16,SZ1=16,SZ2=16,SZ3=16,FL=nl,SPA=0,SPB=0");
        model.Render(frame, new ModelAnimation { Time0 = 2 }, Matrix4x4.Identity);
        Assert.Equal(ParticleFlags.Quads, model.Parameters.Flags & ParticleFlags.Quads);
        Assert.Equal(0, frame.Geometry.VertexCount % 4);
        Assert.Equal(frame.Geometry.VertexCount / 4 * 6, frame.Geometry.IndexCount);
    }

    [Fact]
    public void WithoutAHistoryTheClassBecomesNhAndWithOneTheDrawingRecordsTheEmitter()
    {
        var (frame, model) = Frame("DU=1,TC=0.1,FL=nl,SPA=0,SPB=0");
        var history = (ParticleHistory)model.CreateInstance(default)!;
        Assert.Equal(model.Parameters.HistoryStep, history.Step);

        // The history must reach back a life: the first frame at 2 s has records at 0 and 2 only.
        model.Render(frame, new ModelAnimation { Time0 = 2, Instance = history }, Matrix4x4.CreateTranslation(0, 50, 0));
        Assert.Equal(2, history.Count);
        Assert.True(frame.Geometry.VertexCount > 0);

        var (bare, bareModel) = Frame("DU=1,TC=0.1,FL=nl,SPA=0,SPB=0");
        bareModel.Render(bare, new ModelAnimation { Time0 = 2 }, Matrix4x4.Identity);
        Assert.Equal(ParticleFlags.NoHistory, bareModel.Parameters.Flags & ParticleFlags.NoHistory);
        Assert.Null(bareModel.CreateInstance(default));
    }

    [Fact]
    public void FadeStillWithoutHistoryKeepsTheParticlesAndTheirAlpha()
    {
        var (frame, model) = Frame("DU=1,TC=0.1,FL=nl+fs,SPA=0,SPB=0");
        var alpha = new List<float>();
        frame.Particles.Output = (workspace, _) => alpha.AddRange(workspace.Alpha[..workspace.Count]);
        model.Render(frame, new ModelAnimation { Time0 = 2 }, Matrix4x4.Identity);
        Assert.Null(frame.Particles.History);
        Assert.NotEmpty(alpha);
        Assert.All(alpha, value => Assert.InRange(value, float.Epsilon, 1));
        var (ordinary, withoutFade) = Frame("DU=1,TC=0.1,FL=nl,SPA=0,SPB=0");
        var expected = new List<float>();
        ordinary.Particles.Output = (workspace, _) => expected.AddRange(workspace.Alpha[..workspace.Count]);
        withoutFade.Render(ordinary, new ModelAnimation { Time0 = 2 }, Matrix4x4.Identity);
        Assert.Equal(expected, alpha);
    }

    [Theory]
    [InlineData(true, 2, "$$$DEFAULT$$$")]
    [InlineData(false, 2, "DotParticle")]
    [InlineData(true, 100, "DotParticle")]
    public void ShowOverflowUsesSurfaceZeroOnlyWhenTheLimitIsReached(bool show, int maximum, string expected)
    {
        var materials = new RecordingMaterials();
        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, materials);
        var model = (ParticlesModel)ProceduralModelClasses.CreateDefault().Create("Particles",
            $"DU=1,TC=0.1,MP={maximum},FL=nl{(show ? "+sof" : "")},SPA=0,SPB=0")!;
        model.Render(frame, new ModelAnimation { Time0 = 2 }, Matrix4x4.Identity);
        Assert.True(frame.Geometry.VertexCount > 0);
        Assert.Equal(expected, Assert.Single(materials.Surfaces));
        frame.Geometry.Clear();
        model.Render(frame, new ModelAnimation { Time0 = .12f }, Matrix4x4.Identity);
        Assert.True(frame.Geometry.VertexCount > 0);
        Assert.Equal("DotParticle", materials.Surfaces[^1]);
    }

    [Fact]
    public void SurfaceLibraryRegistersSurfaceZeroBeforeCompiledSurfaces()
    {
        var ordinary = SurfaceText.Read(Reclave.Formats.Registry.EntityText.Parse("{ \"CLASSNAME\" \"SURFACE\" \"NAME\" \"ordinary\" }"))[0];
        var duplicate = SurfaceText.Read(Reclave.Formats.Registry.EntityText.Parse("{ \"CLASSNAME\" \"SURFACE\" \"NAME\" \"$$$DEFAULT$$$\" \"FLAGS\" \"1\" }"))[0];
        var surfaces = SurfaceLibrary.CreateSurfaces([ordinary, duplicate]);
        Assert.Same(ordinary, surfaces.Find("ordinary"));
        Assert.Equal(SurfaceFlags.None, surfaces.Find("$$$DEFAULT$$$")!.Flags);
        Assert.Equal(2, surfaces.Count);
        Assert.NotNull(SurfaceLibrary.CreateSurfaces([]).Find("$$$DEFAULT$$$"));
    }

    [Fact]
    public void OriginalSurfaceZeroUsesItsDefaultTextureAndOpaqueLayer()
    {
        var surface = SurfaceLibrary.CreateDefaultSurface();
        Assert.Equal("$$$DEFAULT$$$", surface.Name);
        Assert.Equal(SurfaceFlags.None, surface.Flags);
        var layer = Assert.Single(Assert.Single(Assert.Single(surface.Sequences).KeyFrames).Layers);
        Assert.Equal("SPECIAL_DEFAULTSURF", layer.Texture);
        Assert.Equal(RasterMode.Replace, layer.RasterMode);
        Assert.Equal(CompareFunction.LessEqual, layer.DepthFunction);
    }

    private sealed class RecordingMaterials : IProceduralMaterials
    {
        public List<string> Surfaces { get; } = [];
        public SurfaceMaterial? Surface(string name) { Surfaces.Add(name); return null; }
        public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false) => null;
        public void PrecacheTexture(string name) { }
    }

    [Fact]
    public void ParticlesBornAlongAMovingHistoryStayWhereTheEmitterWas()
    {
        var (frame, model) = Frame("DU=1,TC=0.05,FL=nl,SPA=0,SPB=0");
        var history = (ParticleHistory)model.CreateInstance(default)!;
        for (var tick = 0; tick <= 40; tick++)
        {
            history.Push(Matrix4x4.CreateTranslation(tick * 10, 0, 0), tick * 0.05f, 1);
        }

        var batches = Capture(frame);
        model.Render(frame, new ModelAnimation { Time0 = 2, Instance = history }, Matrix4x4.CreateTranslation(400, 0, 0));
        var batch = Assert.Single(batches);
        for (var i = 0; i < batch.Count; i++)
        {
            // The emitter moved 200 a second; a particle stays where the history had it at its birth.
            // A record is made by stamping the newest with the new time, so the history runs one
            // write (here a tick, 10 units) behind: 200·birth − 10.
            Assert.InRange(batch.Positions[i].X - ((batch.Births[i] * 200) - 10), -0.01f, 0.01f);
        }
    }

    // ReviewV11 R11-2: the box of the history was in the axes DR turns, and the renderer took it in the
    // carrier's: the trails of QueenBlast and AssemblyBlast blinked, drawn or dropped by the turn.
    [Theory]
    [InlineData("MP=125,TS=2,DU=2,VE=40,VEN=5,DR=9 -9 0,SZ0=30,SZ1=30,SPA=0.05,SPB=0.05,OFB=0.25,FL=qd", 0)]
    [InlineData("MP=125,TS=2,DU=2,VE=40,VEN=5,SZ0=30,SZ1=30,SPA=0.05,SPB=0.05,OFB=0.25,FL=qd", 0.4f)]
    [InlineData("MP=125,TS=2,DU=2,VE=40,VEN=5,SZ0=30,SZ1=30,SPA=0.05,SPB=0.05,OFB=0.25,FL=qd+wr", 0.4f)]
    public void TheBoxHoldsEveryParticleOfATurningTrail(string parameters, float turn)
    {
        var (frame, model) = Frame(parameters);
        var history = (ParticleHistory)model.CreateInstance(default)!;
        var batches = Capture(frame);
        for (var tick = 1; tick <= 60; tick++)
        {
            var matrix = Matrix4x4.CreateRotationZ(tick * turn) * Matrix4x4.CreateTranslation(tick * 25, 0, 0);
            var shaped = matrix; var time = tick * 0.05f;
            model.Shape(ref shaped, ref time);
            history.Push(shaped, time, 1);
            var animation = new ModelAnimation { Time0 = tick * 0.05f, Instance = history };
            var box = model.Box(animation, matrix);
            batches.Clear();
            model.Render(frame, animation, matrix);
            Assert.True(Matrix4x4.Invert(matrix, out var inverse));
            Assert.All(batches.SelectMany(batch => batch.Positions), position =>
            {
                var local = Vector3.Transform(position, inverse);
                Assert.True(box.Min.X <= local.X && local.X <= box.Max.X && box.Min.Y <= local.Y && local.Y <= box.Max.Y
                    && box.Min.Z <= local.Z && local.Z <= box.Max.Z, $"tick {tick}: {local} outside {box}");
            });
        }
    }

    [Fact]
    public void TheBoxOfAStillEmitterIsThatOfTheModel()
    {
        var (_, model) = Frame("MP=100,VE=40,DI=up");
        var history = (ParticleHistory)model.CreateInstance(default)!;
        var matrix = Matrix4x4.CreateTranslation(100, 200, 300);
        for (var tick = 1; tick <= 30; tick++) { history.Push(matrix, tick * 0.05f, 1); }
        Assert.Equal(model.Box(new ModelAnimation(), matrix), model.Box(new ModelAnimation { Instance = history }, matrix));
    }

    [Fact]
    public void TheRegistryKnowsTheClass()
    {
        var model = ProceduralModelClasses.CreateDefault().Create("particles", "DU=1");
        Assert.IsType<ParticlesModel>(model);
        Assert.Equal(["DotParticle"], model.PrecacheSurfaces);
    }

    [Fact]
    public void TheDirectionTableReadsTheSineTableByFistp()
    {
        // A quarter turn about Z and 0 up: +Y; half a turn up from the plane: −X… (cos b = −1).
        Assert.Equal(new Vector3(0, 1, 0), ParticlesModel.DirectionOf(0.25f, 0), new Vector3Comparer(1e-6f));
        Assert.Equal(new Vector3(-1, 0, 0), ParticlesModel.DirectionOf(0, 0.5f), new Vector3Comparer(1e-6f));
        var (sin, cos) = ParticlesModel.RotationSinCos(MathF.PI / 2);
        Assert.Equal(1f, sin);
        Assert.InRange(cos, -1e-6f, 1e-6f);
    }

    // Golden vectors of the original's 101133C0, executed under the emulator (analysis/work/stage57/step5/emu,
    // functions.json): the angles and the direction as float bits.
    [Theory]
    [InlineData(0x00000000u, 0x00000000u, 0x3F800000u, 0x00000000u, 0x00000000u)]
    [InlineData(0x3E800000u, 0x00000000u, 0x250D3132u, 0x3F800000u, 0x00000000u)]
    [InlineData(0x3F000000u, 0x00000000u, 0xBF800000u, 0x250D3132u, 0x00000000u)]
    [InlineData(0xBF000000u, 0x00000000u, 0xBF800000u, 0x250D3132u, 0x00000000u)]
    [InlineData(0x3E000000u, 0x00000000u, 0x3F3504F3u, 0x3F3504F3u, 0x00000000u)]
    [InlineData(0xBE000000u, 0x00000000u, 0x3F3504F3u, 0xBF3504F3u, 0x00000000u)]
    [InlineData(0xBF800000u, 0x00000000u, 0x3F800000u, 0x00000000u, 0x00000000u)]
    [InlineData(0x3E99999Au, 0x00000000u, 0xBE9E37F3u, 0x3F73750Du, 0x00000000u)]
    [InlineData(0xBEBD70A4u, 0x00000000u, 0xBF2F3A4Bu, 0xBF3A9C25u, 0x00000000u)]
    [InlineData(0x00000000u, 0x3F46E979u, 0x3E2CD5EFu, 0x00000000u, 0xBF7C521Du)]
    [InlineData(0x3EFFFEB0u, 0x3F800000u, 0xBF7FFFECu, 0x38C90AB0u, 0x00000000u)]
    public void DirectionsMatchTheOriginalsBitForBit(uint a, uint b, uint x, uint y, uint z) =>
        Assert.Equal((x, y, z), Bits(ParticlesModel.DirectionOf(Float(a), Float(b))));

    // Golden vectors of the original's 10113BA0 at seed 0: DI, HO, the seed after, the point (before DIS).
    [Theory]
    [InlineData(1, false, 3, 0xBEFF5BFFu, 0x3D823908u, 0xBE9D073Au)]
    [InlineData(1, true, 3, 0xBF000000u, 0xBEFF5BFFu, 0x3D823908u)]
    [InlineData(2, false, 3, 0xBE8B5A2Fu, 0xBDEB581Fu, 0xBB18395Du)]
    [InlineData(2, true, 2, 0xBEEBCDC9u, 0xBE471E30u, 0xBB80CAD9u)]
    [InlineData(3, false, 2, 0xBEFFF9ADu, 0xBB80CAD9u, 0x3D823908u)]
    [InlineData(3, true, 2, 0xBEFFF9ADu, 0xBB80CAD9u, 0x3D823908u)]
    [InlineData(4, false, 3, 0x3E8B5DA0u, 0x3DEB5DEFu, 0xBEFF5BFFu)]
    [InlineData(4, true, 3, 0x3E8B5DA0u, 0x3DEB5DEFu, 0x3F000000u)]
    [InlineData(5, false, 0, 0u, 0u, 0u)]
    [InlineData(5, true, 0, 0u, 0u, 0u)]
    public void ShapePointsMatchTheOriginalsBitForBit(int shape, bool hollow, int seedAfter, uint x, uint y, uint z)
    {
        var seed = 0;
        var point = ParticlesModel.ShapePointOf((ParticleShape)shape, hollow, ref seed, Vector3.One);
        Assert.Equal((seedAfter, x, y, z), (seed, Bits(point).X, Bits(point).Y, Bits(point).Z));

        // Tetraid writes nothing: the last point stays.
        seed = 0;
        Assert.Equal(Vector3.One, ParticlesModel.ShapePointOf(ParticleShape.Tetraid, hollow, ref seed, Vector3.One));
    }

    private static float Float(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    private static (uint X, uint Y, uint Z) Bits(Vector3 v) => (BitConverter.SingleToUInt32Bits(v.X), BitConverter.SingleToUInt32Bits(v.Y), BitConverter.SingleToUInt32Bits(v.Z));

    [Fact]
    public void ThePresetTablesAreRandFromSeedOneAlternately()
    {
        // Р15 row 6: rand() from seed 1 — the same numbers MFloat's table starts with, taken in turn.
        Assert.Equal(MFloatRandom.Table[0], ParticleSystemTables.Floats[0]);
        Assert.Equal(MFloatRandom.Table[2], ParticleSystemTables.Floats[1]);
        Assert.Equal((int)(MFloatRandom.Words[1] * (double)BitConverter.Int32BitsToSingle(0x38000100) * 255), ParticleSystemTables.Bytes[0]);
        Assert.All(ParticleSystemTables.Bytes, b => Assert.InRange(b, 0, 255));
    }

    [Theory]
    [InlineData(300, 20)]
    [InlineData(200, 40)]
    [InlineData(100, 60)]
    [InlineData(80, 80)]
    [InlineData(50, 100)]
    [InlineData(30, 120)]
    public void TorchFireDrawsMoreFlamesTheNearerTheCamera(float depth, int flames)
    {
        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, new NoMaterials());
        var model = ProceduralModelClasses.CreateDefault().Create("Particles_TorchFire", "")!;
        model.Render(frame, new ModelAnimation { Time0 = 0.37f, Anim0 = 0x101 }, Matrix4x4.CreateTranslation(0, depth - 200, 0));
        Assert.Equal(flames, frame.Geometry.Particles);
        Assert.Equal(3 * flames, frame.Geometry.VertexCount);
        Assert.Equal(["P_Soft1"], model.PrecacheTextures);
    }

    [Fact]
    public void Explosion2bDrawsThreePuffsAndEightRingsForTwoSeconds()
    {
        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, new NoMaterials());
        var model = ProceduralModelClasses.CreateDefault().Create("Particles_Explosion2b", "")!;
        model.Render(frame, new ModelAnimation { Time0 = 0.5f }, Matrix4x4.Identity);
        Assert.Equal(220, frame.Geometry.Particles);
        Assert.Equal(4 * 220, frame.Geometry.VertexCount);

        frame.Geometry.Clear();
        model.Render(frame, new ModelAnimation { Time0 = 2.01f }, Matrix4x4.Identity);
        Assert.Equal(0, frame.Geometry.VertexCount);
    }

    [Fact]
    public void PointSpritesAreQuadsOfHalfTheSizeFromAQuarterUpAndLeft()
    {
        var geometry = new DynamicGeometry { View = Camera };
        geometry.Begin(null, DrawPriority.TransparentAt(Vector3.Zero), 0);
        geometry.PointSprites([new PointSprite(new Vector3(0, 0, 0), 0xFF00FF00)], Matrix4x4.Identity, 8, triangles: false);
        geometry.End();

        // Camera space X right (+X), Y down (−Z): the first corner is (−2, 0, +2), the quad's side 4.
        Assert.Equal(new Microsoft.Xna.Framework.Vector3(-2, 0, 2), geometry.Vertices[0].Position);
        Assert.Equal(new Microsoft.Xna.Framework.Vector3(2, 0, -2), geometry.Vertices[2].Position);
    }

    private static Matrix4x4 At(float x, float y, float z) => Matrix4x4.CreateTranslation(x, y, z);

    private static ParticleHistory.Record Previous(ParticleHistory history) =>
        history[(history.Head + ParticleHistory.Capacity - 1) % ParticleHistory.Capacity];

    private static (ProceduralFrame Frame, ParticlesModel Model) Frame(string parameters)
    {
        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, new NoMaterials());
        var model = (ParticlesModel)ProceduralModelClasses.CreateDefault().Create("Particles", parameters)!;
        return (frame, model);
    }

    private static List<Batch> Capture(ProceduralFrame frame)
    {
        var batches = new List<Batch>();
        frame.Particles.Output = (w, _) =>
        {
            var n = w.Count;
            batches.Add(new Batch(
                n,
                w.Id[..n],
                w.Birth[..n],
                w.Age[..n],
                w.Position[..n].Select(p => new Vector3(p.X, p.Y, p.Z)).ToArray()));
        };

        return batches;
    }

    private sealed record Batch(int Count, int[] Ids, float[] Births, float[] Ages, Vector3[] Positions);

    private sealed class NoMaterials : IProceduralMaterials
    {
        public SurfaceMaterial? Surface(string name) => null;

        public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false) => null;

        public void PrecacheTexture(string name)
        {
        }
    }

    private sealed class Vector3Comparer(float tolerance) : IEqualityComparer<Vector3>
    {
        public bool Equals(Vector3 a, Vector3 b) => Vector3.Distance(a, b) <= tolerance;

        public int GetHashCode(Vector3 v) => 0;
    }
}
