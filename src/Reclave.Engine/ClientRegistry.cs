using System.Globalization;
using System.Numerics;
using Reclave.Formats.Registry;
using Reclave.Protocol;

namespace Reclave.Engine;

/// <summary>
/// A client's registry (the original's NETREG channels: the server's per-client registry and the
/// client's +748; analysis/engine/network.md, docs/architecture.md §Сервер, «Реестр клиента»): ten
/// trees of keys the server writes for one client and the client reads — windows, HUD, the objects
/// of the player and of the game, the campaign, the scoreboard. A channel that changed goes whole in
/// the next RegistryDelta; the server sends them every fourth tick. Channel 0 carries
/// <see cref="PlayerObject"/> and <see cref="GameObject"/> (GameWorld.dll 100B9460).
/// </summary>
[WireFormat]
public sealed class ClientRegistry
{
    /// <summary>Channels of a client's registry.</summary>
    public const int Channels = 10;

    /// <summary>The channel of the player's and the game's objects.</summary>
    public const int Main = 0;

    public const int Scoreboard = 4;

    /// <summary>The index of the client's own object (its character).</summary>
    public const string PlayerObject = "PLAYEROBJ";

    /// <summary>The index of the game object.</summary>
    public const string GameObject = "GAMEOBJ";

    public const string ForceCameraTarget = "FORCECAMERATARGET";
    public const string ForceCameraGeneration = "FORCECAMERAGENERATION";
    public const string WindowCameraTarget = "WINDOWCAMERATARGET";
    public const string WindowCameraGeneration = "WINDOWCAMERAGENERATION";
    public const string WindowCameraMatrix = "WINDOWCAMERAMATRIX";

    private const int MaxDepth = 32;

    private readonly RegistryNode[] _channels = [.. Enumerable.Range(0, Channels).Select(_ => new RegistryNode("", ""))];
    private readonly int[] _versions = new int[Channels];

    /// <summary>A channel's tree; after changing it by hand, call <see cref="Touch"/>.</summary>
    public RegistryNode Channel(int channel) => _channels[channel];

    /// <summary>How many times the channel changed.</summary>
    public int Version(int channel) => _versions[channel];

    /// <summary>Marks a channel changed.</summary>
    public void Touch(int channel) => _versions[channel]++;

    /// <summary>Sets a key of a channel; a new value marks it changed.</summary>
    public void Set(int channel, string key, string value)
    {
        if (_channels[channel].GetValue(key) == value)
        {
            return;
        }

        _channels[channel].SetValue(key, value);
        Touch(channel);
    }

    public void Set(int channel, string key, int value) => Set(channel, key, value.ToString(CultureInfo.InvariantCulture));

    public string? Get(int channel, string key) => _channels[channel].GetValue(key);

    /// <summary>A key as an integer (CStr::Val_int), <paramref name="fallback"/> when it is missing.</summary>
    public int GetInt(int channel, string key, int fallback = 0) => Get(channel, key) is { } value ? KeyFlags.Number(value) : fallback;

    /// <summary>Empties every channel: the keys belong to a game object the server no longer has.</summary>
    public void Clear()
    {
        for (var channel = 0; channel < Channels; channel++)
        {
            if (_channels[channel].Children.Count == 0) { continue; }
            _channels[channel] = new RegistryNode("", "");
            Touch(channel);
        }
    }

    /// <summary>Камера результата переживает удаление Info_Intermission и приходит позднему клиенту.</summary>
    public void SetWindowCamera(Matrix4x4? matrix) => Set(Main, WindowCameraMatrix, matrix is { } m
        ? FormattableString.Invariant($"{m.M11:R} {m.M12:R} {m.M13:R} {m.M14:R} {m.M21:R} {m.M22:R} {m.M23:R} {m.M24:R} {m.M31:R} {m.M32:R} {m.M33:R} {m.M34:R} {m.M41:R} {m.M42:R} {m.M43:R} {m.M44:R}") : "");

    public bool TryGetWindowCamera(out Matrix4x4 matrix)
    {
        matrix = default;
        var words = Get(Main, WindowCameraMatrix)?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words is not { Length: 16 }) { return false; }
        Span<float> values = stackalloc float[16];
        for (var i = 0; i < values.Length; i++)
        {
            if (!float.TryParse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])
                || !float.IsFinite(values[i])) { return false; }
        }
        matrix = new Matrix4x4(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7],
            values[8], values[9], values[10], values[11], values[12], values[13], values[14], values[15]);
        return true;
    }

    /// <summary>Writes a channel whole: its number and its tree.</summary>
    public void WriteChannel(ref NetWriter writer, int channel)
    {
        writer.WriteByte((byte)channel);
        WriteNode(ref writer, _channels[channel]);
    }

    /// <summary>Takes a channel <see cref="WriteChannel"/> wrote in place of the one it has.</summary>
    public void ReadChannel(ref NetReader reader)
    {
        var channel = reader.ReadByte();
        if (channel >= Channels)
        {
            throw new ProtocolException($"Registry channel {channel}.");
        }

        _channels[channel] = ReadNode(ref reader, 0);
        Touch(channel);
    }

    private static void WriteNode(ref NetWriter writer, RegistryNode node)
    {
        writer.WriteString(node.Key);
        writer.WriteString(node.Value);
        writer.WriteVarUInt32((uint)node.Children.Count);
        foreach (var child in node.Children)
        {
            WriteNode(ref writer, child);
        }
    }

    private static RegistryNode ReadNode(ref NetReader reader, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new ProtocolException("The registry is too deep.");
        }

        var node = new RegistryNode(reader.ReadString(), reader.ReadString());
        var count = reader.ReadVarUInt32();
        for (var i = 0u; i < count; i++)
        {
            node.Add(ReadNode(ref reader, depth + 1));
        }

        return node;
    }
}
