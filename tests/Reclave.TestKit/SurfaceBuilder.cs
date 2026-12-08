using System.Buffers.Binary;
using System.Text;
using Reclave.Formats.Surfaces;

namespace Reclave.Formats.Tests;

/// <summary>A layer to serialize: texture, flags, raster mode, colour and operations (name, parameters).</summary>
internal sealed record TestLayer(string Texture, LayerFlags Flags = LayerFlags.Lighting, RasterMode RasterMode = RasterMode.Replace, uint Color = 0xFFFFFFFF, params (string Name, float[] Parameters)[] Operations);

/// <summary>Writes surface records the way the game files store them (surface 0x202, keyframe 0x103, layer 0x103).</summary>
internal static class SurfaceBuilder
{
    /// <summary>A surface; <paramref name="user0"/> is USER0 of every keyframe (1 marks a ladder).</summary>
    public static byte[] Surface(string name, SurfaceFlags flags, TestLayer[][] keyFrames, IReadOnlyDictionary<string, string>? keys = null, byte[]? next = null, uint user0 = 0)
    {
        if (keys is not null)
        {
            flags |= SurfaceFlags.Keys;
        }

        if (next is not null)
        {
            flags |= SurfaceFlags.Chain;
        }

        var bytes = new List<byte>();
        bytes.AddRange(UInt16(0x202));
        bytes.AddRange(UInt32((uint)flags));
        bytes.AddRange(String(name));
        bytes.AddRange(String(""));
        bytes.AddRange(UInt32(0));
        bytes.AddRange(UInt32(0));
        bytes.AddRange(Single(0));
        bytes.AddRange(UInt16(0));
        bytes.AddRange(UInt16(0));
        bytes.AddRange(UInt32(0));
        bytes.AddRange(Single(30));
        bytes.AddRange(UInt32(1));

        // One sequence of the given keyframes, repeating all of them.
        bytes.AddRange(UInt16(0x100));
        bytes.AddRange(UInt32(0));
        bytes.AddRange(UInt32((uint)keyFrames.Length - 1));
        bytes.AddRange(Single(0));
        bytes.AddRange(Single(0));
        bytes.AddRange(UInt32((uint)keyFrames.Length));
        foreach (var layers in keyFrames)
        {
            bytes.AddRange(KeyFrame(layers, user0));
        }

        if (keys is not null)
        {
            bytes.AddRange(UInt32((uint)keys.Count));
            foreach (var (key, value) in keys)
            {
                bytes.AddRange(KeyString(key));
                bytes.AddRange(KeyString(value));
            }
        }

        if (next is not null)
        {
            bytes.AddRange(next);
        }

        return [.. bytes];
    }

    private static byte[] KeyFrame(TestLayer[] layers, uint user0)
    {
        var bytes = new List<byte>();
        bytes.AddRange(UInt16(0x103));
        bytes.AddRange(Single(1));
        bytes.AddRange(Single(0));
        bytes.AddRange(Single(0.1f));
        bytes.AddRange(String(""));
        bytes.AddRange(Single(1));
        bytes.AddRange(Single(0));
        bytes.AddRange(UInt32(0));
        bytes.AddRange(UInt32(user0));
        bytes.AddRange(new byte[28]);

        // CXR_MediumDesc 0x103: csg priority, flags, then 23 more dwords.
        bytes.AddRange(UInt32(0x103));
        bytes.AddRange(new byte[4 + 4 + 92]);
        bytes.AddRange(UInt32((uint)layers.Length));
        foreach (var layer in layers)
        {
            bytes.AddRange(UInt32(0x103));
            bytes.AddRange(UInt32((uint)layer.Flags));
            bytes.Add((byte)LayerMapping.TexCoord);
            bytes.Add((byte)layer.RasterMode);
            bytes.AddRange(UInt32(layer.Color));
            bytes.AddRange(new byte[] { 0, 0, (byte)TextureEnvironment.Mul, (byte)CompareFunction.LessEqual, (byte)CompareFunction.GreaterEqual, 128 });
            bytes.AddRange(UInt16((ushort)layer.Operations.Length));
            foreach (var (name, parameters) in layer.Operations)
            {
                var head = new byte[20];
                Encoding.ASCII.GetBytes(name).CopyTo(head, 4);
                bytes.AddRange(head);
                bytes.AddRange(UInt32((uint)parameters.Length));
                foreach (var parameter in parameters)
                {
                    bytes.AddRange(Single(parameter));
                }
            }

            bytes.AddRange(String(layer.Texture));
        }

        return [.. bytes];
    }

    /// <summary>CStr: int32 length, then the characters padded with zeros to 4.</summary>
    public static byte[] String(string text)
    {
        var chars = Encoding.ASCII.GetBytes(text);
        var padded = new byte[(chars.Length + 3) & ~3];
        chars.CopyTo(padded, 0);
        return [.. UInt32((uint)chars.Length), .. padded];
    }

    private static byte[] KeyString(string text) => [.. UInt32((uint)text.Length), .. Encoding.ASCII.GetBytes(text), 0];

    private static byte[] UInt16(ushort value) => BitConverter.GetBytes(value);

    private static byte[] UInt32(uint value) => BitConverter.GetBytes(value);

    private static byte[] Single(float value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(bytes, value);
        return bytes;
    }
}
