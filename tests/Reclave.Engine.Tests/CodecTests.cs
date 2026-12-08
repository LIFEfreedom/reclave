using System.Numerics;
using Reclave.Engine;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

public enum TestMode : byte
{
    Idle,
    Walk,
    Run,
}

/// <summary>A class state of the tests: every kind of field the generated codec handles.</summary>
[Replicated]
public partial record struct CounterState
{
    public int Counter;
    public float Phase;
    public TestMode Mode;
    public bool Flag;
    public Vector3 Offset;
    public double Precise;
    public ulong Wide;
    public sbyte Small;
}

/// <summary>A 65-field state exercises the second delta mask at its first bit.</summary>
[Replicated]
public partial record struct State65
{
    public int F000, F001, F002, F003, F004, F005, F006, F007, F008, F009, F010, F011, F012, F013, F014, F015, F016, F017, F018, F019, F020, F021, F022, F023, F024, F025, F026, F027, F028, F029, F030, F031, F032, F033, F034, F035, F036, F037, F038, F039, F040, F041, F042, F043, F044, F045, F046, F047, F048, F049, F050, F051, F052, F053, F054, F055, F056, F057, F058, F059, F060, F061, F062, F063;
    public int F064;
}

/// <summary>A 128-field state exercises the last supported delta bit.</summary>
[Replicated]
public partial record struct State128
{
    public int F000, F001, F002, F003, F004, F005, F006, F007, F008, F009, F010, F011, F012, F013, F014, F015, F016, F017, F018, F019, F020, F021, F022, F023, F024, F025, F026, F027, F028, F029, F030, F031, F032, F033, F034, F035, F036, F037, F038, F039, F040, F041, F042, F043, F044, F045, F046, F047, F048, F049, F050, F051, F052, F053, F054, F055, F056, F057, F058, F059, F060, F061, F062, F063;
    public int F064, F065, F066, F067, F068, F069, F070, F071, F072, F073, F074, F075, F076, F077, F078, F079, F080, F081, F082, F083, F084, F085, F086, F087, F088, F089, F090, F091, F092, F093, F094, F095, F096, F097, F098, F099, F100, F101, F102, F103, F104, F105, F106, F107, F108, F109, F110, F111, F112, F113, F114, F115, F116, F117, F118, F119, F120, F121, F122, F123, F124, F125, F126, F127;
}

public class CodecTests
{
    [Fact]
    public void WriterAndReaderAgreeOnEveryType()
    {
        var writer = new NetWriter(4);
        writer.WriteByte(200);
        writer.WriteSByte(-5);
        writer.WriteBoolean(true);
        writer.WriteInt16(-12345);
        writer.WriteUInt16(54321);
        writer.WriteInt32(int.MinValue);
        writer.WriteUInt32(uint.MaxValue);
        writer.WriteInt64(long.MinValue + 1);
        writer.WriteUInt64(ulong.MaxValue - 1);
        writer.WriteSingle(-0.0f);
        writer.WriteDouble(Math.PI);
        writer.WriteVector3(new Vector3(1, -2, 3.5f));
        writer.WriteQuaternion(new Quaternion(0.1f, 0.2f, 0.3f, 0.9f));
        writer.WriteVarUInt64(ulong.MaxValue);
        writer.WriteVarUInt32(300);
        writer.WriteVarInt32(-70000);
        writer.WriteString("Ярость Enclave");

        var reader = new NetReader(writer.Written);
        Assert.Equal(200, reader.ReadByte());
        Assert.Equal(-5, reader.ReadSByte());
        Assert.True(reader.ReadBoolean());
        Assert.Equal(-12345, reader.ReadInt16());
        Assert.Equal(54321, reader.ReadUInt16());
        Assert.Equal(int.MinValue, reader.ReadInt32());
        Assert.Equal(uint.MaxValue, reader.ReadUInt32());
        Assert.Equal(long.MinValue + 1, reader.ReadInt64());
        Assert.Equal(ulong.MaxValue - 1, reader.ReadUInt64());
        Assert.True(float.IsNegative(reader.ReadSingle()));
        Assert.Equal(Math.PI, reader.ReadDouble());
        Assert.Equal(new Vector3(1, -2, 3.5f), reader.ReadVector3());
        Assert.Equal(new Quaternion(0.1f, 0.2f, 0.3f, 0.9f), reader.ReadQuaternion());
        Assert.Equal(ulong.MaxValue, reader.ReadVarUInt64());
        Assert.Equal(300u, reader.ReadVarUInt32());
        Assert.Equal(-70000, reader.ReadVarInt32());
        Assert.Equal("Ярость Enclave", reader.ReadString());
        Assert.True(reader.End);
    }

    [Fact]
    public void ReadingPastTheEndIsAProtocolError()
    {
        var writer = new NetWriter(4);
        writer.WriteInt16(1);
        var data = writer.Written.ToArray();
        Assert.Throws<ProtocolException>(() => new NetReader(data).ReadInt32());
        Assert.Throws<ProtocolException>(() =>
        {
            var reader = new NetReader([5, (byte)'a']);
            return reader.ReadString();
        });
    }

    [Fact]
    public void EqualCoresWriteNothing()
    {
        var core = SampleCore(7);
        var writer = new NetWriter(16);
        Assert.False(ObjectCore.WriteDelta(ref writer, in core, in core));
        Assert.Equal(0, writer.Length);
    }

    [Fact]
    public void CoreDeltasRebuildTheCore()
    {
        var random = new Random(12);
        var client = default(ObjectCore);
        var server = default(ObjectCore);
        for (var step = 0; step < 500; step++)
        {
            Mutate(ref server, random);
            var writer = new NetWriter(16);
            if (ObjectCore.WriteDelta(ref writer, in server, in client))
            {
                var reader = new NetReader(writer.Written);
                ObjectCore.ReadDelta(ref reader, ref client);
                Assert.True(reader.End);
            }

            Assert.Equal(server, client);
        }
    }

    [Fact]
    public void FloatsCompareByBits()
    {
        var a = default(ObjectCore);
        var b = a with { AnimationTick = -0.0f };
        var writer = new NetWriter(16);
        Assert.True(ObjectCore.WriteDelta(ref writer, in b, in a));

        var nan = a with { Position = new Vector3(float.NaN, 0, 0) };
        writer = new NetWriter(16);
        Assert.False(ObjectCore.WriteDelta(ref writer, in nan, in nan));
    }

    [Fact]
    public void OnlyChangedFieldsGo()
    {
        var baseline = SampleCore(1);
        var current = baseline with { Model1 = 42 };
        var writer = new NetWriter(16);
        Assert.True(ObjectCore.WriteDelta(ref writer, in current, in baseline));
        Assert.Equal(2 + 2, writer.Length); // the mask 0x200 as a varint, then the ushort
    }

    [Fact]
    public void ClassStatesOfEveryFieldKindRoundTrip()
    {
        var random = new Random(5);
        var client = default(CounterState);
        for (var step = 0; step < 300; step++)
        {
            var server = new CounterState
            {
                Counter = random.Next(3) == 0 ? random.Next() : client.Counter,
                Phase = random.Next(3) == 0 ? random.NextSingle() : client.Phase,
                Mode = (TestMode)random.Next(3),
                Flag = random.Next(2) == 0,
                Offset = random.Next(4) == 0 ? new Vector3(random.NextSingle(), 2, 3) : client.Offset,
                Precise = random.NextDouble(),
                Wide = (ulong)random.NextInt64(),
                Small = (sbyte)random.Next(-128, 128),
            };
            var writer = new NetWriter(8);
            if (CounterState.WriteDelta(ref writer, in server, in client))
            {
                var reader = new NetReader(writer.Written);
                CounterState.ReadDelta(ref reader, ref client);
                Assert.True(reader.End);
            }

            Assert.Equal(server, client);
        }
    }

    [Fact]
    public void AnUnknownMaskBitIsAProtocolError()
    {
        var writer = new NetWriter(8);
        writer.WriteVarUInt64(1UL << 40);
        var data = writer.Written.ToArray();
        Assert.Throws<ProtocolException>(() =>
        {
            var reader = new NetReader(data);
            var target = default(ObjectCore);
            ObjectCore.ReadDelta(ref reader, ref target);
        });
    }

    [Fact]
    public void StatesOfSixtyFiveAndOneHundredTwentyEightFieldsUseTwoMasks()
    {
        var baseline65 = default(State65);
        var current65 = baseline65;
        current65.F064 = 65;
        var writer = new NetWriter(8);
        Assert.True(State65.WriteDelta(ref writer, in current65, in baseline65));
        var masks65 = new NetReader(writer.Written);
        Assert.Equal(0UL, masks65.ReadVarUInt64());
        Assert.Equal(1UL, masks65.ReadVarUInt64());

        var target65 = baseline65;
        var reader65 = new NetReader(writer.Written);
        State65.ReadDelta(ref reader65, ref target65);
        Assert.Equal(65, target65.F064);
        Assert.True(reader65.End);

        var baseline128 = default(State128);
        var current128 = baseline128;
        current128.F127 = 128;
        writer.Clear();
        Assert.True(State128.WriteDelta(ref writer, in current128, in baseline128));
        var masks128 = new NetReader(writer.Written);
        Assert.Equal(0UL, masks128.ReadVarUInt64());
        Assert.Equal(1UL << 63, masks128.ReadVarUInt64());

        var target128 = baseline128;
        var reader128 = new NetReader(writer.Written);
        State128.ReadDelta(ref reader128, ref target128);
        Assert.Equal(128, target128.F127);
        Assert.True(reader128.End);

        writer.Clear();
        Assert.False(State128.WriteDelta(ref writer, in current128, in current128));
        Assert.Equal(0, writer.Length);
    }

    [Fact]
    public void LocalMatrixSurvivesTheCore()
    {
        var matrix = Matrix4x4.CreateRotationX(0.3f) * Matrix4x4.CreateRotationZ(-1.2f) * Matrix4x4.CreateTranslation(10, -20, 30);
        var core = default(ObjectCore);
        core.SetLocalMatrix(matrix);
        var back = core.LocalMatrix;
        for (var i = 0; i < 16; i++)
        {
            Assert.Equal(matrix[i / 4, i % 4], back[i / 4, i % 4], 5);
        }

        Assert.Equal(Matrix4x4.Identity, default(ObjectCore).LocalMatrix);
    }

    internal static ObjectCore SampleCore(int seed)
    {
        var core = default(ObjectCore);
        Mutate(ref core, new Random(seed));
        return core;
    }

    private static void Mutate(ref ObjectCore core, Random random)
    {
        switch (random.Next(8))
        {
            case 0:
                core.Position += new Vector3(random.NextSingle(), random.NextSingle(), -random.NextSingle());
                break;
            case 1:
                core.Rotation = Quaternion.Normalize(new Quaternion(random.NextSingle(), random.NextSingle(), random.NextSingle(), 1));
                break;
            case 2:
                core.SetModel(random.Next(3), random.Next(1000));
                break;
            case 3:
                core.SetData(random.Next(8), random.Next());
                break;
            case 4:
                core.Flags ^= (ObjectFlags)(1u << random.Next(16));
                break;
            case 5:
                core.Anim0 = (short)random.Next(short.MinValue, short.MaxValue);
                core.AnimationTick = random.Next(10000);
                break;
            case 6:
                core.SetSound(random.Next(2), random.Next(100));
                core.Parent = (ushort)random.Next(2048);
                break;
            default:
                break; // no change at all
        }
    }
}
