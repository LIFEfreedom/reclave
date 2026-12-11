using System.Globalization;
using System.Text;

namespace Reclave.Engine.Server;

/// <summary>
/// What the server takes from a client (docs/architecture.md §Сервер, «Ввод от клиентов»;
/// the stage 4 network plan, step 5): the sizes of its messages, how often it may talk, the shape
/// of its control records and the values of its variables. A message that breaks a size or a shape is
/// a protocol error and closes that session alone — the server and the other clients go on; what is
/// only too often, or a cheat without leave, is dropped with a word to the client.
/// </summary>
public static class ClientRules
{
    /// <summary>Bytes of one transport message from a client. The host's UDP listener refuses a longer
    /// one already in the transport (LiteNetLibOptions.MaxIncomingMessage, #23).</summary>
    public const int MaxMessage = 64 * 1024;

    /// <summary>Bytes of Hello's data.</summary>
    public const int MaxHello = 4096;

    /// <summary>Characters of a chat line or an rcon command.</summary>
    public const int MaxText = 256;

    /// <summary>Records of one Controls message.</summary>
    public const int MaxControls = 256;

    /// <summary>Characters of NAME.</summary>
    public const int MaxName = 32;

    /// <summary>Characters of a client's build tag kept in the log.</summary>
    public const int MaxBuild = 64;

    /// <summary>Characters of a variable's name and of its value.</summary>
    public const int MaxKey = 32;

    public const int MaxValue = 256;

    /// <summary>Variables a client may have; a new name past them is dropped.</summary>
    public const int MaxVariables = 64;

    /// <summary>
    /// Chat lines, rcon commands and variable messages a client may send at once; one more comes back
    /// every <see cref="TextTicks"/> ticks.
    /// </summary>
    public const int TextBurst = 8;

    public const int TextTicks = 10;

    /// <summary>
    /// Game commands (the equipment screen's buys, sales and heroes, the readiness, the arena's menus) a
    /// guest may send at once; one more comes back every <see cref="GameCommandTicks"/> ticks, ten a
    /// second: faster than a hand presses, for the window shows what was pressed and a dropped command
    /// leaves the hero with another item (docs/decisions.md 63). The host's own session has no limit.
    /// </summary>
    public const int GameCommandBurst = 40;

    public const int GameCommandTicks = 2;

    /// <summary>RATE at most, bytes a second.</summary>
    public const int MaxRate = 10_000_000;

    /// <summary>The name of a client that gave none, or one of nothing printable.</summary>
    public const string DefaultName = "Player";

    /// <summary>Wrong rcon passwords from one address before it has to wait (#103).</summary>
    public const int RconFreeTries = 3;

    /// <summary>The first wait after <see cref="RconFreeTries"/>; each wrong password after it doubles it.</summary>
    public static readonly TimeSpan RconLock = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait for one address.</summary>
    public static readonly TimeSpan RconLockMax = TimeSpan.FromMinutes(5);

    /// <summary>How long an address's wrong passwords are remembered after its last one.</summary>
    public static readonly TimeSpan RconForget = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Whether an rcon password is the server's (#103), in time that tells nothing of how much of it
    /// matched or how long the server's is: both are hashed and the hashes compared in fixed time.
    /// </summary>
    public static bool SamePassword(string given, string expected)
    {
        Span<byte> givenHash = stackalloc byte[32];
        Span<byte> expectedHash = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(given), givenHash);
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(expected), expectedHash);
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(givenHash, expectedHash);
    }

    /// <summary>
    /// How long an address waits after its <paramref name="failures"/>-th wrong rcon password (#103):
    /// nothing for the first <see cref="RconFreeTries"/>, then <see cref="RconLock"/> doubling up to
    /// <see cref="RconLockMax"/>.
    /// </summary>
    public static TimeSpan RconWait(int failures)
    {
        if (failures <= RconFreeTries)
        {
            return TimeSpan.Zero;
        }

        var doublings = Math.Min(failures - RconFreeTries - 1, 30);
        var wait = RconLock * Math.Pow(2, doublings);
        return wait < RconLockMax ? wait : RconLockMax;
    }

    /// <summary>
    /// Why a control record is not a record of its type, or null (a protocol error, the session
    /// closes): the type must be known and the data as long as the type's — a command and up to three
    /// bytes, a button mask, three int16 of a look or a move, a move of at most a full step on each
    /// axis, three finite floats of a position; the GUI's and the cheats' strings up to the record's
    /// limit.
    /// </summary>
    public static string? Shape(in ControlRecord record)
    {
        var size = record.Size;
        var fits = record.Type switch
        {
            ControlType.Command => size is >= 1 and <= 4,
            ControlType.Buttons => size == 4,
            ControlType.Look => size == 6,
            ControlType.Move => size == 6 && Within(record.Int16(0)) && Within(record.Int16(2)) && Within(record.Int16(4)),
            ControlType.SetPosition => size == 12 && Finite(record, 0) && Finite(record, 4) && Finite(record, 8),
            ControlType.Summon or ControlType.Spawn or ControlType.ActivateItem or ControlType.DebugImpulse or ControlType.SaveGame => true,
            >= ControlType.GuiPrevious and <= ControlType.EquipCycleBackward => true,
            _ => false,
        };
        return fits ? null : string.Create(CultureInfo.InvariantCulture, $"A control record of type {(int)record.Type} with {size} bytes of data.");

        static bool Within(short value) => value is >= -256 and <= 256;
    }

    /// <summary>
    /// Whether a record is a cheat (analysis/gameplay/character.md §Кадр управления): summon,
    /// setposition, debugimpulse; the commands noclip, noclip2, physlog, giveall, rpgdump,
    /// selfsummon and the AI's debugging (100–107).
    /// </summary>
    public static bool IsCheat(in ControlRecord record) => record.Type switch
    {
        ControlType.Summon or ControlType.SetPosition or ControlType.DebugImpulse => true,
        ControlType.Command => record[0] is ControlCommands.Noclip or ControlCommands.Noclip2 or ControlCommands.PhysicsLog or ControlCommands.GiveAll
            or ControlCommands.RpgDump or ControlCommands.SelfSummon or (>= 100 and <= 107),
        _ => false,
    };

    /// <summary>
    /// Whether a record's number comes after the last one taken: ahead of it by less than half the
    /// numbers (they wrap at <see cref="ControlQueue.NoNumber"/>, which none has); a repeat or an old
    /// number does not. Anything follows nothing.
    /// </summary>
    public static bool Follows(int number, int last)
    {
        const int Numbers = ControlQueue.NoNumber;
        if (number >= Numbers)
        {
            return false;
        }

        if (last == ControlQueue.NoNumber)
        {
            return true;
        }

        var ahead = ((number - last) % Numbers + Numbers) % Numbers;
        return ahead is > 0 and < Numbers / 2;
    }

    /// <summary>
    /// Variables as the server keeps them: names of letters, digits and '_' up to <see cref="MaxKey"/>
    /// (others are dropped), values without control characters up to <see cref="MaxValue"/>; NAME of
    /// at most <see cref="MaxName"/> printable characters, <see cref="DefaultName"/> when nothing is
    /// left. MODEL is the game object's to judge, UPDATEDIVIDE and RATE are kept within their limits
    /// where they are read.
    /// </summary>
    public static List<KeyValuePair<string, string>> Clean(IEnumerable<KeyValuePair<string, string>> variables)
    {
        var clean = new List<KeyValuePair<string, string>>();
        foreach (var (key, value) in variables)
        {
            var name = key.Trim();
            if (name.Length is 0 or > MaxKey || !name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '_'))
            {
                continue;
            }

            var text = Printable(value, name.Equals("NAME", StringComparison.OrdinalIgnoreCase) ? MaxName : MaxValue);
            if (name.Equals("NAME", StringComparison.OrdinalIgnoreCase) && text.Length == 0)
            {
                text = DefaultName;
            }

            clean.Add(new KeyValuePair<string, string>(name, text));
        }

        return clean;
    }

    /// <summary>A RATE value within its limits, 0 for none.</summary>
    public static int Rate(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rate) ? Math.Clamp(rate, 0, MaxRate) : 0;

    /// <summary>
    /// The text without control and format characters, engine section markup or line and paragraph
    /// separators — no escapes for a terminal, no turned writing, no foreign size, color or
    /// localization keys —, trimmed, cut to <paramref name="limit"/> characters. A section sign
    /// that opens no markup renders literally in the engine, and stays.
    /// </summary>
    public static string Printable(string value, int limit)
    {
        // Control and format characters and the separators go first: one of them between a
        // section sign and its letter would otherwise be dropped only after the markup check
        // and join the two into live markup. Markup goes next, in one left-to-right pass:
        // dropping a sequence can put an emitted section sign next to the markup letter
        // that followed it, so after each removal the new boundary is collapsed too.
        var clean = new StringBuilder(value.Length);
        foreach (var letter in value)
        {
            if (letter is (char)8232 or (char)8233)
            {
                continue;
            }

            if (char.GetUnicodeCategory(letter) is not (UnicodeCategory.Control or UnicodeCategory.Format))
            {
                clean.Append(letter);
            }
        }

        var text = StripMarkup(clean.ToString());

        return (text.Length > limit ? text[..limit] : text).Trim();
    }

    private static string StripMarkup(string value)
    {
        // One left-to-right pass: markup is dropped as met, and dropping a sequence can put
        // an emitted section sign next to the markup letter that followed it, so after each
        // removal the new boundary is collapsed too. Every character is emitted and removed
        // at most once: linear time in the input length.
        var text = new StringBuilder(value.Length);
        var at = 0;
        while (at < value.Length)
        {
            if (value[at] == (char)167 && SkipMarkup(value, ref at))
            {
                CollapseBoundary(text, value, ref at);
                continue;
            }

            text.Append(value[at]);
            at++;
        }

        return text.ToString();
    }

    private static void CollapseBoundary(StringBuilder text, string value, ref int at)
    {
        // A removal completes only a sequence that reaches past it: a sequence is at most
        // five characters long, so its section sign is within the last four emitted ones.
        while (text.Length > 0)
        {
            var start = -1;
            for (var p = text.Length - 1; p >= 0 && p >= text.Length - 4; p--)
            {
                if (text[p] == (char)167)
                {
                    start = p;
                    break;
                }
            }

            if (start < 0 || !TrySkipBoundary(text, start, value, ref at))
            {
                return;
            }

            text.Length = start;
        }
    }

    private static bool TrySkipBoundary(StringBuilder text, int start, string value, ref int at)
    {
        // The same sequences SkipMarkup drops, starting at an emitted section sign: first
        // the emitted tail, then the input ahead. Bounds and shapes mirror SkipMarkup.
        var tail = text.Length - start - 1;
        // ReviewV5 N5-1: never a negative window — stackalloc of one overflows the stack and
        // kills the process, which no catch around the server tick can stop.
        var ahead = Math.Max(value.Length - at, 0);
        var length = Math.Min(tail + ahead, 4);
        Span<char> window = stackalloc char[length];
        for (var k = 0; k < length; k++)
        {
            window[k] = k < tail ? text[start + 1 + k] : value[at + (k - tail)];
        }

        int count;
        switch (length > 0 ? window[0] : '\0')
        {
            case 'C' when length >= 4 && ushort.TryParse(window.Slice(1, 3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _):
                count = 4;
                break;
            case 'Z' when length >= 3 && char.IsAsciiDigit(window[1]) && char.IsAsciiDigit(window[2])
                && (window[1] != '0' || window[2] != '0'):
                count = 3;
                break;
            case 'z' when length >= 3 && char.IsAsciiDigit(window[1]) && char.IsAsciiDigit(window[2]):
                count = 3;
                break;
            case 'c' or 'z':
                count = 1;
                break;
            case 'L':
            {
                // Like SkipMarkup the token runs to the next section sign or blank, however
                // far: the emitted tail holds at most three characters, the rest is ahead.
                // Position end past the tail is value[at + end - tail]; the stop stays (N5-1).
                var end = 1;
                while (end <= tail
                    ? end < length && window[end] != (char)167 && window[end] != ' '
                    : at + (end - tail) < value.Length && value[at + (end - tail)] != (char)167 && value[at + (end - tail)] != ' ')
                {
                    end++;
                }

                count = end;
                break;
            }
            case 'p' when length >= 2 && (char.IsAsciiDigit(window[1]) || window[1] == 'q'):
                count = 2;
                break;
            default:
                return false;
        }

        if (count > tail)
        {
            at += count - tail;
        }

        return true;
    }

    private static bool SkipMarkup(string value, ref int at)
    {
        // Mirrors FontLayout.Style and TextLocalization: the C/Z/z/c/L/p sequences the renderers
        // consume must never survive player text (names, chat, commands).
        if (at + 1 >= value.Length)
        {
            return false;
        }

        switch (value[at + 1])
        {
            case 'C' when at + 4 < value.Length && ushort.TryParse(value.AsSpan(at + 2, 3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _):
                at += 5;
                return true;
            case 'Z' when at + 3 < value.Length && char.IsAsciiDigit(value[at + 2]) && char.IsAsciiDigit(value[at + 3])
                && (value[at + 2] != '0' || value[at + 3] != '0'):
                at += 4;
                return true;
            case 'z' when at + 3 < value.Length && char.IsAsciiDigit(value[at + 2]) && char.IsAsciiDigit(value[at + 3]):
                at += 4;
                return true;
            case 'c' or 'z':
                at += 2;
                return true;
            case 'L':
                var end = at + 2;
                while (end < value.Length && value[end] != (char)167 && value[end] != ' ') { end++; }
                at = end;
                return true;
            case 'p' when at + 2 < value.Length && char.IsAsciiDigit(value[at + 2]):
            case 'p' when at + 2 < value.Length && value[at + 2] == 'q':
                at += 3;
                return true;
            default:
                return false;
        }
    }

    private static bool Finite(in ControlRecord record, int offset) =>
        float.IsFinite(BitConverter.Int32BitsToSingle((int)record.UInt32(offset)));
}
