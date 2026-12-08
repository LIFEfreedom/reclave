using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class DynamicLightTests
{
    [Fact]
    public void FrameKeepsFirstThirtyTwoVisibleSourcesAndClampsColor()
    {
        var lights = new DynamicLights { Visible = (p, _) => p.X >= 0 };
        lights.Add(new FlickerLight(new(-1, 0, 0), Vector3.One, 10));
        lights.Add(new FlickerLight(Vector3.Zero, Vector3.One, float.NaN));
        for (var i = 0; i < 40; i++) lights.Add(new FlickerLight(new(i, 0, 0), new(2, -1, 0.5f), 10));
        Assert.Equal(32, lights.Count);
        Assert.Equal(31, lights.Sources[^1].Position.X);
        Assert.Equal(new Vector3(1, 0, 0.5f), lights.Sources[0].Color);
        lights.Clear();
        Assert.Empty(lights.Sources.ToArray());
    }

    [Fact]
    public void ForcedTorchBypassesDisabledLightingButKeepsVisibilityAndCapacity()
    {
        var lights = new DynamicLights { Enabled = false, Visible = (p, _) => p.X == 0 };
        var source = new FlickerLight(Vector3.Zero, Vector3.One, 10);
        lights.Add(source);
        Assert.Equal(0, lights.Count);
        lights.Add(source, force: true);
        lights.Add(source with { Position = Vector3.UnitX }, force: true);
        Assert.Equal(1, lights.Count);
    }

    [Fact]
    public void ModelSelectionReplacesFirstLowerPriorityRatherThanTheMinimum()
    {
        var lights = new DynamicLights();
        lights.Add(new FlickerLight(Vector3.Zero, new Vector3(0.3f), 10));
        lights.Add(new FlickerLight(Vector3.Zero, new Vector3(0.1f), 10));
        lights.Add(new FlickerLight(Vector3.Zero, new Vector3(0.4f), 10));
        lights.Add(new FlickerLight(new Vector3(20, 0, 0), Vector3.One, 10));
        Span<FlickerLight> chosen = stackalloc FlickerLight[2];
        Assert.Equal(2, lights.Select(Vector3.Zero, 10, chosen));
        Assert.Equal(new Vector3(0.4f), chosen[0].Color);
        Assert.Equal(new Vector3(0.1f), chosen[1].Color);
        Assert.Equal(0, lights.Select(Vector3.Zero, 10, Span<FlickerLight>.Empty));
    }

    [Fact]
    public void WorldMeshGets32LightsWhileOtherModelsGetTwoMeshSlots()
    {
        // Мировой путь крутит LightPositions[32]; mesh-путь шейдера имеет два слота (MXR100DB510/100E6500).
        Assert.Equal(32, SceneRenderer.DynamicLightBudget(worldMesh: true));
        Assert.Equal(2, SceneRenderer.DynamicLightBudget(worldMesh: false));
    }

    [Fact]
    public void WorldUsesGaussianAndModelUsesLinearAttenuationWithNormalRejection()
    {
        var source = new FlickerLight(new Vector3(0, 0, 5), new Vector3(0.5f), 10);
        Assert.Equal(0.25f, DynamicLights.Diffuse(source, Vector3.Zero, Vector3.UnitZ, world: false).X, 6);
        Assert.Equal(MathF.Exp(-5.75f * 0.25f), DynamicLights.Diffuse(source, Vector3.Zero, Vector3.UnitZ, world: true).X, 6);
        Assert.Equal(Vector3.Zero, DynamicLights.Diffuse(source, Vector3.Zero, -Vector3.UnitZ, world: true));
        Assert.Equal(Vector3.Zero, DynamicLights.Diffuse(source, new Vector3(0, 0, -5), Vector3.UnitZ, world: false));
    }

    [Fact]
    public void WaterSpecularUsesReflectedViewPowerFourAndOnePointFiveStrength()
    {
        var source = new FlickerLight(new Vector3(0, 0, 5), new Vector3(0.5f), 10);
        Assert.Equal(0.5f * 0.5f * 1.5f * 256 / 255,
            WaterTileModel.Specular(source, Vector3.Zero, Vector3.UnitZ, new Vector3(0, 0, 5)).X, 6);
        Assert.Equal(Vector3.Zero, WaterTileModel.Specular(source, Vector3.Zero, Vector3.UnitZ, Vector3.Zero));
    }

    [Fact]
    public void DynLightTimeFadeIsGateAndColorsSwapGreenBlueWithSquaredAlpha()
    {
        var model = Assert.IsType<DynLightModel>(ProceduralModelClasses.CreateDefault().Create("DynLight",
            "C0=0xFFFFFFFF, C1=0xFFFFFFFF, R0=50, R1=50, FI=1, FO=1, DU=4, LO=1 2 3"));
        var animation = new ModelAnimation { Time0 = 0.001f, Colors0 = 0x80102040 };
        var source = model.Source(animation, Matrix4x4.CreateTranslation(10, 0, 0))!.Value;
        var a = 128f / 255;
        Assert.Equal(new Vector3(11, 2, 3), source.Position);
        Assert.Equal(16f / 255 * a * a, source.Color.X, 6);
        Assert.Equal(64f / 255 * a * a, source.Color.Y, 6);
        Assert.Equal(32f / 255 * a * a, source.Color.Z, 6);
        Assert.Equal(source.Color, model.Source(animation with { Time0 = 2 }, Matrix4x4.Identity)!.Value.Color);
        Assert.Null(model.Source(animation with { Time0 = 0 }, Matrix4x4.Identity));
        Assert.Null(model.Source(animation with { Time0 = 4 }, Matrix4x4.Identity));
        Assert.Null(model.Source(animation with { Time0 = 2, Time1 = 1 }, Matrix4x4.Identity));
    }

    [Fact]
    public void OriginalDynLightGoldenRetainsNoisePrecisionAndIsIndependentAcrossCarriers()
    {
        var model = Assert.IsType<DynLightModel>(ProceduralModelClasses.CreateDefault().Create("DynLight",
            "LO=1 2 3, PF=5 7 9, PFS=.7, C0=204 76.5 51 178.5, C1=25.5 153 229.5 102, CFS=3, R0=35, R1=150, RFS=2.7"));
        var animation = new ModelAnimation { Time0 = 17, Anim0 = 17 };
        var matrix = Matrix4x4.CreateRotationX(25 * MathF.PI / 180) * Matrix4x4.CreateRotationZ(40 * MathF.PI / 180);
        matrix.Translation = new(12, -30, 7);
        var first = model.Source(animation, matrix)!.Value;
        model.Source(animation with { Anim0 = 300 }, Matrix4x4.Identity);
        Assert.Equal(first, model.Source(animation, matrix)!.Value);
        Assert.InRange(first.Position.Z, 12.16156f, 12.16159f);
    }
}
