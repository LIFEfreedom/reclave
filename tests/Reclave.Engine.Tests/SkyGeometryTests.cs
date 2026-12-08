using Microsoft.Xna.Framework;
using Reclave.Formats.Skies;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV2 №151: геометрия неба строится в буфер вызывающего — те же квады без аллокаций.</summary>
public sealed class SkyGeometryTests
{
    private static SkyLayerKey Key(int flags = 0, System.Numerics.Vector4 parameters = default) => new(
        flags, 1, "sky", 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF,
        System.Numerics.Vector3.Zero, parameters, 1, 0);

    [Fact]
    public void BoxBuildsSixFaces()
    {
        Span<SkyQuad> quads = stackalloc SkyQuad[6];
        var n = SkyGeometry.Build(SkyLayerType.Box, Key(), 0, quads);
        Assert.Equal(6, n);
        for (var i = 0; i < n; i++) { Assert.Equal(i, quads[i].Frame); }
    }

    [Fact]
    public void EnvBoxSkipsBottomOnFlag()
    {
        Span<SkyQuad> quads = stackalloc SkyQuad[6];
        Assert.Equal(6, SkyGeometry.Build(SkyLayerType.EnvBox, Key(), 0, quads));
        Assert.Equal(5, SkyGeometry.Build(SkyLayerType.EnvBox, Key(flags: 1), 0, quads));
    }

    [Fact]
    public void PlaneBuildsOneQuadAtHeight()
    {
        Span<SkyQuad> quads = stackalloc SkyQuad[6];
        var n = SkyGeometry.Build(SkyLayerType.Sky, Key(parameters: new System.Numerics.Vector4(10, 5, 1, 0)), 3, quads);
        Assert.Equal(1, n);
        Assert.Equal(new Vector3(-5, -5, 10), quads[0].A);
        Assert.Equal(new Vector3(5, -5, 10), quads[0].B);
        Assert.Equal(new Vector3(5, 5, 10), quads[0].C);
        Assert.Equal(new Vector3(-5, 5, 10), quads[0].D);
    }

    [Fact]
    public void SameInputBuildsSameQuads()
    {
        var key = Key(parameters: new System.Numerics.Vector4(10, 5, 2, 0.25f));
        Span<SkyQuad> first = stackalloc SkyQuad[6];
        Span<SkyQuad> second = stackalloc SkyQuad[6];
        var n = SkyGeometry.Build(SkyLayerType.Sky, key, 7, first);
        Assert.Equal(n, SkyGeometry.Build(SkyLayerType.Sky, key, 7, second));
        for (var i = 0; i < n; i++) { Assert.Equal(first[i], second[i]); }
    }

    [Fact]
    public void VoidBuildsNothing()
    {
        Span<SkyQuad> quads = stackalloc SkyQuad[6];
        Assert.Equal(0, SkyGeometry.Build(SkyLayerType.Void, Key(), 0, quads));
    }
}
