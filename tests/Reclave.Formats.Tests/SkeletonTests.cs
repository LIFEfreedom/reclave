using System.Numerics;
using Reclave.Formats.Animations;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Models;
using Reclave.Formats.Surfaces;
using Xunit;
using static Reclave.Formats.Tests.AnimationBuilder;

namespace Reclave.Formats.Tests;

public sealed class SkeletonTests
{
    // The engine's quarter turn about Z takes +X to −Y.
    private static readonly Quaternion QuarterZ = new(0, 0, MathF.Sqrt(0.5f), MathF.Sqrt(0.5f));
    private static readonly Quaternion TiltX = EngineRotation.FromAngles(0.08f, 0, 0);

    // Root, pelvis at z 10, spine at z 20, head at z 30, a chain; rotation track = node index.
    private static readonly Skeleton Chain = new(
        [
            new SkeletonNode(Vector3.Zero, 0, 1, 0, 0, 0),
            new SkeletonNode(new Vector3(0, 0, 10), 1, 1, 0, 1, 1),
            new SkeletonNode(new Vector3(0, 0, 20), 2, 1, 1, 2, -1),
            new SkeletonNode(new Vector3(0, 0, 30), 3, 0, 2, 3, -1),
        ],
        [1, 2, 3],
        [new Vector3(0, -5, 25)]);

    [Fact]
    public void Read_ParsesTheSkeletonAndNormalizesWeights()
    {
        byte[] nodes =
        [
            .. Node(Vector3.Zero, first: 0, count: 1, parent: 0, rotation: 0, move: 0),
            .. Node(new Vector3(0, 0, 10), first: 1, count: 0, parent: 0, rotation: 1, move: -1),
        ];
        var skeleton = TestNode.Dir(
            "SKELETON",
            0,
            TestNode.Leaf("NODES", nodes, userData0: 2),
            TestNode.Leaf("NODEINDICES", Int16(1), userData0: 1),
            TestNode.Leaf("ATTACHPOINTS", [.. Int16(0x100, 0, 0), .. Single(1, 2, 3)], userData0: 1));

        // Vertex 0: 200/255 + 100/255 > 1, the last weight becomes the rest. Vertex 1: one node,
        // weight 1 whatever is stored. Vertex 2: 0.6 + 0.6 is clamped to 1, the last gets 0.
        byte[] info = [.. Int32(0x0000_0200, 0x0002_0100, 0x0003_0300)];
        byte[] influences = [0, 200, 1, 100, 1, 250, 0, 153, 1, 153, 0, 51];
        var cluster = TestNode.Dir(
            "CLUSTER",
            0,
            TestNode.Leaf("MISCELLANEOUS", [.. Int16(0, 0), .. Int32(0, 0), .. Single(0, 0, 0, 1, 1, 1)]),
            TestNode.Leaf("VERTEXFRAMES", VertexFrame(Vector3.Zero, Vector3.UnitX, Vector3.UnitY), userData0: 1),
            TestNode.Leaf("TVERTEXFRAMES", [.. Int32(3), .. Single(0, 0, 0, 0, 0, 0)], userData0: 1, userData1: 0),
            TestNode.Leaf("BONEVERTEXINFO", info, userData0: 3),
            TestNode.Leaf("BONEINFLUENCE", influences, userData0: 6, userData1: 0x200),
            TestNode.Leaf("TRIANGLES", Int16(0, 1, 2), userData0: 1));
        var model = TestNode.Dir(
            "EXTENDEDMODEL",
            0,
            TestNode.Leaf("SURFACES", SurfaceBuilder.Surface("SKIN", SurfaceFlags.None, [[new TestLayer("SKIN")]]), userData0: 1),
            TestNode.Dir("CLUSTERS", 0, cluster),
            skeleton);
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, model)));

        var xmd = XmdModel.Read(file);

        var read = xmd.Skeleton!;
        Assert.Equal(2, read.Nodes.Count);
        Assert.Equal(new SkeletonNode(new Vector3(0, 0, 10), 1, 0, 0, 1, 1), read.Nodes[1]); // track 1 always moves
        Assert.Equal([1], read.ChildIndices);
        Assert.Equal([new Vector3(1, 2, 3)], read.AttachPoints);
        Assert.Equal((2, 2), (read.RotationTracks, read.MoveTracks));
        var weights = xmd.Levels[0].Clusters[0].BoneWeights!;
        Assert.Equal([0, 2, 3], weights.First);
        Assert.Equal([2, 1, 3], weights.Count);
        Assert.Equal([0, 1, 1, 0, 1, 0], weights.Nodes);
        float[] expected = [200 / 255f, 1 - (200 / 255f), 1, 153 / 255f, 1 - (153 / 255f), 0];
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.True(MathF.Abs(expected[i] - weights.Weights[i]) < 1e-6f, $"{i}: {weights.Weights[i]}");
        }
    }

    [Fact]
    public void Skeleton_RefusesChildListsThatAreNotATree()
    {
        SkeletonNode[] nodes = [new(Vector3.Zero, 0, 2, 0, 0, 0), new(Vector3.Zero, 2, 0, 0, 1, -1)];

        Assert.Throws<InvalidDataException>(() => new Skeleton(nodes, [1, 1], []));
        Assert.Throws<InvalidDataException>(() => new Skeleton(nodes, [1, 7], []));
    }

    [Fact]
    public void Pose_AtRestIsTheIdentity()
    {
        var pose = new SkeletonPose(Chain);

        pose.Evaluate([], Matrix4x4.Identity);

        Assert.All(pose.Matrices, matrix => Near(Matrix4x4.Identity, matrix));
    }

    [Fact]
    public void Pose_TurnsNodesAboutTheirCentresAndPlacesTheRoot()
    {
        var pose = new SkeletonPose(Chain);
        pose.Rotations[2] = QuarterZ;
        pose.Moves[1] = new Vector3(1, 2, 3);
        pose.Rotations[0] = EngineRotation.FromMatrix(Matrix4x4.CreateRotationZ(MathF.PI));
        pose.Moves[0] = new Vector3(100, 0, 0);

        pose.UpdateMatrices();

        // Spine: (p − c)·R + c, R takes +X to −Y; then the pelvis moves by +(1, 2, 3); then the
        // root turns half a turn about its centre and moves to (100, 0, 0).
        var p = new Vector3(5, 0, 25);
        var spine = Vector3.Transform(new Vector3(5, 0, 5), EngineRotation.ToMatrix(QuarterZ)) + new Vector3(0, 0, 20);
        var pelvis = spine + new Vector3(1, 2, 3);
        var world = new Vector3(-pelvis.X, -pelvis.Y, pelvis.Z) + new Vector3(100, 0, 0);
        Assert.True(Vector3.Distance(world, Vector3.Transform(p, pose.Matrices[2])) < 1e-4f, $"{Vector3.Transform(p, pose.Matrices[2])}");

        // A node without its own turn keeps its centre where the parent puts it.
        var head = Chain.Nodes[3].Center;
        Assert.True(Vector3.Distance(Vector3.Transform(head, pose.Matrices[2]), Vector3.Transform(head, pose.Matrices[3])) < 1e-4f);
    }

    [Fact]
    public void Layers_ReplaceBlendAndDropTheRootTracks()
    {
        var turned = Constant(QuarterZ, new Vector3(4, 0, 0));
        var rest = Constant(Quaternion.Identity, Vector3.Zero);
        var pose = new SkeletonPose(Chain);

        pose.ApplyLayers([new AnimationLayer(turned, 0)], keepRootTracks: false);
        Assert.Equal(Quaternion.Identity, pose.Rotations[0]);
        Assert.Equal(Vector3.Zero, pose.Moves[0]);
        NearRotation(QuarterZ, pose.Rotations[3]);
        Assert.Equal(new Vector3(4, 0, 0), pose.Moves[1]);

        pose.ApplyLayers([new AnimationLayer(rest, 0), new AnimationLayer(turned, 0, Weight: 0.5f)], keepRootTracks: true);
        NearRotation(Quaternion.Normalize(Quaternion.Identity + QuarterZ), pose.Rotations[0]);
        NearRotation(Quaternion.Normalize(Quaternion.Identity + QuarterZ), pose.Rotations[2]);
        Assert.Equal(new Vector3(2, 0, 0), pose.Moves[1]);
    }

    [Fact]
    public void Layers_FromANodeOutsideTheTreeSurviveACycleInItsChildLists()
    {
        // ReviewV9 F9-1: node 1 and node 2 are outside the tree from node 0 and name each other as
        // children; the constructor checks only the tree, so the layer's walk must not loop.
        var skeleton = new Skeleton(
            [
                new SkeletonNode(Vector3.Zero, 0, 0, 0, 0, 0),
                new SkeletonNode(Vector3.Zero, 0, 1, 0, 1, -1),
                new SkeletonNode(Vector3.Zero, 1, 1, 1, 2, -1),
            ],
            [2, 1],
            []);
        var pose = new SkeletonPose(skeleton);

        pose.ApplyLayers([new AnimationLayer(Constant(QuarterZ, Vector3.Zero), 0, Node: 1)], keepRootTracks: false);

        Assert.Equal(Quaternion.Identity, pose.Rotations[0]);
        NearRotation(QuarterZ, pose.Rotations[1]);
        NearRotation(QuarterZ, pose.Rotations[2]);
    }

    [Fact]
    public void Layers_WalkAChainDeeperThanTheStackWouldHold()
    {
        // ReviewV9 F9-1: a damaged model may chain 30 000 nodes; the walk must not recurse per node.
        const int count = 30_000;
        var nodes = new SkeletonNode[count];
        for (var i = 0; i < count; i++)
        {
            nodes[i] = new SkeletonNode(Vector3.Zero, i, i + 1 < count ? 1 : 0, Math.Max(0, i - 1), i == count - 1 ? 1 : -1, i == 0 ? 0 : -1);
        }

        var pose = new SkeletonPose(new Skeleton(nodes, [.. Enumerable.Range(1, count - 1)], []));

        pose.ApplyLayers([new AnimationLayer(Constant(QuarterZ, Vector3.Zero), 0, Node: 1)], keepRootTracks: false);

        NearRotation(QuarterZ, pose.Rotations[1]);
    }

    [Fact]
    public void Layers_FromANodeChangeOnlyItsSubtree()
    {
        var pose = new SkeletonPose(Chain);

        pose.ApplyLayers([new AnimationLayer(Constant(Quaternion.Identity, Vector3.Zero), 0), new AnimationLayer(Constant(QuarterZ, new Vector3(4, 0, 0)), 0, Node: 2)], keepRootTracks: false);

        Assert.Equal([Quaternion.Identity, Quaternion.Identity], pose.Rotations[..2]);
        NearRotation(QuarterZ, pose.Rotations[2]);
        NearRotation(QuarterZ, pose.Rotations[3]);
        Assert.Equal(Vector3.Zero, pose.Moves[1]);

        pose.ApplyLayers([new AnimationLayer(Constant(QuarterZ, new Vector3(4, 0, 0)), 0, Node: 2, Flags: AnimationLayerFlags.Moves)], keepRootTracks: false);
        Assert.Equal(new Vector3(4, 0, 0), pose.Moves[1]);
    }

    [Theory]
    [InlineData(AnimationLayerFlags.ModelSpace)]
    [InlineData(AnimationLayerFlags.YawCorrected)]
    public void Layers_InModelSpaceKeepTheLayersOrientationOverAPitchedParent(AnimationLayerFlags flags)
    {
        var pose = new SkeletonPose(Chain);
        var pitched = Sequence(Quaternion.Identity, TiltX, Quaternion.Identity, Quaternion.Identity);

        pose.ApplyLayers([new AnimationLayer(pitched, 0), new AnimationLayer(Constant(Quaternion.Identity, Vector3.Zero), 0, Node: 2, Flags: flags)], keepRootTracks: false);
        pose.UpdateMatrices();

        // The spine undoes the pelvis's tilt, so in model space it stands straight; the head
        // gets the layer's own rotation, as 0x2 and 0x8 are not set.
        NearRotation(Quaternion.Conjugate(TiltX), pose.Rotations[2]);
        Assert.Equal(Quaternion.Identity, pose.Rotations[3]);
        var turn = pose.Matrices[2] with { Translation = Vector3.Zero };
        Near(Matrix4x4.Identity, turn);
    }

    [Fact]
    public void Transform_BlendsTheNodeMatrices()
    {
        var cluster = new XmdCluster(0, [new Vector3(0, 0, 25), new Vector3(1, 0, 25)], [Vector3.UnitX, Vector3.UnitX], [Vector2.Zero, Vector2.Zero], [0, 1, 1])
        {
            BoneWeights = new XmdBoneWeights([0, 1], [1, 2], [2, 0, 2], [1, 0.5f, 0.5f]),
        };
        var pose = new SkeletonPose(Chain);
        pose.Rotations[2] = QuarterZ;
        pose.UpdateMatrices();
        var positions = new Vector3[2];
        var normals = new Vector3[2];

        Skinning.Transform(cluster, pose.Matrices, positions, normals);

        // Turned about the spine centre (0, 0, 20): (0, 0, 25) stays; (1, 0, 25) half follows to (0, −1, 25).
        Assert.True(Vector3.Distance(new Vector3(0, 0, 25), positions[0]) < 1e-5f);
        Assert.True(Vector3.Distance(new Vector3(0.5f, -0.5f, 25), positions[1]) < 1e-5f);
        Assert.True(Vector3.Distance(-Vector3.UnitY, normals[0]) < 1e-5f);
    }

    [Fact]
    public void ATrackBelowMinusOneIsNoTrack()
    {
        // ReviewV9 F9-8: every node's track at -2 made the count -1, and posing threw on a span of -1.
        var skeleton = new Skeleton([new SkeletonNode(Vector3.Zero, 0, 0, 0, -2, -1)], [], []);
        var pose = new SkeletonPose(skeleton);

        pose.ApplyLayers([new AnimationLayer(Constant(QuarterZ, Vector3.Zero), 0)], keepRootTracks: true);
        pose.Evaluate([], Matrix4x4.Identity);

        Assert.Equal(0, skeleton.RotationTracks);
    }

    [Fact]
    public void AttachMatrix_PutsTheGripOnTheAttachPoint()
    {
        var node = Matrix4x4.CreateRotationZ(0.3f) * Matrix4x4.CreateTranslation(10, 20, 30);
        var grip = new Vector3(0, 0, -2);
        var point = new Vector3(1, 2, 3);

        var matrix = Skinning.AttachMatrix(node, point, grip, 0.24f, 0.92f);

        Assert.True(Vector3.Distance(Vector3.Transform(point, node), Vector3.Transform(grip, matrix)) < 1e-4f);

        // A quarter turn about Z (z = 0.25) takes the item's +X to +Y before the node turns it.
        var turned = Skinning.AttachMatrix(Matrix4x4.Identity, Vector3.Zero, Vector3.Zero, 0, 0.25f);
        Assert.True(Vector3.Distance(Vector3.UnitY, Vector3.Transform(Vector3.UnitX, turned)) < 1e-6f);
    }

    private static AnimationSequence Constant(Quaternion rotation, Vector3 move) => Sequence(rotation, rotation, rotation, rotation, move);

    private static AnimationSequence Sequence(Quaternion q0, Quaternion q1, Quaternion q2, Quaternion q3, Vector3 move = default)
    {
        var bytes = Set(AnimationBuilder.Sequence(0, 0, 0, new TestKey(1, [q0, q1, q2, q3], [move, move])));
        using var file = DataFile.Read(new MemoryStream(bytes));
        return AnimationSet.Read(file).Sequences[0];
    }

    private static byte[] Node(Vector3 centre, int first, int count, int parent, int rotation, int move) =>
        [.. Int16(0x100), .. Single(centre.X, centre.Y, centre.Z), .. Int16(0, first, count, parent), .. Single(1, 1), .. Int16(rotation, move)];

    // Version 0x200: float positions and normals, no frame duration.
    private static byte[] VertexFrame(params Vector3[] positions) =>
    [
        .. Int32(0x200), .. Single(1, 0, 0, 0, 1, 1, 1), .. Int32(0), .. Single(0, 0, 0), .. Int32(positions.Length),
        .. positions.SelectMany(p => Single(p.X, p.Y, p.Z)), .. positions.SelectMany(_ => Single(0, 0, 1)),
    ];

    private static void NearRotation(Quaternion expected, Quaternion actual) =>
        Assert.True(1 - MathF.Abs(Quaternion.Dot(expected, actual)) < 1e-5f, $"{expected} != {actual}");

    private static void Near(Matrix4x4 expected, Matrix4x4 actual)
    {
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                Assert.True(MathF.Abs(expected[row, column] - actual[row, column]) < 1e-4f, $"[{row},{column}]: {expected} != {actual}");
            }
        }
    }
}
