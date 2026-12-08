using System.Numerics;
using Reclave.Engine.Client;

namespace Reclave.Desktop;

/// <summary>
/// ReviewV4 #242 (#151): attributes the bytes of one client render between
/// the sink's visibility test, the sink's own work and the client's render work between sink
/// calls (pose evaluation, class render code), so a --measure run shows where the render
/// phase's allocations sit instead of one scene-render figure. A pass-through: the host
/// takes and resets the counters after each render. Every member is forwarded, shadows
/// included: the renderer's own AddCharacterShadow queues a silhouette, and the interface
/// default into AddDropShadow would silently draw a blob instead (ReviewV7 D7-1).
/// </summary>
internal sealed class RenderAllocMeter(IRenderSink inner) : IRenderSink
{
    private long _visibilityBytes;
    private long _sinkBytes;

    /// <summary>The bytes metered since the last take; both counters restart at zero.</summary>
    public (long Visibility, long Sink) Take()
    {
        var taken = (_visibilityBytes, _sinkBytes);
        _visibilityBytes = 0;
        _sinkBytes = 0;
        return taken;
    }

    public bool IsVisible(ClientObject obj)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var visible = inner.IsVisible(obj);
        _visibilityBytes += GC.GetAllocatedBytesForCurrentThread() - before;
        return visible;
    }

    public void AddWorld(int model)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddWorld(model);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddWorld(int model, in ModelAnimation animation)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddWorld(model, animation);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void SetUserPortal(int portal, bool open)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.SetUserPortal(portal, open);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void PrepareView()
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.PrepareView();
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddSky(int model, int flags)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddSky(model, flags);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddSky(int model, int flags, in ModelAnimation animation)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddSky(model, flags, animation);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void SetFog(in ViewFog fog)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.SetFog(fog);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddModel(model, matrix, animation, alpha);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddModelLights(int model, in Matrix4x4 matrix, in ModelAnimation animation)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddModelLights(model, matrix, animation);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddModel(string model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddModel(model, matrix, animation, alpha);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddSkinnedModel(instance, model, nodes, origin, alpha);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, in ModelAnimation animation, float alpha = 1)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddSkinnedModel(instance, model, nodes, origin, animation, alpha);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddBillboard(string surface, Vector3 position, float radius, float time)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddBillboard(surface, position, radius, time);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddLight(Vector3 position, Vector3 color, float radius, bool force = false)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddLight(position, color, radius, force);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddMagicGlow(Vector3 position, Vector3 color, float radius)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddMagicGlow(position, color, radius);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddDropShadow(Vector3 position, float alpha)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddDropShadow(position, alpha);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public void AddCharacterShadow(in CharacterShadow shadow)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.AddCharacterShadow(shadow);
        _sinkBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public bool HighlightsOccluded => inner.HighlightsOccluded;

    public void SetOccludedHighlight(Vector4 color) => inner.SetOccludedHighlight(color);
}
