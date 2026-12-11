using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Reclave.Generators;

/// <summary>
/// The schema hash of an assembly (docs/architecture.md §Протокол, «версия протокола»; stage 4,
/// step 1): <c>&lt;assembly&gt;.WireSchema.Hash</c>, an FNV-1a 64 over what decides the bytes on the
/// wire — every <c>[Replicated]</c> struct by its full name, its fields' names, types and order, the
/// members of its fields' enums with their numbers, and the text of its delta codec, so a change of
/// how codecs write counts too; every declaration marked <c>[WireFormat]</c> (a hand-written codec, a
/// message, the numbers of an enum, a constant the wire carries, a method that writes or reads a
/// message) by its tokens, and a marked constant or field by its type as well, so
/// comments and spacing do not count and any other edit does — a false change is safe, a missed one
/// is not; and the hashes of the referenced assemblies that have one, so an assembly's hash pins
/// everything below it. Two builds whose sides would read each other's bytes wrongly get different
/// hashes, and the server refuses the other one in Hello.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class WireSchemaGenerator : IIncrementalGenerator
{
    private const string ReplicatedAttribute = "Reclave.Engine.ReplicatedAttribute";
    private const string WireFormatAttribute = "Reclave.Protocol.WireFormatAttribute";
    private const string ClassName = "WireSchema";
    private const ulong Offset = 0xCBF29CE484222325UL;
    private const ulong Prime = 0x100000001B3UL;

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var replicated = context.SyntaxProvider.ForAttributeWithMetadataName(
            ReplicatedAttribute,
            static (node, _) => node is TypeDeclarationSyntax,
            static (context, token) => Replicated((INamedTypeSymbol)context.TargetSymbol, (TypeDeclarationSyntax)context.TargetNode, token)).Collect();
        var wire = context.SyntaxProvider.ForAttributeWithMetadataName(
            WireFormatAttribute,
            static (_, _) => true, // whatever the attribute may stand on: a mark that is not read is a missed edit (ReviewV12 F12-5)
            static (context, token) => WireFormat(context.TargetSymbol, context.TargetNode, token)).Collect();
        var assembly = context.CompilationProvider.Select(static (compilation, token) => Describe(compilation, token));
        context.RegisterSourceOutput(replicated.Combine(wire).Combine(assembly), static (context, input) => Emit(context, input.Left.Left, input.Left.Right, input.Right));
    }

    /// <summary>FNV-1a 64 of a text as UTF-8, continuing from <paramref name="hash"/>.</summary>
    public static ulong Fnv(string text, ulong hash = Offset)
    {
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            hash = (hash ^ b) * Prime;
        }

        return hash;
    }

    // A [Replicated] struct as its codec sees it: the instance fields in declaration order — an
    // auto-property by its name —, each with its type and, for an enum, the type it is written as and
    // its members' numbers; then the codec's own text.
    private static Entry Replicated(INamedTypeSymbol type, TypeDeclarationSyntax declaration, CancellationToken token)
    {
        var text = new StringBuilder();
        foreach (var member in type.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member is not IFieldSymbol { IsStatic: false, IsConst: false } field)
            {
                continue;
            }

            text.Append(field.IsImplicitlyDeclared && field.AssociatedSymbol is { } property ? property.Name : field.Name)
                .Append(':')
                .Append(field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
            if (field.Type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying } enumType)
            {
                text.Append(" as ").Append(underlying.ToDisplayString()).Append(" {");
                foreach (var value in enumType.GetMembers().OfType<IFieldSymbol>().Where(static value => value.HasConstantValue))
                {
                    text.Append(value.Name).Append('=').Append(Convert.ToString(value.ConstantValue, CultureInfo.InvariantCulture)).Append(';');
                }

                text.Append('}');
            }

            text.Append('\u0001');
        }

        text.Append(ReplicatedGenerator.Source(ReplicatedGenerator.Describe(type, declaration, token)));
        return new Entry("R:" + type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), Fnv(text.ToString()));
    }

    // A [WireFormat] declaration by its tokens alone: trivia — spacing, comments, doc comments,
    // disabled #if text — is left out.
    private static Entry WireFormat(ISymbol symbol, SyntaxNode node, CancellationToken token)
    {
        var hash = Offset;
        foreach (var syntaxToken in node.DescendantTokens())
        {
            token.ThrowIfCancellationRequested();
            hash = Fnv(syntaxToken.Text + "\u0001", hash);
        }

        // ReviewV9 F9-10: a marked field is its declarator, "Name = value"; its type stands before it,
        // in the declaration, and byte → int changes the bytes on the wire.
        if (symbol is IFieldSymbol field)
        {
            hash = Fnv("type " + field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "\u0001", hash);
        }

        // A member of an enum may get its number from the one before it.
        if (node is EnumMemberDeclarationSyntax && symbol is IFieldSymbol { HasConstantValue: true } member)
        {
            hash = Fnv("value " + Convert.ToString(member.ConstantValue, CultureInfo.InvariantCulture) + "\u0001", hash);
        }

        return new Entry("W:" + symbol.ToDisplayString(), hash);
    }

    // The assembly's name and the schema hashes of the assemblies it references.
    private static AssemblyModel Describe(Compilation compilation, CancellationToken token)
    {
        var references = new List<Entry>();
        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            token.ThrowIfCancellationRequested();
            if (assembly.GetTypeByMetadataName(assembly.Name + "." + ClassName)?.GetMembers("Hash").OfType<IFieldSymbol>().FirstOrDefault() is { HasConstantValue: true, ConstantValue: ulong hash })
            {
                references.Add(new Entry(assembly.Name, hash));
            }
        }

        references.Sort(static (a, b) => string.CompareOrdinal(a.Key, b.Key));
        return new AssemblyModel(compilation.AssemblyName ?? "", new EquatableArray<Entry>(references.ToImmutableArray()));
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<Entry> replicated, ImmutableArray<Entry> wire, AssemblyModel assembly)
    {
        if (assembly.Name.Length == 0)
        {
            return;
        }

        var own = replicated.Concat(wire).OrderBy(static entry => entry.Key, StringComparer.Ordinal).ThenBy(static entry => entry.Hash).ToList();
        var hash = Fnv("assembly " + assembly.Name + "\u0001");
        foreach (var entry in own.Concat(assembly.References))
        {
            hash = Fnv(entry.Key + "=" + entry.Hash.ToString("X16", CultureInfo.InvariantCulture) + "\u0001", hash);
        }

        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        text.Append("namespace ").Append(assembly.Name).Append(";\n\n");
        text.Append("/// <summary>\n");
        text.Append("/// The schema hash of this assembly: ").Append(replicated.Length.ToString(CultureInfo.InvariantCulture))
            .Append(" replicated structs, ").Append(wire.Length.ToString(CultureInfo.InvariantCulture))
            .Append(" wire formats and the hashes of ").Append(assembly.References.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" referenced assemblies (Reclave.Generators.WireSchemaGenerator).\n");
        text.Append("/// </summary>\n");
        text.Append("public static class ").Append(ClassName).Append("\n{\n");
        text.Append("    public const ulong Hash = 0x").Append(hash.ToString("X16", CultureInfo.InvariantCulture)).Append("UL;\n");
        text.Append("}\n");
        context.AddSource(ClassName + ".g.cs", SourceText.From(text.ToString(), Encoding.UTF8));
    }

    private sealed record Entry(string Key, ulong Hash);

    private sealed record AssemblyModel(string Name, EquatableArray<Entry> References);
}
