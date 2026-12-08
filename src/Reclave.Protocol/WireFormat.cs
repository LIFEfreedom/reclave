namespace Reclave.Protocol;

/// <summary>
/// Marks a declaration that decides bytes on the wire without being a <c>[Replicated]</c> struct: a
/// hand-written codec, a message, the numbers of an enum or a constant the wire carries, a method
/// that writes or reads a message (docs/architecture.md §Протокол). The generator hashes its tokens into the
/// assembly's <c>WireSchema.Hash</c>: any edit of it but comments and spacing changes the schema
/// hash, so two builds that would read each other wrongly never talk.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Method | AttributeTargets.Field, Inherited = false)]
public sealed class WireFormatAttribute : Attribute
{
}

/// <summary>The schema hash a process says in Hello: the hashes of its assemblies' sides together.</summary>
public static class SchemaHash
{
    /// <summary>FNV-1a 64 over the parts in their order, each as eight bytes, little-endian.</summary>
    public static ulong Combine(params ReadOnlySpan<ulong> parts)
    {
        var hash = 0xCBF29CE484222325UL;
        foreach (var part in parts)
        {
            for (var shift = 0; shift < 64; shift += 8)
            {
                hash = (hash ^ (byte)(part >> shift)) * 0x100000001B3UL;
            }
        }

        return hash;
    }
}
