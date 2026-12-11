using System.Diagnostics;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The numbers in a procedural model's name come from the host or a world file, and one name closed the
/// client or held its frame for seconds (docs/decisions.md 67; ReviewV11 R11-1).
/// </summary>
public sealed class ProceduralModelLimitTests
{
    // Far above what a frame may take and far below what these names took without the limits.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private static readonly GeometryView Camera = new(new Vector3(0, -200, 0), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, 4000, default) { ViewportScale = 640 };

    private static DynamicGeometry Render(string className, string parameters)
    {
        var model = ProceduralModelClasses.CreateDefault().Create(className, parameters)!;
        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, new NoMaterials());
        var clock = Stopwatch.StartNew();
        model.Render(frame, new ModelAnimation { Time0 = 1, Anim1 = 100 }, Matrix4x4.Identity);
        frame.Geometry.End();
        Assert.True(clock.Elapsed < Patience, $"{className}:{parameters} took {clock.Elapsed}");
        return frame.Geometry;
    }

    // ReviewV12 R12-3.
    [Fact]
    public void TheLeastSizeOfAnExplosionHasItsBounds() =>
        Assert.Equal(65536, new ExplosionModel().BoundRadius(new ModelAnimation { Anim1 = short.MinValue }));

    // ReviewV12 R12-5: the alpha of the tick after the end wrapped around to 255.
    [Fact]
    public void ARingPastItsEndIsTransparent()
    {
        var ring = Assert.IsType<ExpandRingModel>(ProceduralModelClasses.CreateDefault().Create("ExpandRing", "FI=0.1,PP=5,TC=0.1,DU=1,RI0=1"));
        Assert.Contains(ring.Simulate(new ModelAnimation { Time0 = 0.9f, Time1 = 1 }, Matrix4x4.Identity), point => point.Color >> 24 != 0);
        var past = ring.Simulate(new ModelAnimation { Time0 = 1.05f, Time1 = 1 }, Matrix4x4.Identity);
        Assert.NotEmpty(past);
        Assert.All(past, point => Assert.Equal(0u, point.Color >> 24));
    }

    [Theory]
    [InlineData("Sphere", "SEG=300,SID=300")]
    [InlineData("Sphere", "SEG=2000000000,SID=2000000000")]
    [InlineData("Sphere", "SEG=5000,SID=5000,FLG=flatshade+cullsort")]
    [InlineData("ExpandSphere", "SEG=300,SID=300")]
    [InlineData("ExpandSphere", "SEG=2000000000,SID=2000000000,FLG=bendnormals")]
    public void ASphereOfTooManyPartsIsDrawnWithTheMostItMayHave(string className, string parameters)
    {
        const int Most = SphereModel.MaxParts;
        var geometry = Render(className, parameters);
        var triangles = 2 * Most * (Most - 1);
        Assert.Equal(parameters.Contains("cullsort", StringComparison.Ordinal) ? 2 * triangles : triangles, geometry.IndexCount / 3);
    }

    [Theory]
    [InlineData("Particles", "PP=500000000,EP=0,FL=nl")]           // Every one is born and culled.
    [InlineData("Particles", "PP=300000,MP=2000000000,FL=nl")]     // All of the newest cell, not born yet.
    [InlineData("Particles", "TC=0.000000002,MP=2000000000,FL=nl")]
    [InlineData("Particles", "PP=0,TC=0.000000002,FL=nl")]          // None is born, but every cell is gone through.
    [InlineData("ExpandRing", "PP=500000000,EP=0")]
    [InlineData("ExpandRing", "PP=300000,MP=2000000000")]
    [InlineData("ExpandRing", "TC=0.000000002,MP=2000000000")]
    [InlineData("ExpandRing", "PP=0,TC=0.000000002")]
    public void ASystemOfTooManyParticlesIsCutShort(string className, string parameters)
    {
        var geometry = Render(className, parameters);
        Assert.InRange(geometry.VertexCount, parameters.StartsWith("TC=", StringComparison.Ordinal) ? 1 : 0, ParticleParameters.MostParticles * 4);
    }

    // Not only the keys known to be dangerous: whatever a class reads, a name may give it any number.
    [Theory]
    [InlineData("2000000000")]
    [InlineData("-2000000000")]
    [InlineData("0.0000000001")]
    [InlineData("0")]
    public void NoNumberInANameStopsAFrame(string number)
    {
        string[] keys = ["SEG", "SID", "RA0", "RA1", "RA2", "RA3", "SCL", "FT", "PTH", "MP", "PP", "TC", "TCS", "DU", "DUN", "ES", "EP", "EPC",
            "TS", "TO", "SZ0", "SZ1", "SZ2", "SZ3", "SZ4", "RI0", "RI1", "RI2", "RI3", "RI5", "DI", "DIS", "VE", "SD", "SMT", "FI", "LS", "DR",
            "SEGMENTS", "SEGLEN", "DURATION", "WIDTH", "TEXREPLEN", "FADEINTIME", "FADEOUTTIME", "FLG", "FL", "FLAGS"];
        foreach (var className in ProceduralModelClasses.CreateDefault().Names)
        {
            Render(className, string.Join(',', keys.Select(key => key + "=" + number)));
            foreach (var key in keys) { Render(className, key + "=" + number); }
        }
    }

    private sealed class NoMaterials : IProceduralMaterials
    {
        public SurfaceMaterial? Surface(string name) => null;
        public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false) => null;
        public void PrecacheTexture(string name) { }
    }
}
