using System.Buffers.Binary;
using System.Text;
using Reclave.Formats.Registry;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class RegistryTests
{
    [Fact]
    public void QuotedValueTerminatorsDoNotBecomeTextAndDoNotStripInternalSemicolons()
    {
        var data = RegistryText.Parse("""
            *MENU_OFF "Откл";
            *SCRIPT "a;b;";*NEXT "done" ; // внешний разделитель после пробела
            *CONCAT "one"+"two";
            *FLAGS unquoted;tokens
            *SPACES " x ; " ;
            "QUOTED_KEY" "value;";
            """);
        Assert.Equal("Откл", data.GetValue("MENU_OFF"));
        Assert.Equal("a;b;", data.GetValue("SCRIPT")); Assert.Equal("done", data.GetValue("NEXT"));
        Assert.Equal("one+two", data.GetValue("CONCAT")); Assert.Equal("unquoted;tokens", data.GetValue("FLAGS"));
        Assert.Equal(" x ; ", data.GetValue("SPACES")); Assert.Equal("value;", data.GetValue("QUOTED_KEY"));
    }

    // Constructs seen in the game's .xrg files, in one sample.
    private const string Sample = """
        // header comment
        *LIGHT_SKY
        {
        	*CLASSNAME			"LIGHT"
        	*LIGHT_DIRECTION	0.4, -0.6, -0.65
        	*fog_disable
        	*$AMBLIGHT "The fake-radiosity lightsource."
        	{
        		*LIGHT_TYPE			1
        	}
        /*	*WINDOW
        	{
        	}*/
        }*ANIMLIST Anim_Default
        {
        	*TurnLeft			Main\Default:102 //Main\Default:135
        	*model "players\\Knight\\Knight"
        	*script "void OnHurt()
        net_conout \"OUCH!\";"
        }
        """;

    [Fact]
    public void Parse_ReadsKeysValuesAndNesting()
    {
        var root = RegistryText.Parse(Sample);

        Assert.Equal(["LIGHT_SKY", "ANIMLIST"], root.Children.Select(node => node.Key));
        var sky = root.Children[0];
        Assert.Equal("LIGHT", sky.GetValue("classname"));
        Assert.Equal("0.4, -0.6, -0.65", sky.GetValue("LIGHT_DIRECTION"));
        Assert.Equal("", sky.GetValue("fog_disable"));
        var ambient = sky.Find("$AMBLIGHT");
        Assert.Equal("The fake-radiosity lightsource.", ambient!.Value);
        Assert.Equal("1", ambient.GetValue("LIGHT_TYPE"));
        Assert.Null(sky.Find("WINDOW"));
    }

    [Fact]
    public void Parse_HandlesCommentsEscapesAndMultilineStrings()
    {
        var animations = RegistryText.Parse(Sample).Children[1];

        Assert.Equal("Anim_Default", animations.Value);
        Assert.Equal(@"Main\Default:102", animations.GetValue("TurnLeft"));
        Assert.Equal(@"players\Knight\Knight", animations.GetValue("model"));
        Assert.Equal("void OnHurt()\nnet_conout \"OUCH!\";", animations.GetValue("script")!.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void FindAll_KeepsRepeatedKeysInOrder()
    {
        var root = RegistryText.Parse("*templates\n{\n*include A.xrg\n*INCLUDE B.xrg\n}");

        Assert.Equal(["A.xrg", "B.xrg"], root.Children[0].FindAll("include").Select(node => node.Value));
    }

    [Fact]
    public void Parse_HandlesTheLooseFormsFoundInTheGameFiles()
    {
        const string text = """
            *vpheader
            "@HEADER
            "
            *WINDOW { *CLASSNAME "P3NewGameButton" *RGN 496,313,80,30	*ID "DONE" *STYLE HIDDENFOCUS *TPK ""	*TPKC 5}
            *TEXT "§Z20§LMENU_ENTERGAME""
            *FLAGS "NonPushable"+"noblink"
            *$MODEL
            {
            	"MODEL" "Particles:,MP=50"
            	"BRUSHFLAGS" "32"
            	* ID "B"
            }
            *NEXT 1
            """;

        var root = RegistryText.Parse(text);

        Assert.Equal("@HEADER\n", root.GetValue("vpheader")!.ReplaceLineEndings("\n"));
        var window = root.Find("WINDOW")!;
        Assert.Equal(["CLASSNAME", "RGN", "ID", "STYLE", "TPK", "TPKC"], window.Children.Select(node => node.Key));
        Assert.Equal(["P3NewGameButton", "496,313,80,30", "DONE", "HIDDENFOCUS", "", "5"], window.Children.Select(node => node.Value));
        Assert.Equal("§Z20§LMENU_ENTERGAME", root.GetValue("TEXT"));
        Assert.Equal("NonPushable+noblink", root.GetValue("FLAGS"));
        Assert.Equal(["MODEL Particles:,MP=50", "BRUSHFLAGS 32", "ID B"], root.Find("$MODEL")!.Children.Select(node => node.ToString()));
        Assert.Equal("1", root.GetValue("NEXT"));
    }

    [Theory]
    [InlineData("*a {")]
    [InlineData("}")]
    [InlineData("{ *a 1 }")]
    [InlineData("*a \"open")]
    [InlineData("a 1")]
    public void Parse_RejectsMalformedText(string text)
    {
        Assert.Throws<InvalidDataException>(() => RegistryText.Parse(text));
    }

    [Fact]
    public void Decode_UsesTheBomOrLatin1()
    {
        byte[] utf16 = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("*TEXT \"§L\"")];
        byte[] latin1 = [.. "*TEXT \""u8, 0xA7, .. "L\""u8];

        Assert.Equal("§L", RegistryText.Parse(RegistryText.Decode(utf16)).GetValue("TEXT"));
        Assert.Equal("§L", RegistryText.Parse(RegistryText.Decode(latin1)).GetValue("TEXT"));
    }

    [Fact]
    public void ReadTrees_ReadsObjectAttributes()
    {
        var bytes = Concat(
            Node("", "", 2), Node("CLASSNAME", "WORLDSPAWN", 0), Node("BSPMODELINDEX", "0", 0),
            Node("", "", 1), Node("ORIGIN", "0,-416,1120", 0));

        var trees = RegistryBinary.ReadTrees(bytes, 2);

        Assert.Equal("WORLDSPAWN", trees[0].GetValue("classname"));
        Assert.Equal("0", trees[0].GetValue("BSPMODELINDEX"));
        Assert.Equal("0,-416,1120", trees[1].GetValue("ORIGIN"));
        Assert.Throws<InvalidDataException>(() => RegistryBinary.ReadTrees(bytes, 1));
        Assert.Throws<InvalidDataException>(() => RegistryBinary.ReadTrees(bytes.AsSpan(0, bytes.Length - 1), 2));
    }

    [Fact]
    public void EntityParse_RejectsNestingPast64()
    {
        var deep = new string('{', 100_000) + new string('}', 100_000);

        Assert.Throws<InvalidDataException>(() => EntityText.Parse(deep));
    }

    private static byte[] Node(string key, string value, ushort children)
    {
        var bytes = new List<byte> { 0x80, 0, 1, 0 };
        foreach (var text in new[] { key, value })
        {
            var chars = Encoding.Latin1.GetBytes(text);
            var length = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(length, chars.Length);
            bytes.AddRange(length);
            bytes.AddRange(chars);
            bytes.AddRange(Enumerable.Repeat((byte)' ', ((chars.Length + 3) & ~3) - chars.Length));
        }

        bytes.Add((byte)children);
        bytes.Add((byte)(children >> 8));
        return [.. bytes];
    }

    private static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(part => part)];
}
