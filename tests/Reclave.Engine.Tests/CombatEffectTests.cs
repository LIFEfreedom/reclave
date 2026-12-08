using System.Numerics;
using System.Text.Json;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Численные эталоны GC:100FFD00, 101288F0, 10129A80, 10129220, 100F4F60 и 100FE300.</summary>
public sealed class CombatEffectTests
{
    [Theory]
    [InlineData("fuse")]
    [InlineData("tongue")]
    [InlineData("sphere")]
    [InlineData("blizzard-rays")]
    [InlineData("blizzard-ribbon")]
    [InlineData("surface-sparks")]
    [InlineData("explosion")]
    [InlineData("explosion-debris")]
    [InlineData("trajectory")]
    [InlineData("glimmer")]
    [InlineData("ring")]
    public void SelectedVectorsMatchExecutionOfOriginal(string kind)
    {
        // Эталон исполняет оригинальные DLL и случайную таблицу; сохраняются начало, середина и конец.
        using var stream = typeof(CombatEffectTests).Assembly.GetManifestResourceStream("CombatEffects.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var matched = 0;
        foreach (var c in fixture.RootElement.EnumerateArray())
        {
            if (c.GetProperty("kind").GetString() != kind) continue;
            matched++;
            var seed = c.TryGetProperty("seed", out var s) ? s.GetInt16() : (short)0;
            if (kind == "trajectory")
            {
                var world = new ClientWorld(new ClientClassRegistry());
                var trails = new DebrisTrails(world.Physics, Matrix4x4.Identity, seed);
                foreach (var expected in Fixture.Rows(c, "vectors"))
                {
                    trails.Sample(c.GetProperty("piece").GetInt32(), expected.GetProperty("index").GetInt32() * .05f, out var p, out var a);
                    float[] actual = [p.X, p.Y, p.Z, a.X, a.Y, a.Z];
                    for (var i = 0; i < actual.Length; i++) AssertNear(expected.GetProperty("values")[i].GetSingle(), actual[i]);
                }
                trails.Sample(0, 3.9f, out var last, out var lastAngles);
                trails.Sample(0, 4, out var held, out var heldAngles);
                Assert.Equal(last, held);
                Assert.Equal(lastAngles, heldAngles);
                continue;
            }
            var animation = new ModelAnimation { Time0 = c.GetProperty("time").GetSingle(), Time1 = 3, Anim0 = seed };
            var vectors = new List<uint[]>();
            var colorIndex = 3;
            switch (kind)
            {
                case "ring":
                    var name = c.GetProperty("name").GetString()!;
                    var ring = Assert.IsType<ExpandRingModel>(ProceduralModelClasses.CreateDefault().Create("ExpandRing", name[(name.IndexOf(':') + 1)..]));
                    foreach (var p in ring.Simulate(animation, Matrix4x4.Identity))
                        vectors.Add([U(p.Position.X), U(p.Position.Y), U(p.Position.Z), U(p.Rotation), U(p.Size), p.Color]);
                    colorIndex = 5;
                    break;
                case "glimmer":
                    var box = c.GetProperty("box");
                    static uint Packed(int min, int max) => (ushort)(short)min | ((uint)(ushort)(short)max << 16);
                    animation = animation with { Colors0 = Packed(box[0].GetInt32(), box[1].GetInt32()), Colors1 = Packed(box[2].GetInt32(), box[3].GetInt32()), Colors2 = Packed(box[4].GetInt32(), box[5].GetInt32()) };
                    var glimmers = new SpritePoint[60];
                    var glimmerCount = Glimmer2Model.Points(animation, c.GetProperty("distance").GetSingle(), glimmers);
                    for (var i = 0; i < glimmerCount; i++) { var p = glimmers[i]; vectors.Add([U(p.Position.X), U(p.Position.Y), U(p.Position.Z), U(p.Rotation), U(p.Size), p.Color]); }
                    colorIndex = 5;
                    break;
                case "fuse":
                case "surface-sparks":
                    var strips = new StripPoint[100];
                    var stripCount = kind == "fuse" ? FuseSparksModel.Sparks(animation, new Vector3(12, -30, 7), strips)
                        : animation.Time0 * (double)3.3333333f > 1 ? 0 : SurfaceDebrisModel.Sparks(animation, 128, strips);
                    for (var i = 0; i < stripCount; i++) { var p = strips[i]; vectors.Add([U(p.Position.X), U(p.Position.Y), U(p.Position.Z), p.Color, U(p.Width), U(p.V), (uint)p.Flags]); }
                    break;
                case "tongue":
                case "blizzard-ribbon":
                    var ribbons = new RibbonPoint[255];
                    animation = animation with { Time1 = 1, Attribute0 = .2f, Anim0 = kind == "tongue" ? c.GetProperty("length").GetInt16() : (short)0, Anim1 = seed, Colors0 = 0x8012A7EF };
                    var fade = Fade(animation.Time0);
                    var ribbonCount = kind == "tongue" ? TongueModel.Points(animation, ribbons) : fade * 200 < 10 ? 0 : BlizzardModel.Spiral(animation.Time0, fade, 0xA0A0FF, ribbons);
                    for (var i = 0; i < ribbonCount; i++) { var p = ribbons[i]; vectors.Add([U(p.Position.X), U(p.Position.Y), U(p.Position.Z), p.Color, U(p.HalfWidth), U(p.V)]); }
                    break;
                case "sphere":
                case "blizzard-rays":
                    var rays = new RayPoint[100];
                    var rayCount = kind == "sphere" ? LightningSphereModel.Points(animation with { Anim0 = 2, Anim1 = 10 }, c.GetProperty("depth").GetSingle(), rays)
                        : BlizzardModel.Lightning(animation.Time0, Fade(animation.Time0), 0xC0C0FF, rays);
                    for (var i = 0; i < rayCount; i++) { var p = rays[i]; vectors.Add([U(p.Position.X), U(p.Position.Y), U(p.Position.Z), U(p.Delta.X), U(p.Delta.Y), U(p.Delta.Z), U(p.HalfWidth), p.Color0, p.Color1]); }
                    colorIndex = 7;
                    break;
                default:
                    animation = animation with { Anim1 = 200 };
                    var curves = new float[9]; var sprites = new SpritePoint[450]; var phases = new float[450];
                    var time = ExplosionModel.WarpedTime(animation);
                    ExplosionModel.Curves((float)(time / (double)animation.Time1), curves);
                    int spriteCount;
                    if (kind == "explosion") spriteCount = ExplosionModel.Puffs(animation, new Vector3(12, -30, 22), curves, sprites, phases);
                    else
                    {
                        var paths = new Vector3[100]; var times = new float[10];
                        var pieces = ExplosionModel.Trails(animation, new Vector3(12, -30, 22), 100, paths, times);
                        spriteCount = ExplosionModel.Debris(animation, time, 100, curves[6], pieces, paths, times, sprites, phases);
                    }
                    for (var i = 0; i < spriteCount; i++) { var p = sprites[i]; vectors.Add([U(p.Position.X), U(p.Position.Y), U(p.Position.Z), U(p.Rotation), U(p.Size), p.Color]); }
                    colorIndex = 5;
                    break;
            }
            Assert.Equal(c.GetProperty("count").GetInt32(), vectors.Count);
            foreach (var expected in Fixture.RowsOrEmpty(c, "vectors"))
            {
                var actual = vectors[expected.GetProperty("index").GetInt32()];
                for (var i = 0; i < actual.Length; i++)
                {
                    var bits = expected.GetProperty("values")[i].GetUInt32();
                    if (i == colorIndex || (colorIndex == 7 && i == 8) || (actual.Length == 7 && i == 6)) Assert.True(bits == actual[i], $"{kind}: {c}, field {i}: {bits:X8} != {actual[i]:X8}");
                    else AssertNear(BitConverter.UInt32BitsToSingle(bits), BitConverter.UInt32BitsToSingle(actual[i]));
                }
            }
        }
        Assert.True(matched > 0);
    }

    [Fact]
    public void RayVerticesTextureCoordinatesColorsAndIndicesMatchOriginal()
    {
        var geometry = new DynamicGeometry { View = new GeometryView(new Vector3(0, -300, 120), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, 4000, default) };
        geometry.Begin(null, default, 0);
        geometry.Rays([new RayPoint(new Vector3(12, -30, 7), new Vector3(40, 0, 20), 4, 0x80112233, 0x40ABCDEF),
            new RayPoint(new Vector3(-20, 10, 30), new Vector3(0, 0, -16), 2, 0xFFFFFFFF, 0x00887766)], Matrix4x4.Identity);
        geometry.End();
        // GC:101717B0 с теми же точками и камерой; целые поля совпадают точно.
        string[] positions = ["41255F64C1E443A441254138", "424957D9C1E443A441F2A09C", "4256A827C1FBBC5C41BD5F64", "415AA09CC1FBBC5C406AFB20",
            "C190088041220F6B41F00000", "C190088041220F6B41600000", "C1AFF780411DF09541600000", "C1AFF780411DF09541F00000"];
        Vector2[] uvs = [Vector2.One, Vector2.UnitX, Vector2.Zero, Vector2.UnitY];
        uint[] colors = [0x80112233, 0x40ABCDEF, 0x40ABCDEF, 0x80112233, 0xFFFFFFFF, 0x00887766, 0x00887766, 0xFFFFFFFF];
        for (var i = 0; i < 8; i++)
        {
            var vertex = geometry.Vertices[i];
            var expected = positions[i];
            var position = new Vector3(BitConverter.UInt32BitsToSingle(Convert.ToUInt32(expected[..8], 16)),
                BitConverter.UInt32BitsToSingle(Convert.ToUInt32(expected[8..16], 16)), BitConverter.UInt32BitsToSingle(Convert.ToUInt32(expected[16..], 16)));
            Assert.InRange(Vector3.Distance(position, new Vector3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z)), 0, .0001f);
            Assert.Equal(uvs[i % 4], new Vector2(vertex.Texel.X, vertex.Texel.Y));
            Assert.Equal(colors[i], ((uint)vertex.Color.A << 24) | ((uint)vertex.Color.R << 16) | ((uint)vertex.Color.G << 8) | vertex.Color.B);
        }
        Assert.Equal(new ushort[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 }, geometry.Indices.ToArray());
    }

    [Fact]
    public void ShadedExpandSphereReceivesColoredDynamicLight()
    {
        var sphere = Assert.IsType<ExpandSphereModel>(ProceduralModelClasses.CreateDefault().Create("ExpandSphere", "FLG=clampcolors+shade,RA0=40,RA1=40"));
        var geometry = new DynamicGeometry { View = new GeometryView(new Vector3(0, -300, 120), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, 4000, default) };
        var frame = new ProceduralFrame(geometry, new EmptyMaterials()) { Light = _ => Vector3.Zero };
        var animation = new ModelAnimation { Time0 = 1, Time1 = 3 };
        sphere.Render(frame, animation, Matrix4x4.Identity);
        geometry.End();
        Assert.All(geometry.Vertices.ToArray(), v => Assert.Equal(0, v.Color.R));
        geometry.Clear();
        frame.Lights.Add(new FlickerLight(new Vector3(0, 0, 100), Vector3.UnitX, 400));
        sphere.Render(frame, animation, Matrix4x4.Identity);
        geometry.End();
        Assert.Contains(geometry.Vertices.ToArray(), v => v.Color.R > 100 && v.Color.G == 0 && v.Color.B == 0);
    }

    [Fact]
    public void ExplosionDrawsAtlasAndFlashOnlyDuringItsLifetime()
    {
        var explosion = Assert.IsType<ExplosionModel>(ProceduralModelClasses.CreateDefault().Create("Explosion", ""));
        var geometry = new DynamicGeometry { View = new GeometryView(new Vector3(0, -300, 120), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, 4000, default) };
        var frame = new ProceduralFrame(geometry, new EmptyMaterials());
        var animation = new ModelAnimation { Time0 = .05f, Time1 = 3, Anim0 = 17, Anim1 = 200 };
        explosion.Render(frame, animation, Matrix4x4.Identity);
        geometry.End();
        Assert.NotEmpty(geometry.Batches);
        Assert.Equal(9999, geometry.Batches[^1].Priority.Offset);
        Assert.Equal(4, geometry.Batches[^1].VertexCount);
        geometry.Clear();
        explosion.Render(frame, animation with { Time0 = 3 }, Matrix4x4.Identity);
        geometry.End();
        Assert.Empty(geometry.Batches);
    }

    private static float Fade(float time) => Math.Min(Math.Min(time * 2, 1), (3 - time) * 2);
    private static uint U(float value) => BitConverter.SingleToUInt32Bits(value);
    private static void AssertNear(float expected, float actual) => Assert.InRange(Math.Abs(actual - expected), 0, .001f);
    private sealed class EmptyMaterials : IProceduralMaterials
    {
        public SurfaceMaterial? Surface(string name) => null;
        public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false) => null;
        public void PrecacheTexture(string name) { }
    }
}
