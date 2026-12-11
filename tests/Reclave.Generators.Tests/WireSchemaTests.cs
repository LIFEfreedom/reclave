using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Reclave.Generators.Tests;

/// <summary>
/// The schema hash (the stage 4 network plan, step 1): the same sources give the same hash in
/// any order; a [Replicated] field moved, renamed or retyped, or a number of its enum, changes it,
/// and so does any token of a [WireFormat] declaration — comments and spacing do not; a referenced
/// assembly's hash folds into the one above it, and an assembly without a schema adds nothing.
/// </summary>
public partial class WireSchemaTests
{
    private const string Attributes = """
        namespace Reclave.Engine
        {
            [System.AttributeUsage(System.AttributeTargets.Struct)]
            public sealed class ReplicatedAttribute : System.Attribute { }
        }

        namespace Reclave.Protocol
        {
            [System.AttributeUsage(System.AttributeTargets.All)]
            public sealed class WireFormatAttribute : System.Attribute { }
        }
        """;

    private const string State = """
        namespace Sample;

        public enum Mode : byte { Off, On }

        [Reclave.Engine.Replicated]
        public partial struct State
        {
            public int Counter;
            public float Phase;
            public Mode Mode;
            public bool Flag { get; set; }
        }
        """;

    private const string Codec = """
        namespace Sample;

        [Reclave.Protocol.WireFormat]
        public static class Codec
        {
            // How a header goes.
            public static int Write(int value) => (value * 2) + 1;
        }

        public static class Other
        {
            [Reclave.Protocol.WireFormat]
            public static int Read(int value) => value / 2;

            public static int Helper(int value) => value;
        }
        """;

    [Fact]
    public void TheSameSourcesGiveTheSameHashInAnyOrder()
    {
        var hash = Hash("Sample", Attributes, State, Codec);
        Assert.Equal(hash, Hash("Sample", Codec, State, Attributes));
        Assert.Equal(hash, Hash("Sample", Attributes, State, Codec));
        Assert.NotEqual(hash, Hash("Another", Attributes, State, Codec));
    }

    [Fact]
    public void AReplicatedFieldMovedRenamedOrRetypedChangesTheHash()
    {
        var hash = Hash("Sample", Attributes, State, Codec);
        Assert.NotEqual(hash, Hash("Sample", Attributes, Swap(State, "public int Counter;", "public float Phase;"), Codec));
        Assert.NotEqual(hash, Hash("Sample", Attributes, State.Replace("Counter", "Count"), Codec));
        Assert.NotEqual(hash, Hash("Sample", Attributes, State.Replace("public int Counter", "public long Counter"), Codec));
        Assert.NotEqual(hash, Hash("Sample", Attributes, State.Replace("enum Mode : byte", "enum Mode : short"), Codec));
        Assert.NotEqual(hash, Hash("Sample", Attributes, State.Replace("{ Off, On }", "{ Off = 1, On }"), Codec));
        Assert.NotEqual(hash, Hash("Sample", Attributes, State.Replace("{ Off, On }", "{ Off, On, Auto }"), Codec));
        Assert.NotEqual(hash, Hash("Sample", Attributes, State.Replace("public bool Flag { get; set; }", "public bool Flag { get; set; } public bool More;"), Codec));
    }

    [Fact]
    public void AddingTheSecondDeltaMaskChangesTheHash()
    {
        var sixtyFour = ManyFieldState(64);
        var sixtyFive = ManyFieldState(65);

        Assert.NotEqual(Hash("Sample", Attributes, sixtyFour), Hash("Sample", Attributes, sixtyFive));
    }

    [Fact]
    public void AnyTokenOfAWireFormatCountsCommentsAndSpacingDoNot()
    {
        var hash = Hash("Sample", Attributes, State, Codec);
        Assert.Equal(hash, Hash("Sample", Attributes, State, Codec.Replace("// How a header goes.", "/// <summary>Another comment.</summary>").Replace("(value * 2) + 1", "( value*2 )+1")));
        Assert.NotEqual(hash, Hash("Sample", Attributes, State, Codec.Replace("(value * 2) + 1", "(value * 2) + 2")));
        Assert.NotEqual(hash, Hash("Sample", Attributes, State, Codec.Replace("value / 2", "value / 4")));

        // A method of the same class without the mark does not count.
        Assert.Equal(hash, Hash("Sample", Attributes, State, Codec.Replace("Helper(int value) => value;", "Helper(int value) => value + 1;")));

        // Numbers of an enum no replicated field has count only where the enum is marked, and a
        // constant only where it is.
        const string Free = "namespace Sample { public enum Kind { A, B } public static class Codes { public const byte Voice = 0x23; } }";
        hash = Hash("Sample", Attributes, State, Codec, Free);
        Assert.Equal(hash, Hash("Sample", Attributes, State, Codec, Free.Replace("{ A, B }", "{ A = 1, B }")));
        Assert.Equal(hash, Hash("Sample", Attributes, State, Codec, Free.Replace("0x23", "0x24")));
        var marked = Free.Replace("public enum Kind", "[Reclave.Protocol.WireFormat] public enum Kind").Replace("public const byte", "[Reclave.Protocol.WireFormat] public const byte");
        Assert.NotEqual(Hash("Sample", Attributes, State, Codec, marked), Hash("Sample", Attributes, State, Codec, marked.Replace("{ A, B }", "{ A = 1, B }")));
        Assert.NotEqual(Hash("Sample", Attributes, State, Codec, marked), Hash("Sample", Attributes, State, Codec, marked.Replace("0x23", "0x24")));

        // ReviewV9 F9-10: the mark gives the declarator, "Voice = 0x23"; the constant's type counts too.
        Assert.NotEqual(Hash("Sample", Attributes, State, Codec, marked), Hash("Sample", Attributes, State, Codec, marked.Replace("const byte", "const int")));
        Assert.Equal(Hash("Sample", Attributes, State, Codec, marked), Hash("Sample", Attributes, State, Codec, marked.Replace("const byte", "const System.Byte")));
    }

    // ReviewV12 F12-5: the mark on any of these was passed over, and an edit kept the hash.
    [Theory]
    [InlineData("[Reclave.Protocol.WireFormat] B = 4", "[Reclave.Protocol.WireFormat] B = 5")]
    [InlineData("A = 3, [Reclave.Protocol.WireFormat] B", "A = 4, [Reclave.Protocol.WireFormat] B")]
    [InlineData("operator int(Codes c) => 1", "operator int(Codes c) => 2")]
    [InlineData("get => 10;", "get => 11;")]
    [InlineData("int Local() => 20;", "int Local() => 21;")]
    public void TheMarkCountsWhereverItMayStand(string text, string edited)
    {
        const string Marked = """
            namespace Sample;
            public enum First { A, [Reclave.Protocol.WireFormat] B = 4 }
            public enum Second { A = 3, [Reclave.Protocol.WireFormat] B }
            public sealed class Codes
            {
                [Reclave.Protocol.WireFormat] public static explicit operator int(Codes c) => 1;
                public int Length { [Reclave.Protocol.WireFormat] get => 10; }
                public static int Outer() { [Reclave.Protocol.WireFormat] static int Local() => 20; return Local(); }
            }
            """;
        Assert.Contains(text, Marked);
        Assert.NotEqual(Hash("Sample", Attributes, Marked), Hash("Sample", Attributes, Marked.Replace(text, edited)));
    }

    [Fact]
    public void AReferencedAssemblysHashFoldsIn()
    {
        var below = Reference("Below", Attributes, Codec);
        var changed = Reference("Below", Attributes, Codec.Replace("value / 2", "value / 4"));
        var unmarked = CSharpCompilation.Create("Plain", [CSharpSyntaxTree.ParseText("public static class Nothing { }")], Platform()).ToMetadataReference();
        const string Above = "namespace Top; public static class Uses { }";
        var hash = Hash("Above", [below], Above);
        Assert.NotEqual(hash, Hash("Above", [changed], Above));
        Assert.NotEqual(hash, Hash("Above", [], Above));
        Assert.Equal(hash, Hash("Above", [below, unmarked], Above));
    }

    [GeneratedRegex("Hash = 0x([0-9A-F]{16})UL")]
    private static partial Regex HashConstant();

    private static ulong Hash(string assembly, params string[] sources) => Hash(assembly, [], sources);

    // The two texts trade places, whatever the line endings around them.
    private static string Swap(string text, string a, string b) =>
        text.Replace(a, "\u0000", StringComparison.Ordinal).Replace(b, a, StringComparison.Ordinal).Replace("\u0000", b, StringComparison.Ordinal);

    private static string ManyFieldState(int count) =>
        $"namespace Sample {{ [Reclave.Engine.Replicated] public partial struct State {{ {string.Join(" ", Enumerable.Range(0, count).Select(index => $"public int F{index};"))} }} }}";

    private static ulong Hash(string assembly, MetadataReference[] references, params string[] sources)
    {
        Run(assembly, references, sources, out var text);
        return ulong.Parse(HashConstant().Match(text).Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    // The assembly with its WireSchema, as another compilation references it.
    private static CompilationReference Reference(string assembly, params string[] sources) => Run(assembly, [], sources, out _).ToMetadataReference();

    private static Compilation Run(string assembly, MetadataReference[] references, string[] sources, out string schema)
    {
        var compilation = CSharpCompilation.Create(
            assembly,
            sources.Select(source => CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))),
            Platform().Concat(references),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new WireSchemaGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        Assert.Empty(diagnostics);
        var tree = Assert.Single(output.SyntaxTrees, tree => tree.FilePath.EndsWith("WireSchema.g.cs", StringComparison.Ordinal));
        schema = tree.ToString();
        Assert.Empty(output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        return output;
    }

    private static IEnumerable<MetadataReference> Platform() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is "System.Runtime.dll" or "System.Private.CoreLib.dll" or "netstandard.dll")
            .Select(path => MetadataReference.CreateFromFile(path));
}
