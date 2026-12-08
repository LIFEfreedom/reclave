using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Tests;
using Reclave.Formats.Worlds;
using Reclave.Rendering;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Game.Client;
using Reclave.Game.Characters;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CharacterShadowTests
{
    [Fact]
    public void CaptureCoversTheOriginal64UnitProjectionInsteadOfShrinkingTheBody()
    {
        // MXR1007E360: cot(1°)*64; MSystem1002F6D0 и D3D81002D1C0 дают FOV1°.
        // Исходные x87-инструкции MXR1007E83F/1007E887 с control word0x27F.
        Assert.Equal(1164257515, BitConverter.SingleToInt32Bits(SceneRenderer.ShadowCaptureDistance));
        var width = 2 * SceneRenderer.ShadowCaptureDistance * MathF.Tan(MathF.PI / 360);
        Assert.InRange(width, 63.99f, 64.0f);
    }

    [Fact]
    public void PredictedCrouchShadowUsesThePredictedBodyBoxBeforeServerUpdate()
    {
        using var play = GamePlay.With([("MODEL", "shadowbox"), ("PHYS_HEIGHT", "32"), ("PHYS_HEIGHT_CROUCH", "16"), ("CAMERA_FADE_OFFSET", "0")],
            files => files.AddXmd("XMD:shadowbox", CombatTests.Model([], [Vector3.Zero])), lag: 4);
        CharacterClient.CameraSettings(play.Client).Mode = 3;
        play.Settle();
        play.Input.Press(ControlButtons.Crouch);
        for (var i = 0; i < 4 && (play.Client.Prediction.Core.Flags & CharacterFlags.Crouching) == 0; i++) { play.Frame(); }
        Assert.True(play.Client.Prediction.HasHead);
        Assert.NotEqual(ObjectFlags.None, play.Client.Prediction.Core.Flags & CharacterFlags.Crouching);
        var copy = play.Client[play.Client.PlayerObject]!;
        Assert.Equal(ObjectFlags.None, copy.Core.Flags & CharacterFlags.Crouching);
        var sink = new ShadowSink(); copy.Class.OnRender(copy, play.Client, sink);
        var shadow = Assert.IsType<CharacterShadow>(sink.Shadow);
        var matrix = play.Client.Prediction.WorldMatrix;
        var expected = play.Client.Physics.StateBounds(play.Client.Prediction.Core.Physics, matrix).Center - matrix.Translation;
        Assert.Equal(expected, shadow.Center - shadow.Placement.Translation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void WalkingPredictedShadowStaysUnderTheDrawnModel(int lag)
    {
        // A guest far behind the server walks: the prediction leaves the body in the physics at the
        // head, the copy stays where the server had it. The shadow's centre used to take the box from
        // the head and the origin from the copy, so it ran ahead of the model by the whole lead.
        // Lag 0 is the host's case: there is no lead, and the shadow stays under the model too.
        using var play = GamePlay.With([("MODEL", "shadowbox"), ("CAMERA_FADE_OFFSET", "0")],
            files => files.AddXmd("XMD:shadowbox", CombatTests.Model([], [Vector3.Zero])), lag: lag);
        CharacterClient.CameraSettings(play.Client).Mode = 3;
        play.Settle();
        play.Input.SetMove(Vector3.UnitX);
        for (var i = 0; i < 8; i++) { play.Frame(); }
        Assert.True(play.Client.Prediction.HasHead);
        var copy = play.Client[play.Client.PlayerObject]!;
        var lead = play.Client.Prediction.WorldMatrix.Translation - copy.WorldMatrix.Translation;
        Assert.True(lag == 0 || lead.X > 20, $"lead {lead}, head {play.Head}, copy {copy.WorldMatrix.Translation}");
        var sink = new ShadowSink(); copy.Class.OnRender(copy, play.Client, sink);
        var shadow = Assert.IsType<CharacterShadow>(sink.Shadow);
        Assert.Equal(sink.Origin, shadow.Placement.Translation);
        var matrix = play.Client.Prediction.WorldMatrix;
        var expected = play.Client.Physics.StateBounds(play.Client.Prediction.Core.Physics, matrix).Center - matrix.Translation;
        Assert.True(Vector3.Distance(expected, shadow.Center - sink.Origin!.Value) < 0.001f, $"centre {shadow.Center}, model {sink.Origin}, lead {lead}");
    }

    [Fact]
    public void SettledShadowMarkProjectsOnceUntilPlacementOrStrengthMoves()
    {
        // ReviewV4 #242 (#151 rest), ReviewV6 #287: the slot's projection cache - a
        // character standing still keeps its mark and the frame costs nothing; a move
        // or a fade projects it anew. An always-reproject mutant answers true and
        // rebuilds the ring on every call here.
        var model = TestBsp.RoomWorld().Models[0];
        var mark = new SceneRenderer.ShadowMark();
        var placement = Matrix4x4.CreateTranslation(0, 0, 20);
        Assert.True(mark.Update(model, placement, 0.5f, null));
        var records = mark.Marks.Count;
        Assert.True(records > 0);
        var projected = 0;
        var (silent, report) = FrameAllocationTests.Measure(() =>
        {
            if (mark.Update(model, placement, 0.5f, null)) { projected++; }
        });
        Assert.True(silent, report);
        Assert.Equal(0, projected);
        Assert.Equal(records, mark.Marks.Count);
        Assert.True(mark.Update(model, Matrix4x4.CreateTranslation(0, 0, 21), 0.5f, null));
        Assert.True(mark.Update(model, Matrix4x4.CreateTranslation(0, 0, 21), 0.6f, null));
        Assert.Equal(records, mark.Marks.Count);
    }

    [Fact]
    public void MovingShadowsProjectWithoutAllocating()
    {
        // ReviewV4 #242 (#151): a walking character's silhouette and every drop shadow
        // are projected anew each frame. The ring keeps the vertices and the clip lists
        // are lent, so once the ring has grown a projection allocates nothing - no
        // polygon array per clipped face, no leaf-test closure per projection.
        var model = TestBsp.RoomWorld().Models[0];
        var silhouette = new SceneRenderer.ShadowMark();
        var drops = new Wallmarks();
        void Frame(int i)
        {
            Assert.True(silhouette.Update(model, Matrix4x4.CreateTranslation(i * 0.25f, 0, 20), 0.5f, null));
            drops.Clear();
            for (var npc = 0; npc < 4; npc++)
            {
                drops.Add(model, new WallmarkRequest("S_DROPSHADOW", Matrix4x4.CreateTranslation((npc * 30) - 45, i * 0.25f, 1), 40, 40, 0, 0.5f), null);
            }
        }
        for (var i = 0; i < 10; i++) { Frame(i); }
        Assert.True(silhouette.Marks.Count > 0);
        Assert.True(drops.Count > 0);
        // Windows judged by majority (FrameAllocationTests.Measure): a single 100-frame sum failed
        // once in the full parallel suite. The walk repeats frames 10-109, the stretch it measured.
        var step = 0;
        var (silent, report) = FrameAllocationTests.Measure(() => Frame(10 + (step++ % 100)));
        Assert.True(silent, report);
    }
    private sealed class ShadowSink : IRenderSink
    {
        public CharacterShadow? Shadow;
        public Vector3? Origin;
        public void AddCharacterShadow(in CharacterShadow shadow) => Shadow = shadow;
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Origin ??= matrix.Translation;
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) => Origin ??= origin;
    }

    [Theory]
    [InlineData(0, true, false, 0, 0, 1)]
    [InlineData(0, false, true, 0, 0, 1)]
    [InlineData(1, true, false, 1400, 1, 0)]
    [InlineData(1, false, false, 0, 0, 1)]
    [InlineData(1, false, true, 900, 1, 0)]
    [InlineData(2, false, false, 900, 1, 0)]
    [InlineData(2, false, false, 950, 0.5f, 0.5f)]
    [InlineData(2, false, false, 1000, 0, 1)]
    [InlineData(2, false, false, 1300, 0, 1)]
    [InlineData(2, false, false, 1350, 0, 0.5f)]
    [InlineData(2, false, false, 1400, 0, 0)]
    public void OriginalModesAndFades(int mode, bool player, bool cutscene, float distance, float silhouette, float drop)
        => Assert.Equal((silhouette, drop), SceneRenderer.ShadowWeights(mode, player, cutscene, distance));

    [Fact]
    public void ShadowMapsAreEight128PixelSlots()
    {
        // MXR1007F2F0: восемь карт 128x128; больше слотов оригинал не держит.
        Assert.Equal(8, SceneRenderer.ShadowMapCount);
        Assert.Equal(128, SceneRenderer.ShadowMapSize);
    }

    [Fact]
    public void DefaultModeGivesNpcOnlyTheBlobDropShadow()
    {
        // XR_SHADOWDECALS=1 из GW1003EDA0: силуэт только игроку и кат-сцене, NPC — спад blob.
        Assert.Equal((0, 1), SceneRenderer.ShadowWeights(1, player: false, cutscene: false, distance: 0));
        Assert.Equal((1, 0), SceneRenderer.ShadowWeights(1, player: true, cutscene: false, distance: 1400));
    }

    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(1, 0, 0)]
    [InlineData(0.2f, -0.3f, 0.8f)]
    [InlineData(0, 0, 0)]
    public void ProjectionBasisIsFiniteOrthogonalAndUsesLight(float dx, float dy, float dz)
    {
        var matrix = SceneRenderer.ShadowPlacement(new Vector3(10, 20, 30), new Vector3(dx, dy, dz));
        var x = new Vector3(matrix.M11, matrix.M12, matrix.M13);
        var y = new Vector3(matrix.M21, matrix.M22, matrix.M23);
        var z = new Vector3(matrix.M31, matrix.M32, matrix.M33);
        Assert.Equal(new Vector3(10, 20, 30), matrix.Translation);
        Assert.InRange(x.Length(), 0.99999f, 1.00001f);
        Assert.InRange(y.Length(), 0.99999f, 1.00001f);
        Assert.InRange(z.Length(), 0.99999f, 1.00001f);
        Assert.InRange(Math.Abs(Vector3.Dot(x, y)), 0, 0.00001f);
        Assert.InRange(Math.Abs(Vector3.Dot(x, z)), 0, 0.00001f);
        Assert.True(Vector3.Distance(Vector3.Cross(x, y), z) < 0.00001f);
    }

    [Theory]
    [InlineData(-32, -127)]
    [InlineData(0, 0)]
    [InlineData(16, 63)]
    [InlineData(30, 119)]
    [InlineData(0.5f, 0)]
    [InlineData(0.6f, 3)]
    public void LightDirectionUsesSignedFixedPointInterpolation(float position, int expected)
    {
        using var stream = new MemoryStream(LightTree());
        using var file = DataFile.Read(stream);
        var tree = BspLightOctree.Read(file, file.Find("BSPMODEL")!)!;
        var direction = tree.Direction(new Vector3(position, 0, 0));
        Assert.Equal(expected * 0.0078740157f, direction.X);
        Assert.Equal(0, direction.Y); Assert.Equal(1, direction.Z);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void MalformedLightTreeIsRejected(int corruption)
    {
        using var stream = new MemoryStream(LightTree(corruption));
        using var file = DataFile.Read(stream);
        Assert.Throws<InvalidDataException>(() => BspLightOctree.Read(file, file.Find("BSPMODEL")!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothOriginalTreeInfoVersionsUseTheSameOrigin(bool legacy)
    {
        using var stream = new MemoryStream(LightTree(legacy: legacy));
        using var file = DataFile.Read(stream);
        var tree = BspLightOctree.Read(file, file.Find("BSPMODEL")!)!;
        Assert.Equal(Vector3.UnitZ, tree.Direction(Vector3.Zero));
    }

    private static byte[] LightTree(int corruption = -1, bool legacy = false)
    {
        var info = new byte[legacy ? 16 : 20]; BinaryPrimitives.WriteInt32LittleEndian(info, 64);
        var nodes = new byte[27]; BinaryPrimitives.WriteUInt16LittleEndian(nodes.AsSpan(1), (ushort)(corruption == 0 ? 65535 : 1));
        var points = new byte[64];
        for (var i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(nodes.AsSpan((i + 1) * 3 + 1), (ushort)(corruption == 1 ? 8 : i));
            points[i * 8 + 4] = unchecked((byte)(sbyte)((i & 1) == 0 ? -127 : 127));
            points[i * 8 + 6] = 127;
        }
        return DataFileBuilder.Build(true, TestNode.Dir("BSPMODEL", 0, TestNode.Dir("LIGHTOCTTREE", 0,
            TestNode.Leaf("TREEINFO", info, corruption == 2 ? 0x999 : legacy ? 0x100 : 0x101),
            TestNode.Leaf("NODES", nodes, 9, 0x100), TestNode.Leaf("POINTS", points, 8, 0x100))));
    }
}
