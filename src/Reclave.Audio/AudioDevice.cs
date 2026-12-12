using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Audio;

namespace Reclave.Audio;

/// <summary>Восстановление общего контекста MonoGame; вызывается только потоком хоста.</summary>
public sealed unsafe class AudioDevice : IDisposable
{
    private const int Connected = 0x313, DefaultDevice = 0x1012, SourceState = 0x1010,
        Playing = 0x1012, Paused = 0x1013, SampleOffset = 0x1025;
    private readonly nint _library;
    private readonly delegate* unmanaged[Cdecl]<nint> _currentContext;
    private readonly delegate* unmanaged[Cdecl]<nint, byte> _makeCurrent;
    private readonly delegate* unmanaged[Cdecl]<nint, nint> _contextDevice;
    private readonly delegate* unmanaged[Cdecl]<nint, int, int, int*, void> _getInteger;
    private readonly delegate* unmanaged[Cdecl]<nint, int, nint> _getString;
    private readonly delegate* unmanaged[Cdecl]<nint, nint, nint, byte> _reopen;
    private readonly delegate* unmanaged[Cdecl]<int, int, int*, void> _getSource;
    private readonly delegate* unmanaged[Cdecl]<int, int, int, void> _setSource;
    private readonly delegate* unmanaged[Cdecl]<int, void> _playSource;
    private readonly delegate* unmanaged[Cdecl]<int> _getError;
    private readonly Dictionary<SoundEffectInstance, (int State, int Offset)> _voices = [];
    private readonly List<SoundEffectInstance> _deadVoices = [];
    private long _retryAfter;
    // The system's output when the device was last heard; null until then.
    private string? _default;
    private bool _disposed;
    private bool _noDeviceLogged;
    private nint _knownContext;
    public bool Available { get; private set; }
    public int Recoveries { get; private set; }
    public int Attempts { get; private set; }
    internal int TrackedVoices => _voices.Count;

    /// <summary>The OpenAL state and sample offset <see cref="Capture"/> took of a tracked voice.</summary>
    internal (int State, int Offset) SnapshotOf(SoundEffectInstance voice) => _voices.GetValueOrDefault(voice);
    public Action<string>? Log { get; set; }

    public AudioDevice()
    {
        var name = OperatingSystem.IsWindows() ? "openal.dll" : OperatingSystem.IsMacOS() ? "libopenal.dylib" : "libopenal.so";
        var rid = OperatingSystem.IsMacOS() ? "osx" : RuntimeInformation.RuntimeIdentifier;
        foreach (var path in new[] { Path.Combine(AppContext.BaseDirectory, name), Path.Combine(AppContext.BaseDirectory, "runtimes", rid, "native", name), name })
        { if (NativeLibrary.TryLoad(path, out _library)) { break; } }
        if (_library == 0 && OperatingSystem.IsLinux()) { NativeLibrary.TryLoad("libopenal.so.1", out _library); }
        if (_library == 0) { return; }
        _currentContext = (delegate* unmanaged[Cdecl]<nint>)Export("alcGetCurrentContext");
        _makeCurrent = (delegate* unmanaged[Cdecl]<nint, byte>)Export("alcMakeContextCurrent");
        _contextDevice = (delegate* unmanaged[Cdecl]<nint, nint>)Export("alcGetContextsDevice");
        _getInteger = (delegate* unmanaged[Cdecl]<nint, int, int, int*, void>)Export("alcGetIntegerv");
        _getString = (delegate* unmanaged[Cdecl]<nint, int, nint>)Export("alcGetString");
        var getProc = (delegate* unmanaged[Cdecl]<nint, byte*, nint>)Export("alcGetProcAddress");
        fixed (byte* extension = "alcReopenDeviceSOFT\0"u8)
        { _reopen = (delegate* unmanaged[Cdecl]<nint, nint, nint, byte>)getProc(0, extension); }
        _getSource = (delegate* unmanaged[Cdecl]<int, int, int*, void>)Export("alGetSourcei");
        _setSource = (delegate* unmanaged[Cdecl]<int, int, int, void>)Export("alSourcei");
        _playSource = (delegate* unmanaged[Cdecl]<int, void>)Export("alSourcePlay");
        _getError = (delegate* unmanaged[Cdecl]<int>)Export("alGetError");
    }

    private nint Export(string name) => NativeLibrary.GetExport(_library, name);

    private nint CurrentContext()
    {
        var context = _currentContext();
        // Финализатор неудачного OpenALSoundController может снять уже восстановленный
        // контекст. Сам живой контекст по-прежнему принадлежит MonoGame.
        if (context == 0 && _knownContext != 0 && _makeCurrent(_knownContext) != 0) { context = _knownContext; }
        if (context != 0) { _knownContext = context; }
        return context;
    }

    /// <summary>Потеря проверяется каждый кадр; повтор и смена системного выхода — раз в секунду.</summary>
    public bool Update()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_library == 0) { return Available = false; }
        var context = CurrentContext();
        var device = context == 0 ? 0 : _contextDevice(context);
        var connected = 0;
        if (device != 0) { _getInteger(device, Connected, 1, &connected); }
        var wasAvailable = Available;
        if (connected == 0)
        {
            Available = false;
            if (wasAvailable) { Log?.Invoke("Audio: устройство потеряно."); }
        }
        var now = Stopwatch.GetTimestamp();
        if (!RetryDue(now, _retryAfter)) { return Available; }
        _retryAfter = now + Stopwatch.Frequency;
        var nextDefault = Marshal.PtrToStringUTF8(_getString(0, DefaultDevice)) ?? "";
        if (device == 0)
        {
            if (!TryInitialize(InitializeMonoGame)) { return false; }
            context = CurrentContext();
            device = context == 0 ? 0 : _contextDevice(context);
            if (device != 0) { _getInteger(device, Connected, 1, &connected); }
        }
        else if (NeedsReopen(connected != 0, _default, nextDefault))
        {
            Attempts++;
            if (!Reopen()) { return Available; }
            _getInteger(device, Connected, 1, &connected);
        }
        Available = connected != 0;
        if (Available)
        {
            HearDevice();
            _default = nextDefault;
            if (!wasAvailable) { Log?.Invoke("Audio: устройство доступно; выход " + _default + "."); }
        }
        return Available;
    }

    // ReviewV4 #247, ReviewV6 #287 (#247 rest): the no-device branch of Update, the MonoGame
    // call passed in so the tests can drive an outage on any machine. A permanently missing
    // device repeats this every second - the outage is logged once, not on every retry.
    internal bool TryInitialize(Action initialize)
    {
        Attempts++;
        try
        {
            initialize();
            return true;
        }
        catch (NoAudioHardwareException error)
        {
            if (NoteOutage()) { Log?.Invoke("Audio: нет устройства, повтор через секунду: " + error.Message); }
            return false;
        }
    }

    // ReviewV9 I9-6: the first second knew no output yet, took the system's for a new one and reopened a
    // healthy device, with «output restored» in the log. An output known before and another now is a change.
    internal static bool NeedsReopen(bool connected, string? known, string next) => !connected || (known is not null && next != known);

    // ReviewV6 #287 (#247 rest): the retry gate and the log-once outage latch as
    // decisions the tests can drive without an audio device in the machine.
    internal static bool RetryDue(long now, long retryAfter) => now >= retryAfter;

    // True (once) when an outage starts: the caller logs it; later retries stay silent.
    internal bool NoteOutage()
    {
        if (_noDeviceLogged) { return false; }
        _noDeviceLogged = true;
        return true;
    }

    // A device that answers again rearms the outage log.
    internal void HearDevice() => _noDeviceLogged = false;

    internal bool Reopen(string? target = null)
    {
        if (_reopen == null) { Log?.Invoke("Audio: ALC_SOFT_reopen_device недоступно."); return false; }
        var context = CurrentContext();
        if (context == 0) { return false; }
        var device = _contextDevice(context);
        var name = target is null ? null : System.Text.Encoding.UTF8.GetBytes(target + '\0');
        fixed (byte* pointer = name)
        {
            if (_reopen(device, (nint)pointer, 0) == 0) { return false; }
        }
        int connected;
        _getInteger(device, Connected, 1, &connected);
        Available = connected != 0;
        if (!Available) { return false; }
        RestoreSources(); Recoveries++;
        Log?.Invoke($"Audio: выход восстановлен, цикл {Recoveries}.");
        return true;
    }

    // Привязка к MonoGame 3.8.6.1: единственный закрытый флаг. Только FailedToInitialized ->
    // NotInitialized; живой контроллер/пулы/контекст не уничтожаются. Поле сохраняется для AOT.
    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicFields, typeof(SoundEffect))]
    private static void InitializeMonoGame()
    {
        var state = typeof(SoundEffect).GetField("_systemState", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Изменился контракт аудио MonoGame 3.8.6.1.");
        if (Convert.ToInt32(state.GetValue(null), System.Globalization.CultureInfo.InvariantCulture) == 2)
        { state.SetValue(null, Enum.ToObject(state.FieldType, 0)); }
        SoundEffect.Initialize();
    }

    public void Track(SoundEffectInstance voice) => _voices.TryAdd(voice, default);
    public void Forget(SoundEffectInstance voice) => _voices.Remove(voice);

    /// <summary>Снимок после подачи PCM; завершённые/удалённые голоса никогда не воскрешаются.</summary>
    public void Capture()
    {
        if (!Available) { return; }
        var context = CurrentContext();
        var connected = 0;
        if (context != 0) { _getInteger(_contextDevice(context), Connected, 1, &connected); }
        if (connected == 0) { Available = false; return; }
        // ReviewV2 №151: удаление мёртвых голосов без Keys.ToArray() на кадр.
        _deadVoices.Clear();
        foreach (var voice in _voices.Keys) { if (voice.IsDisposed) { _deadVoices.Add(voice); } }
        foreach (var voice in _deadVoices) { _voices.Remove(voice); }
        foreach (var voice in _voices.Keys)
        {
            if (voice.IsDisposed) { continue; }
            if (!HasSource(voice)) { _voices[voice] = default; continue; }
            int state, offset;
            _getSource(SourceId(voice), SourceState, &state);
            _getSource(SourceId(voice), SampleOffset, &offset);
            _voices[voice] = (state, offset);
        }
    }

    private void RestoreSources()
    {
        foreach (var (voice, snapshot) in _voices)
        {
            if (voice.IsDisposed || snapshot.State is not (Playing or Paused)) { continue; }
            var source = SourceId(voice);
            var state = 0;
            if (HasSource(voice)) { _getSource(source, SourceState, &state); }
            // Смена исправного выхода не останавливает источники.
            if (state is Playing or Paused) { continue; }
            if (voice is DynamicSoundEffectInstance dynamic)
            {
                // Dispatcher мог освободить обработанные буферы. Следующая SubmitBuffer
                // продолжит оставшийся декодер; старую речь/музыку заново не декодируем.
                if (dynamic.PendingBufferCount == 0) { continue; }
                _playSource(source);
            }
            else
            {
                // Dispatcher освобождает статический source при disconnect. Play снова
                // регистрирует тот же экземпляр в пуле, сохраняя его SoundEffect/PCM.
                voice.Play();
                source = SourceId(voice);
                _setSource(source, SampleOffset, snapshot.Offset);
            }
            if (snapshot.State == Paused) { voice.Pause(); }
            var error = _getError();
            if (error != 0) { Log?.Invoke($"Audio: восстановление источника: OpenAL 0x{error:X}."); }
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "SourceId")]
    private static extern ref int SourceId(SoundEffectInstance voice);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "HasSourceId")]
    private static extern ref bool HasSource(SoundEffectInstance voice);

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _voices.Clear();
        if (_library != 0) { NativeLibrary.Free(_library); }
        // Контекст принадлежит MonoGame, здесь он не закрывается.
    }
}
