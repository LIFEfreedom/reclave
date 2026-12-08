using System.Numerics;
using Reclave.Formats.Models;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class SkinnedMeshTests
{
    // The scoreboard crash of 2026-11-02: a reward item whose skeleton holds only attach
    // points (no nodes) was skinned by an empty pose; a rigid cluster still follows node 0,
    // so such a pose fits nothing and the GUI must fall back to the rigid drawing.
    [Fact]
    public void PoseWithoutNodeMatricesFitsNoCluster()
    {
        Assert.False(SkinnedModel.Fits([RigidCluster()], 0));
        Assert.False(SkinnedModel.Fits([WeightedCluster()], 0));
        Assert.True(SkinnedModel.Fits([], 0));
    }

    [Fact]
    public void PoseFitsRigidAndWeightedClustersWithinItsNodes()
    {
        Assert.True(SkinnedModel.Fits([RigidCluster()], 1));
        Assert.True(SkinnedModel.Fits([WeightedCluster()], 1));
        var beyond = new XmdCluster(0, [Vector3.Zero], [Vector3.UnitX], [Vector2.Zero], [0, 0, 0])
        {
            BoneWeights = new XmdBoneWeights([0], [1], [1], [1]),
        };
        Assert.False(SkinnedModel.Fits([beyond], 1));
        Assert.True(SkinnedModel.Fits([beyond], 2));
    }

    private static XmdCluster RigidCluster() =>
        new(0, [Vector3.Zero], [Vector3.UnitX], [Vector2.Zero], [0, 0, 0]);

    private static XmdCluster WeightedCluster() =>
        new(0, [Vector3.Zero], [Vector3.UnitX], [Vector2.Zero], [0, 0, 0])
        {
            BoneWeights = new XmdBoneWeights([0], [1], [0], [1]),
        };
}
