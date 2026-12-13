using System.Collections.Frozen;
using System.Globalization;

namespace Reclave.Engine;

/// <summary>
/// Раскладка и настройки геймпада — свои у ремейка (decisions.md 70): экран BINDINGS оригинала
/// назначает только клавиатуру и мышь (<c>GW:1002FFE0</c> отбрасывает коды <c>JOY*</c> 0x80…0xBF).
/// Назначения пада хранятся отдельно от клавиатурных, ключами <c>REMAKE_PAD_&lt;действие&gt;</c>.
/// </summary>
public sealed partial class PlayerPreferences
{
    /// <summary>Кнопки пада, которые можно назначить. Start и Back заняты меню и паузой, ходьба — левым стиком.</summary>
    public static readonly FrozenSet<string> PadButtons = new[]
    {
        "PAD_A", "PAD_B", "PAD_X", "PAD_Y", "PAD_LB", "PAD_RB", "PAD_LT", "PAD_RT", "PAD_LS", "PAD_RS",
        "PAD_DPADUP", "PAD_DPADDOWN", "PAD_DPADLEFT", "PAD_DPADRIGHT",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    // Прежняя фиксированная раскладка DesktopGamePad стала раскладкой по умолчанию.
    private static readonly FrozenDictionary<string, string> DefaultPadBindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["KB_JUMP"] = "PAD_A", ["KB_CROUCH"] = "PAD_B", ["KB_WEAPON_USE"] = "PAD_RT", ["KB_ITEM_USE"] = "PAD_LT",
        ["KB_DRINK_POTION"] = "PAD_X", ["KB_CYCLECAMERA"] = "PAD_Y", ["KB_WEAPON_NEXT"] = "PAD_RB", ["KB_WEAPON_PREV"] = "PAD_LB",
        ["KB_ITEM_NEXT"] = "PAD_DPADRIGHT", ["KB_ITEM_PREV"] = "PAD_DPADLEFT",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, string> _padBindings = new(DefaultPadBindings, StringComparer.OrdinalIgnoreCase);

    public const int DefaultPadLookSpeed = 10, DefaultPadDeadZone = 5;

    /// <summary>Скорость обзора правым стиком, 1–20 (REMAKE_PADLOOKSPEED); 10 — прежние 1500 единиц в секунду.</summary>
    public int PadLookSpeed { get; private set; } = DefaultPadLookSpeed;

    /// <summary>Инверсия вертикали правого стика (REMAKE_PADINVERTY), отдельно от мыши.</summary>
    public bool PadInvertY { get; set; }

    /// <summary>Мёртвая зона стиков, 0–10 шагами по 0,05 (REMAKE_PADDEADZONE); 5 — около зоны XInput.</summary>
    public int PadDeadZone { get; private set; } = DefaultPadDeadZone;

    public float PadDeadZoneFraction => PadDeadZone * .05f;

    /// <summary>Действия ходьбы назначаются только клавиатуре: пад ходит левым стиком.</summary>
    public static bool PadBindable(string action) => DefaultPadBindings.ContainsKey(action);

    public string PadBinding(string action) => _padBindings.TryGetValue(action, out var button) ? button : "";

    /// <summary>Как <see cref="SetBinding"/>: та же кнопка снимается с прежнего действия.</summary>
    public void SetPadBinding(string action, string button)
    {
        if (!PadBindable(action)) { throw new ArgumentException("Это действие не назначается геймпаду.", nameof(action)); }
        button = button.Trim().ToUpperInvariant();
        if (button.Length > 0 && !PadButtons.Contains(button)) { throw new ArgumentException("Недопустимая кнопка геймпада.", nameof(button)); }
        foreach (var other in _padBindings.Keys.ToArray())
        {
            if (!other.Equals(action, StringComparison.OrdinalIgnoreCase) && button.Length > 0 && _padBindings[other].Equals(button, StringComparison.OrdinalIgnoreCase))
            { _padBindings[other] = ""; }
        }
        _padBindings[action] = button;
    }

    private void ResetPadBindings()
    {
        foreach (var pair in DefaultPadBindings) { _padBindings[pair.Key] = pair.Value; }
    }

    private IEnumerable<string> PadLines() => _padBindings.OrderBy(pair => pair.Key, StringComparer.Ordinal)
        .Select(pair => "REMAKE_PAD_" + pair.Key + "=" + pair.Value)
        .Append("REMAKE_PADLOOKSPEED=" + PadLookSpeed.ToString(CultureInfo.InvariantCulture))
        .Append("REMAKE_PADINVERTY=" + (PadInvertY ? "1" : "0"))
        .Append("REMAKE_PADDEADZONE=" + PadDeadZone.ToString(CultureInfo.InvariantCulture));

    // True when the line belongs to the pad; an unreadable value keeps the default.
    private bool ReadPad(string name, string contents)
    {
        if (name.StartsWith("REMAKE_PAD_", StringComparison.Ordinal))
        {
            var action = name["REMAKE_PAD_".Length..];
            if (PadBindable(action) && (contents.Length == 0 || PadButtons.Contains(contents))) { SetPadBinding(action, contents); }
            return true;
        }
        if (name is not ("REMAKE_PADLOOKSPEED" or "REMAKE_PADINVERTY" or "REMAKE_PADDEADZONE")) { return false; }
        if (!int.TryParse(contents, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) { return true; }
        switch (name)
        {
            case "REMAKE_PADLOOKSPEED": PadLookSpeed = Math.Clamp(value, 1, 20); break;
            case "REMAKE_PADINVERTY": PadInvertY = value != 0; break;
            default: PadDeadZone = Math.Clamp(value, 0, 10); break;
        }
        return true;
    }

    private int PadOptionValue(int id) => id switch
    {
        33 => PadLookSpeed, 34 => PadInvertY ? 1 : 0, 35 => PadDeadZone,
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    private void SetPadOption(int id, int value)
    {
        switch (id)
        {
            case 33: PadLookSpeed = Math.Clamp(value, 1, 20); break;
            case 34: PadInvertY = value > 0; break;
            case 35: PadDeadZone = Math.Clamp(value, 0, 10); break;
            default: throw new ArgumentOutOfRangeException(nameof(id));
        }
    }
}
