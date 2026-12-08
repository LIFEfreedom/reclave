using System.Numerics;
using Reclave.Engine;

namespace Reclave.Game.Server.AI;

/// <summary>Первый захват выигрывает; команды собираются в обычный кадр персонажа.</summary>
public sealed class AiDevices
{
    internal CharacterObject? Owner { private get; init; }
    internal float AbsoluteYaw { get; private set; } = float.MaxValue;
    private readonly ControlFrame _frame = new();
    private readonly int[] _held = new int[8];
    private readonly string[] _owners = new string[8];
    internal string Context { get; set; } = "impulse";
    private readonly ControlRecord?[] _items = new ControlRecord?[2];
    private byte _occupied;
    private Vector2 _look;
    private Vector3 _move;
    private bool _jump;
    private bool _crouch;
    private readonly bool[] _pressed = new bool[2];
    private int? _sound, _pendingSound;
    private int? _animation;

    public bool SoundFree => (_occupied & (1 << 3)) == 0;
    public bool AnimationFree => (_occupied & (1 << 7)) == 0;
    public bool LookFree => (_occupied & 1) == 0;
    public bool MoveFree => (_occupied & 2) == 0;
    public bool ItemFree(int inventory) => (_occupied & (1 << (inventory + 4))) == 0;
    public float Yaw => _look.Y;
    public float Pitch => _look.X;
    internal Vector3 MoveValue => _move;
    public int? Sound => _sound;
    public int? Animation => _animation;
    public bool SoundStarted { get; private set; }
    public bool AnimationStarted { get; private set; }

    public void BeginTick()
    {
        SoundStarted = AnimationStarted = false;
        for (var i = 0; i < _held.Length; i++)
        { if (_held[i] > 0) { _held[i]--; } if (_held[i] == 0) { _occupied &= (byte)~(1 << i); _owners[i] = ""; } }
        Context = "impulse";
        _look = Vector2.Zero;
        AbsoluteYaw = float.MaxValue;
        _move = Vector3.Zero;
        _jump = false;
        if ((_occupied & (1 << 6)) == 0) { _crouch = false; }
        if ((_occupied & (1 << 3)) == 0) { _sound = null; }
        if ((_occupied & (1 << 7)) == 0) { _animation = null; }
        for (var i = 0; i < 2; i++)
        { if ((_occupied & (1 << (i + 4))) == 0) { _items[i] = null; _pressed[i] = false; } }
    }

    public bool Look(float pitch, float yaw)
    {
        if (!float.IsFinite(pitch) || !float.IsFinite(yaw)) { throw new ArgumentOutOfRangeException(nameof(pitch)); }
        if (!Take(0)) { return false; }
        _look = new(pitch, yaw); AbsoluteYaw = (Owner?.Motion.Look.Z ?? 0) + yaw; return true;
    }
    public bool Move(Vector3 value)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        { throw new ArgumentOutOfRangeException(nameof(value)); }
        if (!Take(1)) { return false; }
        _move = value; return true;
    }
    public bool Jump() { if (!Take(2)) { return false; } _jump = true; return true; }
    public bool Stance(bool crouch, int ticks = 1)
    { if (!Take(6, ticks)) { return false; } _crouch = crouch; return true; }
    public bool PlaySound(int sound, int ticks = 1)
    { if (!Take(3, ticks)) { return false; } _sound = _pendingSound = sound; SoundStarted = true; return true; }
    public int? ConsumeSound() { var sound = _pendingSound; _pendingSound = null; return sound; }
    public bool PlayAnimation(int animation, int ticks = 1)
    { if (!Take(7, ticks)) { return false; } _animation = animation; AnimationStarted = true; return true; }
    internal void ResetAnimation()
    {
        _held[7] = 0; _occupied &= unchecked((byte)~(1 << 7)); _owners[7] = "";
        _animation = null; AnimationStarted = false;
    }
    public bool Item(int inventory, ControlRecord? command, bool pressed, int ticks = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inventory);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(inventory, 1);
        if (!Take(inventory + 4, ticks)) { return false; }
        _items[inventory] = command; _pressed[inventory] = pressed; return true;
    }

    /// <summary>Стоянка требует явного Move(Zero): отсутствие записи сохраняет ввод прошлого кадра.</summary>
    public ControlFrame BuildFrame(bool moveEnabled = true)
    {
        _frame.Clear();
        if ((_occupied & 1) != 0)
        {
            var pitch = checked((long)(_look.X * 65536d));
            var yaw = checked((long)(_look.Y * 65536d));
            if (pitch == 0 && yaw == 0) { Add(ControlRecord.Look(0, 0, 0)); }
            while (pitch != 0 || yaw != 0)
            {
                var p = (short)Math.Clamp(pitch, short.MinValue, short.MaxValue);
                var y = (short)Math.Clamp(yaw, short.MinValue, short.MaxValue);
                Add(ControlRecord.Look(0, p, y)); pitch -= p; yaw -= y;
            }
        }
        if (!moveEnabled) { Add(ControlRecord.Move(0, 0, 0)); }
        else if ((_occupied & 2) != 0) { Add(ControlRecord.Move(Scale(_move.X), Scale(_move.Y), Scale(_move.Z))); }
        foreach (var item in _items) { if (item is { } record) { Add(record); } }
        var buttons = (_jump ? ControlButtons.Jump : 0) | (_crouch ? ControlButtons.Crouch : 0)
            | (_pressed[0] ? ControlButtons.Attack : 0) | (_pressed[1] ? ControlButtons.Attack2 : 0);
        Add(ControlRecord.Buttons(buttons));
        return _frame;
    }

    internal void ResetItem(int inventory)
    {
        _held[inventory + 4] = 0; _occupied &= (byte)~(1 << (inventory + 4));
        _owners[inventory + 4] = "";
        _items[inventory] = null; _pressed[inventory] = false;
    }

    // GC:100AD750, импульс 22: защёлка устройства стойки, а не сценарный приказ.
    public void ToggleStance()
    {
        var crouch = (_occupied & (1 << 6)) == 0;
        _held[6] = crouch ? -1 : 0; _crouch = crouch;
        _owners[6] = crouch ? "impulse:22" : "";
        if (crouch) { _occupied |= 1 << 6; } else { _occupied &= unchecked((byte)~(1 << 6)); }
    }

    public void Reset(bool preserveStance = false)
    {
        var latched = preserveStance && _held[6] == -1;
        Array.Clear(_held); Array.Clear(_owners); _occupied = 0; _pendingSound = null; BeginTick(); _frame.Clear();
        if (latched) { ToggleStance(); }
    }
    internal void WriteDiagnostics(BinaryWriter writer)
    {
        writer.Write(_occupied); foreach (var ticks in _held) { writer.Write(ticks); }
        foreach (var owner in _owners) { writer.Write(owner ?? ""); }
        writer.Write(_look.X); writer.Write(_look.Y); writer.Write(AbsoluteYaw); AiCore.WritePoint(writer, _move);
        writer.Write(_jump); writer.Write(_crouch); writer.Write(_pressed[0]); writer.Write(_pressed[1]);
        writer.Write(_pendingSound ?? -1); writer.Write(_sound ?? -1); writer.Write(_animation ?? -1); writer.Write(SoundStarted); writer.Write(AnimationStarted);
        foreach (var item in _items)
        {
            writer.Write(item is not null);
            if (item is { } record)
            { writer.Write((byte)record.Type); writer.Write(record.Time); writer.Write(record.Number); writer.Write(record.Size); writer.Write(record.DataArray()); }
        }
    }
    private bool Take(int device, int ticks = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticks);
        var mask = (byte)(1 << device);
        if ((_occupied & mask) != 0) { return false; }
        _occupied |= mask; _held[device] = ticks; _owners[device] = Context; return true;
    }
    internal void WriteDiagnostics(TextWriter writer)
    {
        string[] names = ["look", "move", "jump", "sound", "weapon", "item", "stance", "animation"];
        for (var i = 0; i < names.Length; i++)
        { if ((_occupied & (1 << i)) != 0) { writer.WriteLine($"  {names[i]}: {_owners[i]}, hold={_held[i]}"); } }
        writer.WriteLine($"  command: move={_move}, look={_look}, jump={_jump}, crouch={_crouch}, attack={_pressed[0]}");
    }
    private void Add(ControlRecord record)
    {
        record.Time = 1;
        if (!_frame.TryAdd(record)) { throw new InvalidOperationException("Кадр ИИ превышает ControlFrame.MaxBytes."); }
    }
    private static short Scale(float value)
    {
        var scaled = value * 256d;
        if (scaled < short.MinValue || scaled > short.MaxValue) { throw new ArgumentOutOfRangeException(nameof(value)); }
        return (short)scaled;
    }
}
