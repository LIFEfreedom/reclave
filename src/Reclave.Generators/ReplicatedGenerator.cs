using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Reclave.Generators;

/// <summary>
/// The delta codec of a state struct marked <c>[Replicated]</c> (docs/architecture.md, Р8): for
/// every instance field in declaration order one bit of one or two masks; <c>WriteDelta</c> writes the masks of
/// the fields that differ from the baseline and those fields, or nothing when none differ;
/// <c>ReadDelta</c> reads them into the target. Floats compare by bits, so a delta never hides a
/// change and never invents one. Fields may be numbers, bool, enums, System.Numerics vectors and
/// quaternions; an auto-property with a setter counts as its field, so a struct can keep a field
/// writable only where its setter is visible. The struct must be a partial, non-nested,
/// non-generic struct or record struct.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ReplicatedGenerator : IIncrementalGenerator
{
    private const string AttributeName = "Reclave.Engine.ReplicatedAttribute";
    private const string Engine = "global::Reclave.Engine";
    private const string Protocol = "global::Reclave.Protocol";
    private const int MaxFields = 128;

    private static readonly DiagnosticDescriptor UnsupportedField = new(
        "OE0001",
        "Field type cannot be replicated",
        "Field '{0}' of type '{1}' cannot be replicated: use a number, bool, enum, Vector2, Vector3, Vector4 or Quaternion field, or an auto-property of such a type with a setter that is not init",
        "Replication",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor TooManyFields = new(
        "OE0002",
        "Too many replicated fields",
        "'{0}' has {1} fields; a delta mask holds {2}",
        "Replication",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadDeclaration = new(
        "OE0003",
        "Replicated struct must be partial, top-level and not generic",
        "'{0}' must be a partial, non-nested, non-generic struct to get a delta codec",
        "Replication",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var models = context.SyntaxProvider.ForAttributeWithMetadataName(
            AttributeName,
            static (node, _) => node is TypeDeclarationSyntax,
            static (context, token) => Describe((INamedTypeSymbol)context.TargetSymbol, (TypeDeclarationSyntax)context.TargetNode, token));
        context.RegisterSourceOutput(models, static (context, model) => Emit(context, model));
    }

    internal static StructModel Describe(INamedTypeSymbol type, TypeDeclarationSyntax declaration, CancellationToken token)
    {
        var diagnostics = new List<DiagnosticInfo>();
        var location = LocationInfo.From(declaration.Identifier.GetLocation());
        var isRecord = declaration is RecordDeclarationSyntax;
        var partial = declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PartialKeyword));
        if (type.TypeKind != TypeKind.Struct || !partial || type.ContainingType is not null || type.IsGenericType)
        {
            diagnostics.Add(new DiagnosticInfo(BadDeclaration.Id, location, type.Name, "", ""));
            return new StructModel("", type.Name, isRecord, new EquatableArray<FieldModel>(ImmutableArray<FieldModel>.Empty), new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutableArray()));
        }

        var fields = new List<FieldModel>();
        foreach (var member in type.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member is not IFieldSymbol { IsStatic: false, IsConst: false } field)
            {
                continue;
            }

            // An auto-property's backing field goes through the property; the codec sets it on the
            // client's copy, so the setter must exist and not be init-only.
            var name = field.IsImplicitlyDeclared
                ? field.AssociatedSymbol is IPropertySymbol { SetMethod.IsInitOnly: false } property ? property.Name : null
                : field.Name;
            var fieldLocation = LocationInfo.From(field.AssociatedSymbol?.Locations.FirstOrDefault() ?? field.Locations.FirstOrDefault() ?? declaration.Identifier.GetLocation());
            if (name is null || field.IsReadOnly || Describe(field, name) is not { } model)
            {
                diagnostics.Add(new DiagnosticInfo(UnsupportedField.Id, fieldLocation, field.AssociatedSymbol?.Name ?? field.Name, field.Type.ToDisplayString(), ""));
                continue;
            }

            fields.Add(model);
        }

        if (fields.Count > MaxFields)
        {
            diagnostics.Add(new DiagnosticInfo(TooManyFields.Id, location, type.Name, fields.Count.ToString(CultureInfo.InvariantCulture), MaxFields.ToString(CultureInfo.InvariantCulture)));
        }

        var ns = type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString();
        return new StructModel(ns, type.Name, isRecord, new EquatableArray<FieldModel>(fields.ToImmutableArray()), new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutableArray()));
    }

    // How the codec writes and reads the field, which the generated code calls by name.
    private static FieldModel? Describe(IFieldSymbol field, string name)
    {
        var type = field.Type;
        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying })
        {
            return Scalar(underlying.SpecialType) is { } io
                ? new FieldModel(name, io.Write, io.Read, type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), io.Cast, BitCompare: false)
                : null;
        }

        if (Scalar(type.SpecialType) is { } scalar)
        {
            var bits = type.SpecialType is SpecialType.System_Single or SpecialType.System_Double;
            return new FieldModel(name, scalar.Write, scalar.Read, "", "", bits);
        }

        return type.ToDisplayString() switch
        {
            "System.Numerics.Vector2" => new FieldModel(name, "WriteVector2", "ReadVector2", "", "", BitCompare: true),
            "System.Numerics.Vector3" => new FieldModel(name, "WriteVector3", "ReadVector3", "", "", BitCompare: true),
            "System.Numerics.Vector4" => new FieldModel(name, "WriteVector4", "ReadVector4", "", "", BitCompare: true),
            "System.Numerics.Quaternion" => new FieldModel(name, "WriteQuaternion", "ReadQuaternion", "", "", BitCompare: true),
            _ => null,
        };
    }

    // Writer and reader methods of a number type, and the C# type an enum is cast through.
    private static (string Write, string Read, string Cast)? Scalar(SpecialType type) => type switch
    {
        SpecialType.System_Boolean => ("WriteBoolean", "ReadBoolean", "bool"),
        SpecialType.System_Byte => ("WriteByte", "ReadByte", "byte"),
        SpecialType.System_SByte => ("WriteSByte", "ReadSByte", "sbyte"),
        SpecialType.System_Int16 => ("WriteInt16", "ReadInt16", "short"),
        SpecialType.System_UInt16 => ("WriteUInt16", "ReadUInt16", "ushort"),
        SpecialType.System_Int32 => ("WriteInt32", "ReadInt32", "int"),
        SpecialType.System_UInt32 => ("WriteUInt32", "ReadUInt32", "uint"),
        SpecialType.System_Int64 => ("WriteInt64", "ReadInt64", "long"),
        SpecialType.System_UInt64 => ("WriteUInt64", "ReadUInt64", "ulong"),
        SpecialType.System_Single => ("WriteSingle", "ReadSingle", "float"),
        SpecialType.System_Double => ("WriteDouble", "ReadDouble", "double"),
        _ => null,
    };

    private static void Emit(SourceProductionContext context, StructModel model)
    {
        foreach (var diagnostic in model.Diagnostics)
        {
            var descriptor = diagnostic.Id switch
            {
                "OE0001" => UnsupportedField,
                "OE0002" => TooManyFields,
                _ => BadDeclaration,
            };
            context.ReportDiagnostic(Diagnostic.Create(descriptor, diagnostic.Location.ToLocation(), diagnostic.Argument0, diagnostic.Argument1, diagnostic.Argument2));
        }

        if (Source(model) is { } source)
        {
            var hint = (model.Namespace.Length > 0 ? model.Namespace + "." : "") + model.Name + ".Replicated.g.cs";
            context.AddSource(hint, SourceText.From(source, Encoding.UTF8));
        }
    }

    // The codec's text, or null when the declaration has errors; the schema hash takes it whole, so a
    // change of how codecs write changes it too (WireSchemaGenerator).
    internal static string? Source(StructModel model)
    {
        if (model.Diagnostics.Count > 0)
        {
            return null;
        }

        var fields = model.Fields;
        var twoMasks = fields.Count > 64;
        var firstFields = Math.Min(fields.Count, 64);
        var first = firstFields == 64 ? ulong.MaxValue : (1UL << firstFields) - 1;
        var secondFields = Math.Max(fields.Count - 64, 0);
        var second = secondFields == 64 ? ulong.MaxValue : (1UL << secondFields) - 1;
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        if (model.Namespace.Length > 0)
        {
            text.Append("namespace ").Append(model.Namespace).Append(";\n\n");
        }

        text.Append("partial ").Append(model.IsRecord ? "record struct " : "struct ").Append(model.Name)
            .Append(" : ").Append(Engine).Append(".IReplicated<").Append(model.Name).Append(">\n{\n");
        text.Append("    private const ulong DeltaFields = 0x").Append(first.ToString("X", CultureInfo.InvariantCulture)).Append("UL;\n");
        if (twoMasks)
        {
            text.Append("    private const ulong DeltaFields2 = 0x").Append(second.ToString("X", CultureInfo.InvariantCulture)).Append("UL;\n");
        }

        text.Append('\n');

        text.Append("    /// <summary>Writes the fields that differ from <paramref name=\"baseline\"/>; false and nothing written when none differ.</summary>\n");
        text.Append("    public static bool WriteDelta(ref ").Append(Protocol).Append(".NetWriter writer, in ").Append(model.Name)
            .Append(" current, in ").Append(model.Name).Append(" baseline)\n    {\n");
        text.Append("        ulong mask = 0UL;\n");
        if (twoMasks)
        {
            text.Append("        ulong mask2 = 0UL;\n");
        }

        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            var differs = field.BitCompare
                ? $"!{Engine}.Replication.Same(current.{field.Name}, baseline.{field.Name})"
                : $"current.{field.Name} != baseline.{field.Name}";
            text.Append("        if (").Append(differs).Append(") ").Append(Mask(i)).Append(" |= ").Append(Bit(i)).Append(";\n");
        }

        text.Append(twoMasks ? "        if ((mask | mask2) == 0UL)\n" : "        if (mask == 0UL)\n");
        text.Append("        {\n            return false;\n        }\n\n");
        text.Append("        writer.WriteVarUInt64(mask);\n");
        if (twoMasks)
        {
            text.Append("        writer.WriteVarUInt64(mask2);\n");
        }

        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            var value = field.Cast.Length > 0 ? $"({field.Cast})current.{field.Name}" : $"current.{field.Name}";
            text.Append("        if ((").Append(Mask(i)).Append(" & ").Append(Bit(i)).Append(") != 0UL) writer.").Append(field.Write).Append('(').Append(value).Append(");\n");
        }

        text.Append("        return true;\n    }\n\n");

        text.Append("    /// <summary>Reads a delta that <see cref=\"WriteDelta\"/> wrote into <paramref name=\"target\"/>.</summary>\n");
        text.Append("    public static void ReadDelta(ref ").Append(Protocol).Append(".NetReader reader, ref ").Append(model.Name).Append(" target)\n    {\n");
        text.Append("        var mask = reader.ReadVarUInt64();\n");
        if (twoMasks)
        {
            text.Append("        var mask2 = reader.ReadVarUInt64();\n");
            text.Append("        if ((mask | mask2) == 0UL || (mask & ~DeltaFields) != 0UL || (mask2 & ~DeltaFields2) != 0UL)\n        {\n");
        }
        else
        {
            text.Append("        if (mask == 0UL || (mask & ~DeltaFields) != 0UL)\n        {\n");
        }

        text.Append("            throw new ").Append(Protocol).Append(".ProtocolException(\"Invalid delta mask of ").Append(model.Name).Append(".\");\n        }\n\n");
        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            var value = field.EnumType.Length > 0 ? $"({field.EnumType})reader.{field.Read}()" : $"reader.{field.Read}()";
            text.Append("        if ((").Append(Mask(i)).Append(" & ").Append(Bit(i)).Append(") != 0UL) target.").Append(field.Name).Append(" = ").Append(value).Append(";\n");
        }

        text.Append("    }\n}\n");
        return text.ToString();
    }

    private static string Mask(int index) => index < 64 ? "mask" : "mask2";

    private static string Bit(int index) => "0x" + (1UL << (index & 63)).ToString("X", CultureInfo.InvariantCulture) + "UL";

    internal sealed record StructModel(string Namespace, string Name, bool IsRecord, EquatableArray<FieldModel> Fields, EquatableArray<DiagnosticInfo> Diagnostics);

    // Write/Read name the NetWriter and NetReader methods; EnumType and Cast are set for enums.
    internal sealed record FieldModel(string Name, string Write, string Read, string EnumType, string Cast, bool BitCompare);

    internal sealed record DiagnosticInfo(string Id, LocationInfo Location, string Argument0, string Argument1, string Argument2);

    internal sealed record LocationInfo(string Path, TextSpan Span, LinePositionSpan Lines)
    {
        public static LocationInfo From(Location location) =>
            new(location.SourceTree?.FilePath ?? "", location.SourceSpan, location.GetLineSpan().Span);

        public Location ToLocation() => Location.Create(Path, Span, Lines);
    }
}

/// <summary>An immutable array compared by its elements, so generator models cache properly.</summary>
internal readonly struct EquatableArray<T>(ImmutableArray<T> items) : IEquatable<EquatableArray<T>>, IEnumerable<T>
    where T : IEquatable<T>
{
    private readonly ImmutableArray<T> _items = items;

    public int Count => _items.IsDefault ? 0 : _items.Length;

    public T this[int index] => _items[index];

    public bool Equals(EquatableArray<T> other) => this.SequenceEqual(other);

    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

    public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);

    public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);

    public override int GetHashCode()
    {
        var hash = 17;
        foreach (var item in this)
        {
            hash = (hash * 31) + item.GetHashCode();
        }

        return hash;
    }

    public IEnumerator<T> GetEnumerator() => (_items.IsDefault ? ImmutableArray<T>.Empty : _items).AsEnumerable().GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
