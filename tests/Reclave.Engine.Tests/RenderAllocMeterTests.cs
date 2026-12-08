using System.Numerics;
using Reclave.Desktop;
using Reclave.Engine.Client;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class RenderAllocMeterTests
{
    // ReviewV4 #242 (#151): the fake sink spends a known block inside the visibility test
    // and another inside a model call; the meter must attribute them apart, forward the
    // calls untouched and restart at zero after a take.
    private sealed class SpendingSink : IRenderSink
    {
        public bool Visible = true;
        public int ModelCalls;
        public int DropShadowCalls;
        public Vector3 DropPosition;
        public float DropAlpha;
        public byte[]? VisibilitySpend;
        public byte[]? ModelSpend;
        public int CharacterShadowCalls;
        public CharacterShadow? Shadow;

        public bool IsVisible(ClientObject obj)
        {
            VisibilitySpend = new byte[8192];
            return Visible;
        }

        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1)
        {
            ModelCalls++;
            ModelSpend = new byte[4096];
        }

        // Overrides the interface default as SceneRenderer does: the silhouette path.
        public void AddCharacterShadow(in CharacterShadow shadow)
        {
            CharacterShadowCalls++;
            Shadow = shadow;
        }

        public void AddDropShadow(Vector3 position, float alpha)
        {
            DropShadowCalls++;
            DropPosition = position;
            DropAlpha = alpha;
        }

        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }

    [Fact]
    public void VisibilityAndSinkBytesAreAttributedApart()
    {
        var meter = new RenderAllocMeter(new SpendingSink());

        Assert.True(meter.IsVisible(null!));
        meter.AddModel(1, Matrix4x4.Identity, default);
        var (visibility, sink) = meter.Take();

        Assert.InRange(visibility, 8192, 8192 + 2048);
        Assert.InRange(sink, 4096, 4096 + 2048);
        Assert.Equal((0L, 0L), meter.Take());
    }

    [Fact]
    public void CallsAreForwardedUnchanged()
    {
        var sink = new SpendingSink { Visible = false };
        var meter = new RenderAllocMeter(sink);

        Assert.False(meter.IsVisible(null!));
        meter.AddModel(1, Matrix4x4.Identity, default);
        Assert.Equal(1, sink.ModelCalls);

        // ReviewV7 D7-1 (also ReviewV4 #242 on master): the character shadow itself
        // is forwarded - the renderer queues a silhouette from it, where the
        // interface default would draw a drop blob instead.
        IRenderSink through = meter;
        through.AddCharacterShadow(new CharacterShadow(4, 1, 2, 3,
            Matrix4x4.CreateTranslation(1, 2, 3), Vector3.Zero, true, false, false, 0.5f));
        Assert.Equal(1, sink.CharacterShadowCalls);
        var shadow = Assert.IsType<CharacterShadow>(sink.Shadow);
        Assert.Equal(4, shadow.Instance);
        Assert.Equal(new Vector3(1, 2, 3), shadow.Placement.Translation);
        Assert.Equal(0.5f, shadow.Alpha);
        Assert.Equal(0, sink.DropShadowCalls);
    }

    [Fact]
    public void EverySinkMemberIsForwardedByTheMeterItself()
    {
        // ReviewV7 D7-1: an interface default the meter does not declare runs on the meter,
        // so the inner sink's override (the renderer's) is never reached.
        var map = typeof(RenderAllocMeter).GetInterfaceMap(typeof(IRenderSink));
        var inherited = map.TargetMethods
            .Where(method => method.DeclaringType != typeof(RenderAllocMeter))
            .Select(method => method.Name);

        Assert.Empty(inherited);
    }

    [Fact]
    public void SummaryListsTheRenderSubPhases()
    {
        var meter = new FrameMeter();
        meter.Start();
        meter.BeginDraw();
        meter.EndDraw(0, 0, default(SceneStatistics));
        Thread.Sleep(5);
        meter.BeginDraw();
        meter.PhaseAlloc(7, 2048);
        meter.PhaseAlloc(8, 1024);
        meter.PhaseAlloc(9, 512);
        meter.EndDraw(0, 0, default(SceneStatistics));

        var summary = meter.Summary("test");
        Assert.Contains("alloc render-vis kb", summary);
        Assert.Contains("alloc render-sink kb", summary);
        Assert.Contains("alloc render-rest kb", summary);
    }
}
