using System.Numerics;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class ResourceManagerTests
{
    [Fact]
    public void ResolvedXmdIsReusedWithoutAllocating()
    {
        // ReviewV4 #242 (#151): drawn models resolve their .xmd on every frame (a LOD
        // level, a skeleton); the name was cut into two fresh strings on every call.
        var files = TestWorld.Files();
        var model = CombatTests.Model([], [Vector3.Zero]);
        files.AddXmd("XMD:thing", model);

        Assert.Same(model, files.GetXmd("XMD:thing"));
        // A part after a second ':' is not the path: the same model answers.
        Assert.Same(model, files.GetXmd("XMD:thing:2"));

        var (silent, report) = FrameAllocationTests.Measure(() => Assert.Same(model, files.GetXmd("XMD:thing")), warmup: 100);
        Assert.True(silent, report);
    }
}
