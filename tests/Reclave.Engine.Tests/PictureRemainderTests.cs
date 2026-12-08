using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// #31, what batch AD left (docs/plans/issue-31-picture.md): the lights of a BSP model drawn without
/// lightmaps (MXR.dll 1006B690, 100DA320, 100DB510, 100E8A80, RndrD3D8 10026280 and D3D\vp.xrg),
/// XR_FOGCULLOFFSET (GameClasses.dll 1002C1B0, MXR.dll 100C9530) and the surface versions of the
/// original's best D3D8 path (MXR.dll 1007DDD0, RndrD3D8 1002C650/1002C9E0).
/// </summary>
public sealed class PictureRemainderTests
{
    private static FlickerLight Light(float x, float radius = 100) => new(new Vector3(x, 0, 0), new Vector3(0.5f, 0.25f, 1), radius);

    [Fact]
    public void TheDeviceTakesTheDynamicLightsFirstThenTheTreesParallelAndAmbientEightInAll()
    {
        var tree = new BspLightSample(new Vector3(0.4f, 0.4f, 0.4f), new Vector3(0, 0, 0.5f), 0.25f);
        // Room for more than the device takes: the cap is the pipeline's, not the caller's.
        Span<VertexLight> lights = stackalloc VertexLight[16];

        var two = BspVertexLighting.Build([Light(1), Light(2)], tree, lights);
        Assert.Equal(4, two);
        Assert.Equal(new[] { VertexLightKind.Point, VertexLightKind.Point, VertexLightKind.Parallel, VertexLightKind.Ambient },
            lights[..two].ToArray().Select(light => light.Kind));
        Assert.Equal(new Vector3(1, 0, 0), lights[0].Vector);
        Assert.Equal(0.01f, lights[0].InverseRange);
        Assert.Equal(tree.Direction, lights[2].Vector);

        // Seven dynamic lights leave room for the parallel light only, eight for none of the tree.
        FlickerLight[] many = [.. Enumerable.Range(0, 9).Select(i => Light(i))];
        Assert.Equal(8, BspVertexLighting.Build(many.AsSpan(0, 7), tree, lights));
        Assert.Equal(VertexLightKind.Parallel, lights[7].Kind);
        Assert.Equal(8, BspVertexLighting.Build(many, tree, lights));
        Assert.All(lights[..8].ToArray(), light => Assert.Equal(VertexLightKind.Point, light.Kind));
        Assert.Equal(new Vector3(7, 0, 0), lights[7].Vector);
    }

    [Fact]
    public void TheTreeLightBecomesBytesScaledByHalfAndTwiceForTheParallelAndByFourTimesItsShareForTheAmbient()
    {
        // Colour 0.4 → byte 102; m·(2w + 1)·0.5·2 = 0.4·1.5 = 0.6 ≤ 1.5: s = 0.5. Parallel: 102·0.5 = 51,
        // ·2 = 102; ambient: clamp(4·0.5·0.25) = 0.5 → 51.
        var (parallel, ambient) = BspVertexLighting.Tree(new BspLightSample(new Vector3(0.4f), new Vector3(0, 0, 1), 0.25f));
        Assert.Equal(new Vector3(102 / 255f), parallel);
        Assert.Equal(new Vector3(51 / 255f), ambient);

        // A bright tree: m = 1, w = 1 → 1·3·0.5·2 = 3 > 1.5, s = 0.5 / 3 · 1.5 = 0.25. Parallel 255·0.25 =
        // 63.75 → 63, ·2 = 126; ambient clamp(4·0.25·1) = 1 → 255; red byte of 0.7 is 178.
        (parallel, ambient) = BspVertexLighting.Tree(new BspLightSample(new Vector3(0.7f, 1, 1), new Vector3(1, 0, 0), 1));
        Assert.Equal(new Vector3(88, 126, 126) / 255f, parallel);
        Assert.Equal(new Vector3(178, 255, 255) / 255f, ambient);
    }

    [Fact]
    public void AVertexAddsPointLightsByDistanceAndAngleTheParallelSignedAndTheAmbientAndClamps()
    {
        VertexLight[] lights =
        [
            new(VertexLightKind.Point, new Vector3(0, 0, 50), 0.01f, new Vector3(0.8f, 0.8f, 0.8f)),
            new(VertexLightKind.Parallel, new Vector3(0, 0, -0.5f), 0, new Vector3(0.2f, 0.2f, 0.2f)),
            new(VertexLightKind.Ambient, default, 0, new Vector3(0.1f, 0.3f, 0.95f)),
        ];
        // N = up: point 0.8·1·(1 − 0.5) = 0.4; parallel 0.2·(−0.5) = −0.1; ambient.
        var shade = BspVertexLighting.Shade(lights, Vector3.Zero, Vector3.UnitZ);
        Assert.Equal(0.4f, shade.X, 5);
        Assert.Equal(0.6f, shade.Y, 5);
        Assert.Equal(1f, shade.Z, 5);
        // NODYNAMICLIGHT surfaces: no point light.
        Assert.Equal(0f, BspVertexLighting.Shade(lights, Vector3.Zero, Vector3.UnitZ, dynamic: false).X, 5);
        // Beyond the range the point light is gone; behind it too.
        Assert.Equal(0f, BspVertexLighting.Shade(lights.AsSpan(0, 1), new Vector3(0, 0, -60), Vector3.UnitZ).X, 5);
    }

    [Fact]
    public void FogCullsTheWorldAtItsEndPlusTheOffsetAndNotInWater()
    {
        var air = new ViewFog(100, 2000, 0, 1, CullOffset: 250);
        Assert.Equal(250, FogCull.Offset(air, 5000));
        Assert.Equal(2250, FogCull.BackPlane(air, fogOn: true, 5000));
        // The view's own back plane is nearer, or the fog is off: the view's.
        Assert.Equal(2000, FogCull.BackPlane(air, fogOn: true, 2000));
        Assert.Equal(5000, FogCull.BackPlane(air, fogOn: false, 5000));
        Assert.Equal(5000, FogCull.BackPlane(new ViewFog(100_000, 100_010, 0, 1), fogOn: true, 5000));
        // Under water the offset grows by back − end: the back plane stays.
        var water = new ViewFog(0, 500, 0, 1, CullOffset: 0, InMedium: true);
        Assert.Equal(4500, FogCull.Offset(water, 5000));
        Assert.Equal(5000, FogCull.BackPlane(water, fogOn: true, 5000));
        // The engine's variable 19 is an integer (__ftol2).
        Assert.Equal(4499, FogCull.Offset(water with { Far = 499.75f }, 4999.5f));
    }

    [Fact]
    public void APulledBackPlaneShutsPortalsAndFacesPastIt()
    {
        var view = new PortalView(TestBsp.Corridor(1).Models[0]);
        var eye = new Vector3(0, 0, 50);
        var look = Matrix4x4.CreateLookAt(eye, eye - Vector3.UnitX, Vector3.UnitZ);
        view.Update(eye, look * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 1, 1000), -Vector3.UnitX, 1000);
        Assert.True(view.VisibleLeaves[1]);
        // The portal at x = −100 is 100 away: a back plane at 50 shuts the room behind it.
        view.Update(eye, look * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 1, 50), -Vector3.UnitX, 50);
        Assert.False(view.VisibleLeaves[1]);
        // The floor reaches the eye: it stays.
        Assert.True(view.VisibleFaces[0]);

        Assert.True(PortalView.Beyond(new Vector3(-300, -10, 0), new Vector3(-200, 10, 0), eye, -Vector3.UnitX, 150));
        Assert.False(PortalView.Beyond(new Vector3(-300, -10, 0), new Vector3(-140, 10, 0), eye, -Vector3.UnitX, 150));
        Assert.False(PortalView.Beyond(new Vector3(200, -10, 0), new Vector3(300, 10, 0), eye, -Vector3.UnitX, 150));
    }

    [Fact]
    public void TheProjectionTakesAnotherFarPlane()
    {
        var projection = Microsoft.Xna.Framework.Matrix.CreatePerspectiveFieldOfView(1, 1.5f, 4, 5000);
        var expected = Microsoft.Xna.Framework.Matrix.CreatePerspectiveFieldOfView(1, 1.5f, 4, 2250);
        Assert.Equal(expected, SceneRenderer.WithFarPlane(projection, 4, 2250));
    }

    /// <summary>
    /// The best D3D8 path gives the engine 0x2F7 (1007DDD0: four units 0x7, cube 0x10, NV20 0x20,
    /// pixel shaders 0x240, MultiTxt 0x200, xr_generatesurfaces 0x80); the remake declares 0x31. Of the
    /// install's surface chains only BLOODPOOLA1–4 (CBloodTraces of CWObject_Blood, which the remake
    /// does not have) pick another version with it. Runs with RECLAVE_SBZ1.
    /// </summary>
    [Fact]
    public void OnlyTheBloodTracesPoolsPickAnotherVersionOnTheOriginalsBestPath()
    {
        Surface pool = Chain(("simple", 0x8, 0x1), ("three units", 0x0, 0x3));
        Assert.Equal(0x1, pool.SelectVersion(0x10, SurfaceMaterial.Capabilities).Requirements);
        Assert.Equal(0x3, pool.SelectVersion(0x10, OriginalBestCapabilities).Requirements);

        var sbz1 = Environment.GetEnvironmentVariable("RECLAVE_SBZ1");
        if (sbz1 is not { Length: > 0 }) return;
        var surfaces = new List<Surface>();
        foreach (var path in Directory.EnumerateFiles(Path.Combine(sbz1, "Worlds"), "*.xw", SearchOption.AllDirectories))
        {
            try { surfaces.AddRange(World.Open(path).Models.SelectMany(model => model.Surfaces)); }
            catch (InvalidDataException) { }
        }

        surfaces.AddRange(SurfaceContainer.ReadCompiled(Path.Combine(sbz1, "surfaces", "CompiledSurfaces.xsu")));
        foreach (var path in Directory.EnumerateFiles(Path.Combine(sbz1, "Models"), "*.xmd", SearchOption.AllDirectories))
        {
            try { surfaces.AddRange(Reclave.Formats.Models.XmdModel.Open(path, allLevels: true).Levels.SelectMany(level => level.Surfaces)); }
            catch (Exception e) when (e is InvalidDataException or IOException) { }
        }

        var differ = surfaces.Where(surface => !ReferenceEquals(surface.SelectVersion(0x10, SurfaceMaterial.Capabilities),
            surface.SelectVersion(0x10, OriginalBestCapabilities))).Select(surface => surface.Name.ToUpperInvariant()).Distinct().Order();
        Assert.Equal(BloodTracesPools, differ);
        var requirements = surfaces.SelectMany(surface => surface.Versions()).Select(version => version.Requirements).Distinct().Order();
        Assert.Equal(DataRequirements, requirements);
    }

    private const int OriginalBestCapabilities = 0x2F7;
    private static readonly string[] BloodTracesPools = ["BLOODPOOLA1", "BLOODPOOLA2", "BLOODPOOLA3", "BLOODPOOLA4"];
    private static readonly int[] DataRequirements = [0x0, 0x1, 0x3, 0x10, 0x11, 0x21];

    private static Surface Chain(params (string Name, int Options, int Requirements)[] versions)
    {
        Surface? next = null;
        for (var i = versions.Length - 1; i >= 0; i--)
        {
            next = new Surface(versions[i].Name, SurfaceFlags.None, "", 0, 0, 0, versions[i].Options, versions[i].Requirements, 0, 0, [],
                new Dictionary<string, string>(), next);
        }

        return next!;
    }
}
