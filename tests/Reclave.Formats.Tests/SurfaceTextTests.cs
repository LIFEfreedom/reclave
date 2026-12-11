using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class SurfaceTextTests
{
    private const string Clouds = """
        {
            "XR_PARSE" "0"
            "classname" "surfaces"
            "ogr_name" "Sky_test"
            {
                "CLASSNAME" "SURFACE"
                "NAME" "sky_test_clouds"
                "FLAGS" "nocull"
                "REPEAT" "0,2"
                "DURATION" "17;0.05;0.05"
                {
                    "CLASSNAME" "TLAYER"
                    "FLAGS" "nozwrite+invisible;nozwrite"
                    "TEXTURE" "sky_thunder03"
                    "RASTERMODE" "add"
                    "COLOR" "0xff000000;0xff505050"
                    "SCALE" "33,33"
                    "OFFSET" "-12,-12"
                    "OPERATOR00" "scroll u+v, 0.00025,0.00025"
                    "ZFUNC" "always"
                }
            }
        }
        """;

    // A surface of `layers` TLAYER blocks whose OPERATOR00 and COLOR have `parts` keyframe parts;
    // with `inLayers` false they have one part and DURATION alone has `parts`.
    private static string ManyParts(int parts, int layers, bool inLayers = true)
    {
        string Repeat(string part) => string.Join(';', Enumerable.Repeat(part, inLayers ? parts : 1));
        var layer = $$"""{ "CLASSNAME" "TLAYER" "TEXTURE" "sky" "COLOR" "{{Repeat("0xff505050")}}" "OPERATOR00" "{{Repeat("scroll u+v, 0.5,0.5")}}" }""";
        var durations = string.Join(';', Enumerable.Repeat("0.1", parts));
        return $$"""{ { "CLASSNAME" "SURFACE" "NAME" "many" "DURATION" "{{durations}}" {{string.Concat(Enumerable.Repeat(layer, layers))}} } }""";
    }

    [Theory]
    [InlineData(4097, 1, "Surface 'many': 4097 keyframes of 1 layers.")]
    [InlineData(4096, 17, "Surface 'many': 4096 keyframes of 17 layers.")]
    public void Read_HoldsTheKeyframesAndLayersOfASurface(int parts, int layers, string message)
    {
        // ReviewV9 F9-5: the keyframes had no limit (the binary form's is 4096), and one value of
        // many parts multiplies every layer.
        Assert.Equal(message, Assert.Throws<InvalidDataException>(() => SurfaceText.Read(EntityText.Parse(ManyParts(parts, layers)))).Message);
    }

    [Fact]
    public void Read_SplitsEachValueOnce()
    {
        // ReviewV9 F9-5: every keyframe split every value again - 4096 keyframes of 16 layers over
        // values of 4096 parts each were 5 * 10^8 parts. At the limit the layers' many parts cost
        // about what the same keyframes of one-part layers cost.
        var many = EntityText.Parse(ManyParts(4096, 16));
        var one = EntityText.Parse(ManyParts(4096, 16, inLayers: false));
        Surface? surface = null;
        TimeSpan Best(RegistryNode text)
        {
            var best = TimeSpan.MaxValue;
            for (var run = 0; run < 3; run++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                surface = Assert.Single(SurfaceText.Read(text));
                best = clock.Elapsed < best ? clock.Elapsed : best;
            }

            return best;
        }

        var floor = Best(one);
        var elapsed = Best(many);

        var frames = surface!.Sequences[0].KeyFrames;
        Assert.Equal(4096, frames.Count);
        Assert.All(frames[4095].Layers, layer => Assert.Equal(0xFF505050u, layer.Color));
        Assert.Equal([0.5f, 0.5f], frames[4095].Layers[15].Operations[0].Parameters);
        Assert.True(elapsed < (floor * 3) + TimeSpan.FromMilliseconds(100), $"took {elapsed}, with one part a layer {floor}");
    }

    // ReviewV10 F-1: the operations were outside the limit, and a value of one part was parsed again for
    // every keyframe: an .xtx of 30 KB took 4.5 s and 596 MB.
    [Theory]
    [InlineData(2, 257, 1, "Layer 'sky' has 257 operations.")]
    [InlineData(4096, 17, 1, "Surface 'many': 4096 keyframes of 17 operations.")]
    [InlineData(2, 1, 257, "Layer operation 'scroll' has more than 256 parameters.")]
    public void Read_HoldsTheOperationsOfALayer(int parts, int operations, int parameters, string message)
    {
        Assert.Equal(message, Assert.Throws<InvalidDataException>(() => SurfaceText.Read(EntityText.Parse(ManyOperations(parts, operations, parameters)))).Message);
    }

    [Fact]
    public void Read_ParsesEachPartOnce()
    {
        // 4096 keyframes over one part each: the layer's values are the same objects in all of them.
        var surface = Assert.Single(SurfaceText.Read(EntityText.Parse(ManyOperations(4096, 16, 200))));
        var frames = surface.Sequences[0].KeyFrames;
        Assert.Equal(4096, frames.Count);
        var first = Assert.Single(frames[0].Layers);
        Assert.Equal((16, 200), (first.Operations.Count, first.Operations[0].Parameters.Count));
        Assert.All(frames, frame => Assert.Same(first.Operations[15], Assert.Single(frame.Layers).Operations[15]));
    }

    private static string ManyOperations(int parts, int operations, int parameters)
    {
        var operators = string.Concat(Enumerable.Range(0, operations).Select(i => $"\"OPERATOR{i}\" \"scroll u+v{string.Concat(Enumerable.Repeat(", 0.5", parameters))}\" "));
        return $$"""{ { "CLASSNAME" "SURFACE" "NAME" "many" "DURATION" "{{string.Join(';', Enumerable.Repeat("0.1", parts))}}" { "CLASSNAME" "TLAYER" "TEXTURE" "sky" {{operators}} } } }""";
    }

    [Fact]
    public void Read_SplitsValuesIntoKeyframes()
    {
        var surface = Assert.Single(SurfaceText.Read(EntityText.Parse(Clouds)));

        Assert.Equal(("sky_test_clouds", SurfaceFlags.NoCull), (surface.Name, surface.Flags));
        var sequence = Assert.Single(surface.Sequences);
        Assert.Equal((0, 2), (sequence.RepeatStart, sequence.RepeatEnd));
        Assert.Equal([17f, 0.05f, 0.05f], sequence.KeyFrames.Select(frame => frame.Duration));

        // A keyframe without its own part keeps the last one.
        var layers = sequence.KeyFrames.Select(frame => Assert.Single(frame.Layers)).ToArray();
        Assert.Equal([LayerFlags.NoZWrite | LayerFlags.Invisible, LayerFlags.NoZWrite, LayerFlags.NoZWrite], layers.Select(layer => layer.Flags));
        Assert.Equal([0xFF000000u, 0xFF505050u, 0xFF505050u], layers.Select(layer => layer.Color));
        Assert.All(layers, layer => Assert.Equal((RasterMode.Add, CompareFunction.Always), (layer.RasterMode, layer.DepthFunction)));
    }

    [Fact]
    public void Read_AppendsScaleAndOffsetAfterTheOperatorKeys()
    {
        var layer = SurfaceText.Read(EntityText.Parse(Clouds))[0].Sequences[0].KeyFrames[0].Layers[0];

        Assert.Equal(["scroll", "Scale", "Offset"], layer.Operations.Select(operation => operation.Name));
        Assert.All(layer.Operations, operation => Assert.Equal((1 << 6) | (1 << 7), operation.Components));
        Assert.Equal([0.00025f, 0.00025f], layer.Operations[0].Parameters);
        Assert.Equal([33f, 33f], layer.Operations[1].Parameters);
        Assert.Equal([-12f, -12f], layer.Operations[2].Parameters);
    }

    [Fact]
    public void ParseOperation_ReadsNameComponentsAndParameters()
    {
        var operation = SurfaceText.ParseOperation("rotate u_v, 0.5, 0, 0.5 ,0.5");

        Assert.Equal(("rotate", (1 << 6) | (1 << 7)), (operation.Name, operation.Components));
        Assert.Equal([0.5f, 0f, 0.5f, 0.5f], operation.Parameters);
    }

    [Fact]
    public void ParseOperation_KeepsHexDigitsEndingInF()
    {
        var operation = SurfaceText.ParseOperation("mask u+v, 0xFF, 1.5f");

        Assert.Equal([255f, 1.5f], operation.Parameters);
    }

    [Fact]
    public void Read_ParsesNegativeAndFractionalIntegers()
    {
        // Pre-#117 behavior: "0,-1" reads -1 through the signed decimal path, "64.0" reads 64
        // through the truncated float path.
        const string text = """
            {
                "CLASSNAME" "SURFACE"
                "NAME" "signed_ints"
                "REPEAT" "0,-1"
                {
                    "CLASSNAME" "TLAYER"
                    "TEXTURE" "white"
                    "ALPHAREF" "64.0"
                }
            }
            """;
        var surface = Assert.Single(SurfaceText.Read(EntityText.Parse(text)));

        Assert.Equal((0, -1), (surface.Sequences[0].RepeatStart, surface.Sequences[0].RepeatEnd));
        Assert.Equal(64, Assert.Single(surface.Sequences[0].KeyFrames[0].Layers).AlphaReference);
    }

    [Fact]
    public void Read_WrapsNegativeFloatIntegers()
    {
        // ReviewV4 №246 (F4-4): "-1.0" reads -1 and "-2.5" reads -2 through the truncated
        // float path (the pre-#117 wrap); .NET 9+ float-to-uint would saturate both to 0.
        const string text = """
            {
                "CLASSNAME" "SURFACE"
                "NAME" "negative_float_ints"
                "REPEAT" "-1.0,-2.5"
                {
                    "CLASSNAME" "TLAYER"
                    "TEXTURE" "white"
                    "ALPHAREF" "-1.0"
                    "TEXCOORD" "-2.5"
                }
            }
            """;
        var surface = Assert.Single(SurfaceText.Read(EntityText.Parse(text)));
        var layer = Assert.Single(surface.Sequences[0].KeyFrames[0].Layers);

        Assert.Equal((-1, -2), (surface.Sequences[0].RepeatStart, surface.Sequences[0].RepeatEnd));
        Assert.Equal(-1, layer.AlphaReference);
        Assert.Equal(-2, layer.TexCoordSet);
    }

    [Fact]
    public void Read_WrapsNegativeColorToWhite()
    {
        // ReviewV5 #265 (F5-6): the F4-4 saturation template in Color - "-1" wraps
        // to 0xFFFFFFFF like the original instead of saturating to 0.
        const string text = """
            {
                "CLASSNAME" "SURFACE"
                "NAME" "negative_color"
                {
                    "CLASSNAME" "TLAYER"
                    "TEXTURE" "white"
                    "COLOR" "-1"
                }
            }
            """;
        var surface = Assert.Single(SurfaceText.Read(EntityText.Parse(text)));
        var layer = Assert.Single(surface.Sequences[0].KeyFrames[0].Layers);
        Assert.Equal(0xFFFFFFFF, layer.Color);
    }

    [Fact]
    public void Read_ParsesHexIntegersEndingInF()
    {
        const string text = """
            {
                "CLASSNAME" "SURFACE"
                "NAME" "hex_ints"
                "CONTROLLER" "0x1F"
                "OCCLUSIONMASK" "0xFFFFFFFF"
                {
                    "CLASSNAME" "TLAYER"
                    "TEXTURE" "white"
                    "TEXCOORD" "16777217"
                    "ALPHAREF" "0xFF"
                    "COLOR" "0x6f6f5f3f"
                }
            }
            """;
        var surface = Assert.Single(SurfaceText.Read(EntityText.Parse(text)));
        var layer = Assert.Single(surface.Sequences[0].KeyFrames[0].Layers);

        Assert.Equal(0x1Fu, surface.Controller);
        Assert.Equal(uint.MaxValue, surface.OcclusionMask);
        Assert.Equal(16777217, layer.TexCoordSet);
        Assert.Equal(255, layer.AlphaReference);
        Assert.Equal(0x6F6F5F3Fu, layer.Color);
    }
}
