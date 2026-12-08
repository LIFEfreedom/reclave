using System.Numerics;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// #39: ExpandRing turns its emitter by RI3/RI4 with a plain rotation. The original writes the
/// product over the emitter row by row and deforms the ring; after comparing both variants the
/// owner chose the plain rotation on 2026-11-12 (docs/decisions.md, «Отличия от оригинала»).
/// </summary>
public sealed class ExpandRingRotationTests
{
    private const float Epsilon = 1e-6f;

    [Fact]
    public void AQuarterTurnAboutYIsAPlainRotation()
    {
        var turn = LightningSphereModel.Rotation(new Vector3(0, 0.25f, 0));
        var turned = ExpandRingModel.Turn(turn, Matrix4x4.Identity);

        // A plain rotation: (−ε,0,1) / (0,1,0) / (−1,0,−ε). The original's deformation would give a
        // third row of (ε,0,−1): it reads the first row it has already overwritten.
        AssertRow(turned, 0, new Vector3(0, 0, 1));
        AssertRow(turned, 1, new Vector3(0, 1, 0));
        AssertRow(turned, 2, new Vector3(-1, 0, 0));
        Assert.True(Matrix4x4.Decompose(turned, out var scale, out _, out _));
        Assert.Equal(1, scale.X, 5);
        Assert.Equal(1, scale.Z, 5);
    }

    [Fact]
    public void TheTurnKeepsTheEmittersTranslationAndIdentityKeepsTheEmitter()
    {
        var emitter = Matrix4x4.CreateRotationZ(0.3f) * Matrix4x4.CreateTranslation(12, -30, 7);
        Assert.Equal(emitter, ExpandRingModel.Turn(Matrix4x4.Identity, emitter));
        var turn = LightningSphereModel.Rotation(new Vector3(0.1f, 0.25f, 0.05f));
        Assert.Equal(emitter.Translation, ExpandRingModel.Turn(turn, emitter).Translation);
    }

    private static void AssertRow(in Matrix4x4 matrix, int row, Vector3 expected)
    {
        var actual = row switch
        {
            0 => new Vector3(matrix.M11, matrix.M12, matrix.M13),
            1 => new Vector3(matrix.M21, matrix.M22, matrix.M23),
            _ => new Vector3(matrix.M31, matrix.M32, matrix.M33),
        };
        Assert.True(Vector3.Distance(expected, actual) < Epsilon * 10, $"row {row}: {actual} instead of {expected}");
    }
}
