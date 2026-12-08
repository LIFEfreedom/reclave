using System.Numerics;
using Reclave.Formats.Registry;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class PlacementTests
{
    [Theory]
    [InlineData("0,-416,1120", 0, -416, 1120)]
    [InlineData("580.000000 -400.000000 -300.000000", 580, -400, -300)]
    [InlineData("8, 0, 20", 8, 0, 20)]
    [InlineData("5", 5, 5, 5)]
    [InlineData("1,2", 1, 2, 2)]
    [InlineData("", 0, 0, 0)]
    [InlineData("-.5;x+2 3", -0.5f, 2, 3)]
    [InlineData("1e2,3", 100, 2, 3)]
    public void ParseVector_ReadsNumbersLikeTheEngine(string text, float x, float y, float z) =>
        Assert.Equal(new Vector3(x, y, z), ObjectPlacement.ParseVector(text));

    [Fact]
    public void FromKeys_TurnsAngleAndAnglesOppositeWays()
    {
        var angle = ObjectPlacement.FromKeys(Keys(("ANGLE", "90"), ("ANGLES", "0,0,45"), ("ORIGIN", "1,2,3")));
        var angles = ObjectPlacement.FromKeys(Keys(("ANGLES", "0,0,90"), ("ROTATION", "0,0,45")));

        Assert.Equal(new Vector3(1, 3, 3), Round(Vector3.Transform(Vector3.UnitX, angle)));
        Assert.Equal(new Vector3(0, -1, 0), Round(Vector3.Transform(Vector3.UnitX, angles)));
        Assert.Equal(Matrix4x4.Identity, ObjectPlacement.FromKeys(Keys(("NAME", "x"))));
    }

    [Theory]
    [InlineData(10, 20, 30)]
    [InlineData(-170, 60, 100)]
    [InlineData(0, 90, 45)]
    [InlineData(0, -90, -30)]
    public void Angles_RoundTripsTheRotation(float x, float y, float z)
    {
        var matrix = ObjectPlacement.Rotation(new Vector3(x, y, z));
        var again = ObjectPlacement.Rotation(ObjectPlacement.Angles(matrix));

        Assert.True(Distance(matrix, again) < 1e-5f, $"{matrix} != {again}");
    }

    [Fact]
    public void WithMatrix_ReplacesAnglesByRotation()
    {
        var keys = ObjectPlacement.WithMatrix(Keys(("CLASSNAME", "light"), ("ANGLES", "0,0,10"), ("ORIGIN", "1,1,1")), Matrix4x4.CreateTranslation(4, 5, 6));

        Assert.Equal(["CLASSNAME light", "ORIGIN 4,5,6", "ROTATION 0,0,0"], keys.Children.Select(child => child.ToString()));
    }

    private static RegistryNode Keys(params (string Key, string Value)[] keys)
    {
        var node = new RegistryNode("", "");
        foreach (var (key, value) in keys)
        {
            node.Add(new RegistryNode(key, value));
        }

        return node;
    }

    private static Vector3 Round(Vector3 v) => new(MathF.Round(v.X, 4), MathF.Round(v.Y, 4), MathF.Round(v.Z, 4));

    private static float Distance(Matrix4x4 a, Matrix4x4 b)
    {
        var d = a - b;
        return new[] { d.M11, d.M12, d.M13, d.M21, d.M22, d.M23, d.M31, d.M32, d.M33 }.Max(MathF.Abs);
    }
}
