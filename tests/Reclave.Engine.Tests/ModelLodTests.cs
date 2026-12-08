using System.Text.Json;
using Microsoft.Xna.Framework;
using Reclave.Rendering;
using Xunit;
using Numerics = System.Numerics;

namespace Reclave.Engine.Tests;

public sealed class ModelLodTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1300, 1)]
    [InlineData(1350, 0.5f)]
    [InlineData(1400, 0)]
    [InlineData(1500, 0)]
    public void DropShadowFadesOnlyBetweenOriginalDistances(float distance, float expected) =>
        Assert.Equal(expected, SceneRenderer.DropShadowFade(Numerics.Vector3.Zero, new Numerics.Vector3(distance, 0, 0)), 6);

    [Fact]
    public void CameraDistanceMatchesOriginalX86()
    {
        using var source = typeof(ModelLodTests).Assembly.GetManifestResourceStream("LodCamera.json")!;
        using var document = JsonDocument.Parse(source);
        Assert.Equal(0x027F, document.RootElement.GetProperty("Fpcw").GetInt32());
        foreach (var row in Fixture.Rows(document.RootElement, "Cases"))
        {
            var p = Fixture.Rows(row, "Origin").Select(v => v.GetSingle()).ToArray();
            var v = Fixture.Rows(row, "View").Select(v => v.GetSingle()).ToArray();
            var matrix = new Matrix(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
            var frame = new FrameView(matrix, Matrix.Identity, Vector3.Zero, 0, row.GetProperty("FieldOfView").GetSingle());
            Assert.Equal(row.GetProperty("DistanceBits").GetUInt32(),
                BitConverter.SingleToUInt32Bits(frame.ModelLodDistance(new Numerics.Vector3(p[0], p[1], p[2]), row.GetProperty("Offset").GetSingle())));
        }
    }
}
