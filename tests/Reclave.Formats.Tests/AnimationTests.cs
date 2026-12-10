using System.Numerics;
using Reclave.Formats.Animations;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Registry;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class AnimationTests
{
    // The engine's quarter turn about Z takes +X to −Y (row vectors, Rz = [[c,−s,0],[s,c,0],[0,0,1]]).
    private static readonly Quaternion QuarterZ = new(0, 0, MathF.Sqrt(0.5f), MathF.Sqrt(0.5f));

    [Fact]
    public void Read_RejectsASizeNearIntMaxValue()
    {
        var image = DataFileBuilder.Build(true, TestNode.Leaf("COMPRESSEDANIMATIONSET", BitConverter.GetBytes(int.MaxValue - 2), userData0: 1));
        using var file = DataFile.Read(new MemoryStream(image));

        Assert.Throws<InvalidDataException>(() => AnimationSet.Read(file));
    }

    [Fact]
    public void Read_ParsesKeysEventsAndMoves()
    {
        var set = Read(AnimationBuilder.Sequence(
            0x100,
            0,
            0,
            new TestKey(0.5f, [Quaternion.Identity, QuarterZ], [Vector3.Zero, new Vector3(1, 2, 3)], "hold", Type: 3, Sound: 31),
            new TestKey(0.25f, [QuarterZ, Quaternion.Identity], [Vector3.Zero, Vector3.Zero])));

        var sequence = Assert.Single(set.Sequences);
        Assert.Equal(0x101, sequence.Version);
        Assert.Equal(SequenceFlags.ScaledTime, sequence.Flags);
        Assert.Equal(2, sequence.RotationTracks);
        Assert.Equal(2, sequence.MoveTracks);
        Assert.Equal(0.75f, sequence.Duration);
        var key = sequence.Keys[0];
        Assert.Equal(1, key.RotationFormat);
        Assert.Equal("hold", key.Label);
        Assert.Equal(new AnimationEvent(0, 3, 0, 0, 31), key.Event);
        Assert.Equal(new Vector3(1, 2, 3), key.Moves[1]);
        Near(QuarterZ, key.Rotations[1]);
    }

    [Theory]
    [InlineData(0x102, 0x00000000u, 0f, 0f, 0f)]
    [InlineData(0x102, 256u << 20, 0f, 0f, 0.125f)]
    [InlineData(0x30103, 512u << 21, 0f, 0f, 0.25f)]
    [InlineData(0x30103, (256u << 10) | 128u, 0.125f, 0.125f, 0f)]
    public void Read_UnpacksAnglesOfPackedWords(int keyVersion, uint word, float x, float y, float z)
    {
        var set = Read(AnimationBuilder.SequenceWithPackedKey(keyVersion, BitConverter.GetBytes(word), 1, 1));

        Near(EngineRotation.FromAngles(x, y, z), set.Sequences[0].Keys[0].Rotations[0]);
    }

    [Fact]
    public void Read_UnpacksShortAngles()
    {
        var set = Read(AnimationBuilder.SequenceWithPackedKey(0x40103, AnimationBuilder.Int16(0, 0, 16384), 1, 1));

        Assert.Equal(4, set.Sequences[0].Keys[0].RotationFormat);
        Near(QuarterZ, set.Sequences[0].Keys[0].Rotations[0]);
    }

    [Fact]
    public void Initialize_SetsLoopTimesAndDropsAnEmptyLoop()
    {
        TestKey Key(float duration) => new(duration, [Quaternion.Identity], [Vector3.Zero]);
        var set = Read(
            AnimationBuilder.Sequence(1, 1, 3, Key(1), Key(2), Key(3), Key(4)),
            AnimationBuilder.Sequence(1, 2, 2, Key(1), Key(1)),
            AnimationBuilder.Sequence(1, -4, 9, Key(1), Key(1)));

        var loop = set.Sequences[0];
        Assert.True(loop.Loops);
        Assert.Equal((1, 3), (loop.LoopStart, loop.LoopEnd));
        Assert.Equal((1f, 6f, 10f), (loop.LoopStartTime, loop.LoopEndTime, loop.Duration));
        Assert.False(set.Sequences[1].Loops);
        Assert.Equal((0, 1), (set.Sequences[2].LoopStart, set.Sequences[2].LoopEnd));
    }

    [Fact]
    public void FindFrame_WrapsInsideTheLoopAndHoldsTheLastKeyWithout()
    {
        TestKey Key(float duration) => new(duration, [Quaternion.Identity], [Vector3.Zero]);
        var set = Read(
            AnimationBuilder.Sequence(1, 1, 3, Key(1), Key(2), Key(3), Key(4)),
            AnimationBuilder.Sequence(0, 0, 0, Key(1), Key(2)));
        var loop = set.Sequences[0];
        var once = set.Sequences[1];

        Assert.Equal((0, 0.5f), loop.FindFrame(0.5f));
        Assert.Equal((2, 0.5f), loop.FindFrame(3.5f));
        Assert.Equal((1, 0.5f), loop.FindFrame(6.5f)); // 6.5 wraps to 1.5: key 1, the loop start
        Assert.Equal((1, 1.5f), once.FindFrame(2.5f));
        Assert.Equal((1, 0f), once.FindFrame(3f));
        Assert.True(loop.IsRunning(100));
        Assert.False(once.IsRunning(3));
    }

    [Fact]
    public void Evaluate_PassesThroughTheKeysAndEasesBetweenThem()
    {
        var set = Read(AnimationBuilder.Sequence(
            0,
            0,
            0,
            new TestKey(1, [Quaternion.Identity], [Vector3.Zero, Vector3.Zero]),
            new TestKey(1, [QuarterZ], [Vector3.Zero, new Vector3(10, 0, 0)])));
        var sequence = set.Sequences[0];
        var rotations = new Quaternion[3];
        var moves = new Vector3[2];

        sequence.Evaluate(0, rotations, moves);
        Near(Quaternion.Identity, rotations[0]);
        Assert.Equal(Quaternion.Identity, rotations[2]);

        sequence.Evaluate(1, rotations, moves);
        Near(QuarterZ, rotations[0]);
        Assert.True(Vector3.Distance(new Vector3(10, 0, 0), moves[1]) < 1e-5f);

        // Between two keys the tangents cancel: a smoothstep, halfway at t = 1/2.
        sequence.Evaluate(0.5f, rotations, moves);
        Near(Quaternion.Normalize(Quaternion.Identity + QuarterZ), rotations[0]);
        Assert.True(Vector3.Distance(new Vector3(5, 0, 0), moves[1]) < 1e-5f);
        sequence.Evaluate(0.25f, rotations, moves);
        Assert.True(Vector3.Distance(new Vector3(1.5625f, 0, 0), moves[1]) < 1e-5f);
    }

    [Fact]
    public void FindEvent_FindsTheNextKeyWithAnEventAndMovesTheCursor()
    {
        var set = Read(AnimationBuilder.Sequence(
            0,
            0,
            0,
            new TestKey(1, [Quaternion.Identity], []),
            new TestKey(1, [Quaternion.Identity], [], Sound: 31),
            new TestKey(1, [Quaternion.Identity], [], Type: 1)));
        var sequence = set.Sequences[0];
        var cursor = 0.5f;

        Assert.Equal(1, sequence.FindEvent(ref cursor, 2, 0x20));
        Assert.Equal(2f, cursor);
        Assert.Null(sequence.FindEvent(ref cursor, 2, 0x20));
    }

    [Fact]
    public void EngineRotation_MatchesTheEngineConventions()
    {
        var q = Quaternion.Normalize(new Quaternion(0.3f, -0.2f, 0.5f, 0.8f));
        var r = Quaternion.Normalize(new Quaternion(-0.1f, 0.7f, 0.2f, 0.6f));

        // The engine's matrix rotates row vectors by the conjugate of MonoGame's/System.Numerics'.
        Near(Matrix4x4.CreateFromQuaternion(Quaternion.Conjugate(q)), EngineRotation.ToMatrix(q));
        Near(EngineRotation.ToMatrix(q) * EngineRotation.ToMatrix(r), EngineRotation.ToMatrix(EngineRotation.Multiply(q, r)));
        Near(q, EngineRotation.FromMatrix(EngineRotation.ToMatrix(q)));

        // Rx·Ry·Rz with the engine's signs: Rz by a quarter turn takes +X to −Y.
        Assert.True(Vector3.Distance(-Vector3.UnitY, Vector3.Transform(Vector3.UnitX, EngineRotation.ToMatrix(EngineRotation.FromAngles(0, 0, 0.25f)))) < 1e-6f);
        var angles = EngineRotation.FromAngles(0.1f, 0.2f, 0.3f);
        var expected = Matrix4x4.CreateRotationX(-0.2f * MathF.PI) * Matrix4x4.CreateRotationY(-0.4f * MathF.PI) * Matrix4x4.CreateRotationZ(-0.6f * MathF.PI);
        Near(expected, EngineRotation.ToMatrix(angles));

        // A negative dot product gives the negation of the hemisphere-corrected blend.
        var blend = EngineRotation.NLerp(q, Quaternion.Negate(r), 0.5f);
        Assert.True(Quaternion.Dot(blend, Quaternion.Normalize(q + r)) < -0.99999f, $"{blend}");
    }

    [Theory]
    [InlineData(1f, 0f, 0f)]
    [InlineData(1f, 1f, 0.125f)]
    [InlineData(0f, 1f, 0.25f)]
    [InlineData(-1f, 0.5f, 0.42620978f)]
    [InlineData(-1f, -0.5f, 0.57379022f)]
    [InlineData(0.2f, -1f, 0.78142077f)]
    [InlineData(1f, -0.1f, -0.01586275f)]
    [InlineData(0f, 0f, 0f)] // ReviewV11 W11-1: the original divides 0 by 0 here.
    public void AngleTurns_IsAtan2InTurns(float x, float y, float turns) =>
        Assert.Equal(turns, EngineRotation.AngleTurns(x, y), 4);

    [Fact]
    public void Merge_LaysAListOverItsBase()
    {
        var derived = RegistryText.Parse("*ANIMLIST Base\n{\n*Stand Mine:5\n*Walk \"\"\n*-\n*Swim Mine:300\n}\n").Children[0];
        var baseList = RegistryText.Parse("*ANIMLIST\n{\n*Stand Main\\Default:0\n*-\n*Walk Main\\Default:4\n*Run Main\\Default\n}\n").Children[0];

        var list = AnimationList.Merge("Derived", ["Derived", "Base"], [derived, baseList]);

        Assert.Equal(["Stand", "-", "Walk", "Run", "Swim"], list.Entries.Select(entry => entry.Name));
        Assert.Equal(new AnimationListEntry("Stand", "Mine", 5), list.Entries[0]);
        Assert.True(list.Entries[1].IsEmpty);
        Assert.Equal(new AnimationListEntry("Walk", "Main\\Default", 4), list.Entries[2]);
        Assert.Equal(new AnimationListEntry("Run", "Main\\Default", 0), list.Entries[3]);
        Assert.Equal(300 & 0xFF, list.Entries[4].Sequence);
        Assert.Null(list.Find(1));
        Assert.Null(list.Find(99));
    }

    [Fact]
    public void Load_FollowsBasesWithoutCaseAndStopsAtACycle()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "Anim_Knight.xrg"), "*ANIMLIST anim_default\n{\n\t*Stand\tKnight:1\n}\n");
            File.WriteAllText(Path.Combine(directory.FullName, "Anim_Default.XRG"), "*ANIMLIST\n{\n\t*Stand\tMain\\Default:0\n\t*Run\tMain\\Default:2\n}\n");
            File.WriteAllText(Path.Combine(directory.FullName, "Anim_Golem.xrg"), "*ANIMLIST Anim_Golem\n{\n\t*Stand\tGolem:0\n}\n");

            var knight = AnimationList.Load(directory.FullName, "anim_knight");
            var golem = AnimationList.Load(directory.FullName, "Anim_Golem");

            Assert.Equal(["anim_knight", "anim_default"], knight.Chain);
            Assert.Equal([new AnimationListEntry("Stand", "Knight", 1), new AnimationListEntry("Run", "Main\\Default", 2)], knight.Entries);
            Assert.Equal(new AnimationListEntry("Stand", "Golem", 0), Assert.Single(golem.Entries));
            Assert.Throws<FileNotFoundException>(() => AnimationList.Load(directory.FullName, "Anim_None"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Read_SharesOneUnpackBudgetAcrossSequences()
    {
        // ReviewV6 #288 (#259 rest) + ReviewV7 F7-2: the first sequence is a valid
        // set of keys packed literally, the second a block that fits a fresh budget
        // (16x the entry) but not what the first one left of the shared one - the
        // old test's single sequence already broke the budget alone, so sharing
        // itself went unproven (the no-ref and fresh-copy mutants survived).
        var sequence = ValidSequenceBytes(60);
        var first = ModelTests.PackedBlock(output: sequence.Length, flags: new byte[(sequence.Length + 7) / 8],
            low: [0], high: [0], lengths: [0], literals: sequence);
        var flags = new byte[17];
        flags[0] = 0xFE;
        for (var i = 1; i < 16; i++) { flags[i] = 0xFF; }
        flags[16] = 0x7F;
        var second = ModelTests.PackedBlock(output: 17_000, flags: flags,
            low: new byte[100], high: new byte[100], lengths: [.. Enumerable.Repeat((byte)0xFF, 140)], literals: [(byte)'A']);
        var data = new List<byte>();
        foreach (var block in new[] { first, second })
        {
            data.AddRange(BitConverter.GetBytes(block.Length));
            data.AddRange(block);
        }
        var budget = 16L * data.Count;
        Assert.True(sequence.Length < budget && 17_000 <= budget && 17_000 > budget - sequence.Length,
            $"setup: budget {budget}, first {sequence.Length}");
        var image = DataFileBuilder.Build(true, TestNode.Leaf("COMPRESSEDANIMATIONSET", [.. data], userData0: 2));
        using var file = DataFile.Read(new MemoryStream(image));

        var error = Assert.Throws<InvalidDataException>(() => AnimationSet.Read(file));
        Assert.Contains("file budget", error.Message);
    }

    // A valid sequence of `keys` empty keys (36 bytes each), packed literally above.
    private static byte[] ValidSequenceBytes(int keys)
    {
        var bytes = new List<byte>();
        bytes.AddRange(BitConverter.GetBytes((ushort)0x100));
        bytes.AddRange(new byte[6]);
        bytes.AddRange(BitConverter.GetBytes(keys));
        for (var i = 0; i < keys; i++)
        {
            bytes.AddRange(BitConverter.GetBytes(0x100));
            bytes.AddRange(BitConverter.GetBytes(0x100));
            bytes.AddRange(new byte[28]);
        }
        return [.. bytes];
    }

    private static AnimationSet Read(params byte[][] sequences)
    {
        using var file = DataFile.Read(new MemoryStream(AnimationBuilder.Set(sequences)));
        return AnimationSet.Read(file);
    }

    private static void Near(Quaternion expected, Quaternion actual)
    {
        // q and −q are the same rotation; the reader keeps w ≥ 0, the blends may not.
        Assert.True(1 - MathF.Abs(Quaternion.Dot(expected, actual)) < 1e-5f, $"{expected} != {actual}");
    }

    private static void Near(Matrix4x4 expected, Matrix4x4 actual)
    {
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                Assert.True(MathF.Abs(expected[row, column] - actual[row, column]) < 1e-5f, $"[{row},{column}]: {expected} != {actual}");
            }
        }
    }
}
