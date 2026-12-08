using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Reclave.Generators.Tests;

public sealed class ReplicatedGeneratorTests
{
    private const string Support = """
        namespace Reclave.Engine
        {
            [System.AttributeUsage(System.AttributeTargets.Struct)]
            public sealed class ReplicatedAttribute : System.Attribute { }
            public interface IReplicated<T> { }
        }

        namespace Reclave.Protocol
        {
            public ref struct NetWriter
            {
                public void WriteVarUInt64(ulong value) { }
                public void WriteInt32(int value) { }
            }
            public ref struct NetReader
            {
                public ulong ReadVarUInt64() => 0;
                public int ReadInt32() => 0;
            }
            public sealed class ProtocolException(string message) : System.Exception(message) { }
        }
        """;

    [Theory]
    [InlineData(65)]
    [InlineData(128)]
    public void TwoMaskCodecsCompileThroughTheCapacityLimit(int fields)
    {
        var result = Run(fields, out var output);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var source = Assert.Single(result.GeneratedSources).SourceText.ToString();
        Assert.Contains("writer.WriteVarUInt64(mask2);", source, StringComparison.Ordinal);
        Assert.Contains("var mask2 = reader.ReadVarUInt64();", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadonlyFieldReportsOe0001WithoutCs0191()
    {
        var state = "namespace Sample { [Reclave.Engine.Replicated] public partial struct State { public readonly int X; } }";
        var compilation = CSharpCompilation.Create(
            "Sample",
            [CSharpSyntaxTree.ParseText(Support), CSharpSyntaxTree.ParseText(state)],
            Platform(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ReplicatedGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var result = Assert.Single(driver.GetRunResult().Results);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("OE0001", diagnostic.Id);
        Assert.DoesNotContain(output.GetDiagnostics(), diagnostic => diagnostic.Id == "CS0191");
    }

    [Fact]
    public void OneHundredTwentyNineFieldsReportOe0002()
    {
        var result = Run(129, out _);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("OE0002", diagnostic.Id);
        Assert.Empty(result.GeneratedSources);
    }

    private static GeneratorRunResult Run(int fields, out Compilation output)
    {
        var declarations = string.Join("\n", Enumerable.Range(0, fields).Select(index => $"public int F{index};"));
        var state = $"namespace Sample {{ [Reclave.Engine.Replicated] public partial struct State {{ {declarations} }} }}";
        var compilation = CSharpCompilation.Create(
            "Sample",
            [CSharpSyntaxTree.ParseText(Support), CSharpSyntaxTree.ParseText(state)],
            Platform(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ReplicatedGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out output, out _);
        return Assert.Single(driver.GetRunResult().Results);
    }

    private static IEnumerable<MetadataReference> Platform() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is "System.Runtime.dll" or "System.Private.CoreLib.dll" or "netstandard.dll")
            .Select(path => MetadataReference.CreateFromFile(path));
}
