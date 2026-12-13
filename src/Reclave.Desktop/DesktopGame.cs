using System.Globalization;
using System.IO;
using System.Reflection;
using Reclave.Audio;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Formats.Sounds;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Protocol;
using Reclave.Rendering;
using Reclave.Transport;
using Reclave.Transport.LiteNetLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Reclave.Diagnostics;

namespace Reclave.Desktop;

/// <summary>
/// The host (docs/architecture.md §Хост и кадр; the original's CGameContext): the one place that
/// has both the server and the client. It makes them, joins them with the in-memory queue and runs
/// them on one thread (Р11): the input's records go → the server receives → ticks → updates go out
/// → the client applies them and predicts → the frame from the camera of the character the client
/// plays (messages 32 and 36). The host touches the server only as its console does: to change the
/// world and to pause it. A free camera (F2) looks around without playing. With --host the server
/// also listens on UDP for other players; with --connect there is no server here, and the client
/// plays on another's over UDP. With --link the client's connection goes through a
/// <see cref="LinkConditioner"/>; a client over UDP or such a link applies updates by the
/// <see cref="NetworkClock"/>, as a client over a network does.
/// </summary>
internal sealed partial class DesktopGame : Microsoft.Xna.Framework.Game
{
    // The free camera starts this high above a player start.
    private const float EyeHeight = 56;


    // The near plane, and the far one of the free camera.
    private const float NearPlane = 4;
    private const float FreeFarPlane = 65536;

    // #26: a frame part longer than two frames of 60 Hz is logged as a stall.
    private const double StallMilliseconds = 1000 / 30.0;

    /// <summary>The schema hash this build says in Hello and asks of its clients (protocol 6).</summary>
    internal static readonly ulong Schema = SchemaHash.Combine(Reclave.Game.Server.WireSchema.Hash, Reclave.Game.Client.WireSchema.Hash);

    private readonly DesktopOptions _options;
    private readonly string _sbz1;
    private readonly List<string> _worlds;
    private readonly FreeCamera _camera = new();
    private readonly HostClock _clock = new();
    private readonly LocalClock _localClock = new();
    private bool _cutsceneSkipRequested;
    private readonly NetworkClock _networkClock = new();
    private readonly SceneSettings _settings;
    private bool _sceneSamplerMeasured;
    private readonly PlayerPreferences _preferences;
    private readonly string _preferencesPath;
    private readonly FrameMeter _meter = new();
    private readonly CampaignProgress? _initialCampaign;
    private CampaignWindow? _campaignWindow;
    private bool _scoreboardSaveCaptured, _scoreboardOutroCaptured, _scoreboardFailureCaptured;
    private FrontendWindow? _frontend;
    private BinkPlayback? _storybookMovie;
    private Reclave.Formats.Videos.StorybookData? _storybookData;
    private string _storybookId = "";
    private int _storybookScene;
    private readonly Dictionary<string, BinkPlayback> _menuVideos = new(StringComparer.OrdinalIgnoreCase);
    private MainMenuAnimation? _menuAnimation;
    private BindingsAnimation? _bindingsAnimation;
    private OptionsAnimation? _optionsAnimation;
    private LoadGameAnimation? _loadAnimation;
    private DifficultyAnimation? _difficultyAnimation;
    private NewGameAnimation? _newGameAnimation;
    private readonly Dictionary<string, int> _menuVideoVersions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<MenuVideo> _menuVideoFailures = [];
    private bool _menuVideoError;
    private BinkPlayback? _creditsMovie;
    private string _creditsMovieId = "";
    private string _creditsWindow = "";
    private string? _movieError;
    private TextLocalization? _movieText;
    private double _storybookSentAt = -1;
    private double _storybookOpenedAt;
    private CampaignSaveCatalog? _saveCatalog;
    private bool _menuPaused;
    private bool _menuCampaignPending;
    private int _menuCampaignVersion;
    private static readonly string? WindowVersion = ReadWindowVersion();

    /// <summary>Версия сборки для заголовка окна: номер плюс короткий хеш коммита.</summary>
    private static string? ReadWindowVersion()
    {
        var info = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(info)) { return null; }
        var plus = info.IndexOf('+');
        if (plus < 0) { return info.Trim(); }
        var hash = info[(plus + 1)..].Trim();
        return info[..plus].Trim() + "+" + hash[..Math.Min(7, hash.Length)];
    }
    private bool _subtitlesOff;
    private long _titleSecond = -1;
    private float _soundVolume = 1, _musicVolume = 0.7f;
    private readonly CampaignGuiRoute? _guiRoute;
    private CampaignPlayRoute? _playRoute;
    private int? _hudCaptureLine;
    private string? _routeCapture;
    private double _guiRouteDiagnosticAt;
    private readonly FrontendGuiRoute? _menuRoute;
    private string _world;
    private int _worldIndex;
    private ServerWorld? _server;
    private ServerNetwork? _network;
    private LiteNetLibConnector? _connector;
    private ClientWorld? _client;
    private ServerSession? _session;
    private ControlInput? _input;
    private SceneRenderer? _renderer;
    private RenderAllocMeter? _renderMeter;
    private DisplayColorCorrection? _displayColor;
    private SoundSystem? _sound;
    private KeyboardState _previousKeys;
    private bool _frontendWasActive;
    private MouseState _previousMouse;
    private GamePadState _pad, _previousPad;
    private readonly DesktopInputFocus _inputFocus = new();
    private bool _padReleaseRequired;
    private bool _paused;
    private bool _free;
    private bool _debugKeysWorked;
    private bool _captured;
    private string? _cameraWorld;
    private int _enteredTick = -1;
    private double _settleSeconds = -1;
    private bool _measured;
    private int _measureTick = -1, _measureAi, _measureProjectiles;
    private BossMeasureStand? _bossMeasure;
    private int _measureTicks, _measureBossActiveTicks, _measureBossAttackTicks, _measureBossActiveAttackTicks;
    private readonly List<string> _meleeTrace = [];
    private string _measureEnvironment = "";
    private double _now = 1;

    public DesktopGame(DesktopOptions options, string sbz1, List<string> worlds, string world, CampaignProgress? campaign = null)
    {
        _options = options;
        _initialCampaign = campaign;
        _guiRoute = options.GuiRoute is { } route ? new CampaignGuiRoute(route) : null;
        _menuRoute = options.MenuRoute is { } menuRoute ? new FrontendGuiRoute(menuRoute) : null;
        _sbz1 = sbz1;
        _worlds = worlds;
        _world = world;
        _worldIndex = worlds.FindIndex(name => string.Equals(name, world, StringComparison.OrdinalIgnoreCase));
        _preferencesPath = options.SettingsPath ?? Path.Combine(UserDirectory.Root, "User.cfg");
        _preferences = PlayerPreferences.Load(_preferencesPath, sbz1, Console.WriteLine);
        _soundVolume = _preferences.SoundVolume; _musicVolume = _preferences.MusicVolume;
        _settings = new SceneSettings { PortalCulling = options.PortalCulling, Sky = options.Sky, Fog = options.Fog, Lightmaps = options.Lightmaps, Wallmarks = _preferences.Wallmarks, Flares = _preferences.Flares, AllyHighlight = _preferences.AllyHighlight, MagicGlow = _preferences.MagicGlow, CharacterShadows = _preferences.CharacterShadows, SplineDetail = _preferences.SplineDetail, ModelLodOffset = _preferences.ModelLodOffset };
        _subtitlesOff = DesktopOptions.MergeSubtitlesOff(options.SubtitlesOff, _preferences.SubtitlesOff);
        _free = options.Camera is not null;
        _ = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720,
            GraphicsProfile = GraphicsProfile.HiDef,
            SynchronizeWithVerticalRetrace = DesktopOptions.MergeVSync(options.VSync, _preferences.VSync),
            // ReviewV9 R9-1: no MSAA. MonoGame 3.8.5+ honours the request (16 samples for the window and
            // the colour-correction frame); 3.8.4 silently gave none, the picture and cost #31 settled on.
            PreferMultiSampling = false,
            // The stencil is for the silhouettes of occluded allies (SceneRenderer.Highlight).
            PreferredDepthStencilFormat = DepthFormat.Depth24Stencil8,
        };
        // Melee trace capture starts with the server (LoadContent).
        Content.RootDirectory = Path.Combine(AppContext.BaseDirectory, "Content");
        IsMouseVisible = true;
        IsFixedTimeStep = false;

        // MonoGame cuts a frame's time to 0.5 s; the host's clock makes the rule for long gaps itself.
        MaxElapsedTime = TimeSpan.FromSeconds(10);
        Window.AllowUserResizing = true;
    }

    public int ExitCode { get; private set; }

    // The client applies updates as they come only through the in-memory queue as it is.
    private bool Remote => _server is null || _options.Link is not null;

    // The server's tick, or the client's without a server here.
    private int ShownTick => _server?.Tick ?? _client!.ServerTick;

    protected override void LoadContent()
    {
        var files = new ResourceManager(_sbz1) { Log = Console.WriteLine };
        _frontend = FrontendWindow.Load(files);
        // ReviewV2 №164: гость кампании открывает паузу вместо MENU.
        _frontend.IsGuest = _options.Connect is not null;
        _frontend.SetPreferences(_preferences);
        var maximumAnisotropy = GraphicsMeasurement.MaximumAnisotropy();
        try
        {
            var displayModes = DisplayModes.Read(Window.Handle, out var displayMode);
            var displays = DisplayModes.Displays();
            _frontend.SetVideoModes(displayModes, displayMode, maximumAnisotropy);
            _frontend.SetDisplays(displays, DisplayModes.DisplayIndex(Window.Handle), WindowDisplayMode.Windowed);
            Console.WriteLine("Дисплеи: " + string.Join("; ", displays.Select(display => display.Name)));
            Console.WriteLine($"Видеокаталог: {displayModes.Count}; текущий {displayMode.Width}x{displayMode.Height}@{displayMode.RefreshRate}; предел анизотропии {maximumAnisotropy}.");
        }
        catch (InvalidOperationException e)
        {
            // ReviewV12 C12-3: без списка режимов играть можно, в окне, которое уже открыто.
            var size = GraphicsDevice.PresentationParameters;
            var only = new VideoMode(size.BackBufferWidth, size.BackBufferHeight, 0);
            _frontend.SetVideoModes([only], only, maximumAnisotropy);
            _frontend.SetDisplays([new VideoDisplay(0, "1", only, [only])], 0, WindowDisplayMode.Windowed);
            _savedVideoModeApplied = true;
            Console.WriteLine("Режимы экрана не получены: " + e.Message);
        }
        _saveCatalog = new CampaignSaveCatalog(CampaignDefinition.Load(files.FindFile(@"Registry\Campaign.xrg")!),
            Reclave.Formats.DataFiles.DataPath.Find(_sbz1, "Save") ?? Path.Combine(_sbz1, "Save"), _options.SaveRoot ?? Path.Combine(UserDirectory.Root, "Save"));
        _frontend.RefreshSaves = RefreshSaves;
        if (_options.Menu) { _frontend.Open(_options.Intro ? "INTRO" : "MENU"); }
        _files = files;
        Window.TextInput += OnTextInput;
        if (_options.Connect is null)
        {
            CreateServer(files);
            if (_options.Host is { } host) { OpenUdp(host); }
        }
        CreateClient(files);
        _renderer = new SceneRenderer(GraphicsDevice, Content.Load<Effect>("Layer"), files, _settings) { Log = Console.WriteLine, LoadingFrame = PresentLoadingScreen };
        _renderMeter = new RenderAllocMeter(_renderer);
        _frontend.MeasureName = name => _renderer?.Overlay.TextWidth("Clairvaux", name, 22, 640) ?? 0;
        if (_server is not null) { _server.WorldUnloading += _renderer.UnloadWorld; }
        _renderer.SetAnisotropy(_preferences.OptionValue(26, maximumAnisotropy));
        ApplyTexturePicmip();
        _renderer.SetSurfaceOptions(_preferences.SurfaceOptions);
        _displayColor = new DisplayColorCorrection(GraphicsDevice, Content.Load<Effect>("Layer"));
        LogBrightness();
        _renderer.RegisterModels(_client!.Models);
        _sound = _options.Sound ? StartSound(_client) : null;
        var worldLoad = System.Diagnostics.Stopwatch.GetTimestamp();
        _server?.ChangeWorld(_world);
        if (_server is not null)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Server world load: {_world} in {System.Diagnostics.Stopwatch.GetElapsedTime(worldLoad).TotalMilliseconds:0.0} ms"));
        }
        if (_initialCampaign is { } progress && _server?[ServerWorld.GameObjectIndex] is GameObject game)
        {
            game.CampaignSavePath = _options.SaveCampaign;
            game.LoadCampaign(progress);
        }
        Connect(_options.Connect);
    }

    protected override void Update(GameTime gameTime)
    {
        _meter.BeginUpdate();
        ApplyPendingNetwork();
        var updateMark = GC.GetAllocatedBytesForCurrentThread();
        _sound?.Device.Update();
        // Две локальные копии: клавиши действуют только в выбранном окне.
        var keys = _menuRoute is null && _guiRoute is null ? Keyboard.GetState() : default;
        var mouse = Mouse.GetState();
        _pad = _menuRoute is null && _guiRoute is null
            ? DesktopGamePad.ApplyDeadZone(GamePad.GetState(PlayerIndex.One, GamePadDeadZone.None), _preferences.PadDeadZoneFraction) : default;
        if (!_inputFocus.Allow(IsActive, keys, mouse, _pad))
        {
            keys = default; _pad = default;
            mouse = new MouseState(mouse.X, mouse.Y, mouse.ScrollWheelValue, ButtonState.Released, ButtonState.Released,
                ButtonState.Released, ButtonState.Released, ButtonState.Released);
        }
        // Подсказки и вид экрана BINDINGS следуют за устройством, которым играли последним.
        _frontend!.GamePadActive = DesktopGamePad.ActiveDevice(_frontend.GamePadActive, _pad, _previousPad,
            keys, _previousKeys, mouse, _previousMouse, pointerFree: IsMouseVisible);
        if (_pad.IsConnected)
        {
            var uiKeys = keys.GetPressedKeys().ToList();
            var padGui = DesktopGamePad.Menu(_frontend!, _campaignWindow, _arena) || CutscenePresentation.Cinematic(_client!);
            var capture = _frontend.CapturesInput && _frontend.BindingCapture.Length > 0;
            foreach (var code in DesktopGamePad.GuiPresses(_pad, _previousPad))
            {
                if (DesktopGamePad.GuiKey(code, padGui, capture) is { } guiKey) { uiKeys.Add(guiKey); }
            }
            keys = new KeyboardState(uiKeys.ToArray());
        }
        if (Pressed(keys, Keys.Escape))
        {
            if (_frontend!.HandleCampaignBack(_menuCampaignPending, _campaignWindow))
            { }
            else if (_frontend.CapturesInput) { if (_frontend.Cancel() is { } cancelled) { FrontendCommand(cancelled); } }
            else if (_arena?.Visible == true && _arena.Back()) { }
            else if (_campaignWindow?.Back(out var equipmentBack) == true) { if (equipmentBack is not null) { _session!.GameCommand(equipmentBack); } }
            else if (CutscenePresentation.Cinematic(_client!)) { _input!.Command(gameTime.TotalGameTime.TotalSeconds + 1, ControlCommands.SkipInGameCutscene); }
            else if (_campaignWindow?.Phase == 10) { _campaignWindow.ReplayCommand(); }
            else { OpenPauseMenu(); }
        }
        if (!_frontend!.CapturesInput && CutscenePresentation.Cinematic(_client!)
            && (Pressed(keys, Keys.Enter) || Pressed(keys, Keys.Space)))
        { _input!.Command(gameTime.TotalGameTime.TotalSeconds + 1, ControlCommands.SkipInGameCutscene); }

        var server = _server;
        var client = _client!;
        var input = _input!;
        var session = _session!;
        // Арена после кампании на том же сервере: её окна не закрывают мир (ReviewV10 C-1).
        if (client.Registry.Channel(2).Find("GAMESTATE") is null) { _campaignWindow = null; }
        else
        {
            _campaignWindow ??= CampaignWindow.Load(client.Files!);
            _campaignWindow.Synchronize(client.Registry, session.ClientId, CampaignWorldReady(), client.WorldNumber);
            if (_playRoute is not null && _campaignWindow.Phase != 2)
            {
                _playRoute.Dispose(); _playRoute = null; _guiRoute!.FinishControls();
                input.ReleaseAll(); input.SetMove(System.Numerics.Vector3.Zero);
            }
            _campaignWindow.SaveGame = _preferences.SaveGame;
            var routeReady = session.State == SessionState.InGame && !session.ServerPaused
                && (_network is null || NetworkInGame(session.ClientId));
            if (routeReady && _campaignWindow.Update(gameTime.TotalGameTime.TotalSeconds + 1, client.Registry) is { } campaignAction)
            { SendCampaignCommand(session, campaignAction); Console.WriteLine("Табло: " + campaignAction + "."); }
            if (_guiRoute is not null && !_guiRoute.Complete && gameTime.TotalGameTime.TotalSeconds >= _guiRouteDiagnosticAt)
            {
                _guiRouteDiagnosticAt = gameTime.TotalGameTime.TotalSeconds + 5;
                var gameState = _server?[ServerWorld.GameObjectIndex] as GameObject;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"GUI state: client {session.ClientId}/{session.State}; phase {_campaignWindow.Phase}; host {_campaignWindow.CanAdvance}; " +
                    $"server phase {gameState?.CampaignPhase}; paused {_server?.Paused}; tick {_server?.Tick}; " +
                    $"challenge {gameState?.Campaign?.LastChallenge}; records {string.Join(',', gameState?.Records.Keys ?? [])}."));
            }
            // Реестр может прийти до окончания загрузки; GameCommand принимается только после EnterGame.
            if (routeReady && _guiRoute?.Update(_campaignWindow, gameTime.TotalGameTime.TotalSeconds) is { } routed) { SendCampaignCommand(session, routed); }
            if (_guiRoute?.TakeResult() is { } result)
            {
                if (_server?[ServerWorld.GameObjectIndex] is not GameObject game || game.CampaignPhase != 2)
                { throw new InvalidDataException("Прямой результат GUI-стенда требует собственного сервера и игровой фазы2."); }
                _server.Send(game.Index, new ObjectMessage(0x128, result));
                Console.WriteLine("Диагностика GUI: прямой результат " + result.ToString(CultureInfo.InvariantCulture) + ", без прохождения миссии.");
            }
            if (_guiRoute?.TakeDeath() is { } death)
            {
                if (_server?[ServerWorld.GameObjectIndex] is not GameObject game || game.CampaignPhase != 2)
                { throw new InvalidDataException("Диагностическая смерть требует собственного сервера и игровой фазы2."); }
                var targets = DeathTargets(game, death);
                if (targets.Length == 0) { throw new InvalidDataException("Нет клиента для диагностической смерти."); }
                foreach (var record in targets)
                {
                    if (_server[record.Object] is not CharacterObject actor || actor.IsSpectator)
                    { throw new InvalidDataException("Нет героя для диагностической смерти."); }
                    var checkpoint = _server[_server.Resolve(record.Checkpoint)] as CheckpointObject;
                    actor.Die(-1, DamageType.None);
                    Console.WriteLine($"Диагностическая смерть: клиент={record.Client}, объект={actor.Index}, мёртв={actor.IsDead}, ожидание={actor.IsWaitingForPlace}, фаза={game.CampaignPhase}, результат={game.LevelResult?.ToString(CultureInfo.InvariantCulture) ?? "нет"}; без боя.");
                    Console.WriteLine($"Восстановление героя: клиент={record.Client}, объект={actor.Index}/{actor.Generation}, позиция={actor.Core.Position}, монеты={actor.Coins}, защита={actor.IsImmune}, ревизия={actor.State.PlacementRevision}, предметы={string.Join(',', actor.Rpg.Inventories.SelectMany(inventory => inventory.Items).Select(item => item.Name))}.");
                    if (checkpoint is not null) { TraceCheckpointPrefab(checkpoint, "spawn"); }
                }
            }
            if (_guiRoute?.TakeCoins() is { } coins)
            {
                if (_server?[ServerWorld.GameObjectIndex] is not GameObject game || game.CampaignPhase != 2)
                { throw new InvalidDataException("Диагностические монеты требуют собственного сервера и фазы2."); }
                foreach (var record in game.Records.Values)
                { _server.Send(record.Object, new ObjectMessage(GameMessages.AddCoins, coins)); }
                Console.WriteLine($"Диагностические монеты: каждому={coins}, предел уровня={game.State.CoinLimit}; без подбора.");
            }
            if (_guiRoute?.TakeCheckpoint() is { } name)
            {
                if (_server?[ServerWorld.GameObjectIndex] is not GameObject game || game.CampaignPhase != 2
                    || _server.FindAll(name).OfType<CheckpointObject>().SingleOrDefault() is not { } checkpoint || !game.Records.TryGetValue(session.ClientId, out var record))
                { throw new InvalidDataException("Диагностический чекпоинт требует исходного объекта и собственного сервера в фазе2."); }
                TraceCheckpointPrefab(checkpoint, "before");
                _server.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: record.Object));
                Console.WriteLine($"Исходный чекпоинт: имя={checkpoint.Name}, объект={checkpoint.Index}, позиция={_server.WorldMatrix(checkpoint.Index).Translation}, цена={checkpoint.Cost}, активен={checkpoint.IsActive}; импульс вместо касания.");
                TraceCheckpointPrefab(checkpoint, checkpoint.IsActive ? "activate" : "refused");
            }
            if (_guiRoute?.TakePlacement() is { } targetName)
            {
                if (server?[ServerWorld.GameObjectIndex] is not GameObject game || game.CampaignPhase != 2
                    || server[game.Records[session.ClientId].Object] is not CharacterObject actor
                    || server.FindAll(targetName).SingleOrDefault() is not { } target)
                { throw new InvalidDataException("Диагностическое размещение требует собственного сервера и цели в фазе2."); }
                var placed = false;
                foreach (var offset in new[] { new System.Numerics.Vector3(-48, 0, 0), new System.Numerics.Vector3(48, 0, 0), new System.Numerics.Vector3(0, -48, 0), new System.Numerics.Vector3(0, 48, 0) })
                {
                    var matrix = server.WorldMatrix(actor.Index); matrix.Translation = target.Core.Position + offset;
                    if (server.Physics.Place(actor.Index, matrix)) { placed = true; break; }
                }
                if (!placed) { throw new InvalidDataException("Нет места для диагностического начала боя."); }
                actor.State.PlacementRevision++;
                Console.WriteLine($"Diagnostic local combat placement: client={session.ClientId}, actor={actor.Index}, target={target.Index}, position={actor.Core.Position}; no damage/result injection.");
            }
            if (_guiRoute?.TakeControls() is { } controls) { _playRoute?.Dispose(); _playRoute = new CampaignPlayRoute(controls); }
            if (_guiRoute?.TakeCapture() is { } capture) { _routeCapture = capture; }
        }
        var frontendCapturedInput = _frontend!.CapturesInput;
        HandleFrontend(keys, mouse);
        // ReviewV12 C12-1: these change the game of everyone in it, or show what a player does not see.
        var debugKeysWork = _options.DebugKeysWork(server?[ServerWorld.GameObjectIndex] as GameObject);
        if (_debugKeysWorked && !debugKeysWork) { UndoDebugKeys(server, client); }
        _debugKeysWorked = debugKeysWork;
        var debugKeys = debugKeysWork && !_frontend!.CapturesInput;
        if (server is not null && debugKeys && (DebugPressed(keys, Keys.PageDown) || DebugPressed(keys, Keys.PageUp)))
        {
            // The host's console: `map <name>`.
            if (SelectWorld(DebugPressed(keys, Keys.PageDown)) is { } world && _files!.GetWorld(world) is not null)
            {
                server.RequestWorldChange(world);
            }
        }

        if (debugKeys)
        {
            _settings.Lightmaps ^= DebugPressed(keys, Keys.F5);
            _settings.Sky ^= DebugPressed(keys, Keys.F6);
            _settings.Fog ^= DebugPressed(keys, Keys.F7);
        }
        if (server is not null && debugKeys && DebugPressed(keys, Keys.P))
        {
            // The host's console: `pause` — the server stops and its sessions hear of it (0x1D); rcon
            // may have paused it too.
            server.PausedByHost = !server.PausedByHost;
        }

        _paused = server?.PausedByHost ?? false;

        if (debugKeys) { client.Prediction.Enabled ^= DebugPressed(keys, Keys.F3); }
        if (debugKeys && DebugPressed(keys, Keys.F2))
        {
            _free = !_free;
            input.ReleaseAll();
            input.SetMove(System.Numerics.Vector3.Zero);
            if (_free && client.TryGetCamera(out var seen))
            {
                LookFrom(seen);
            }
        }

        if (_frontend!.BindingCapture.Length == 0 && DebugPressed(keys, Keys.F12))
        {
            SaveF12Screenshot();
        }
        if (server is not null && !_frontend!.CapturesInput && DebugPressed(keys, Keys.F9))
        {
            try { DumpAiDiagnostics(server); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine("AI diagnostics: " + e.Message); }
        }

        // The input of the frame (100E5970): the binds while playing, nothing while looking around.
        var now = _now = gameTime.TotalGameTime.TotalSeconds + 1;
        input.Paused = _paused || session.ServerPaused || client.TimeLeap || session.State != SessionState.InGame;
        if (frontendCapturedInput || _frontend!.CapturesInput || _menuCampaignPending)
        {
            Release();
            input.Paused = true;
        }
        else if (_arena?.Visible == true) { ArenaInput(keys, mouse); }
        else if (_campaignWindow?.CapturesInput == true)
        {
            Release();
            if (!IsActive) { _campaignWindow.CancelPointer(); }
            var point = new System.Numerics.Vector2(mouse.X * 640f / GraphicsDevice.Viewport.Width, mouse.Y * 480f / GraphicsDevice.Viewport.Height);
            if (_guiRoute is null && IsActive && (mouse.X != _previousMouse.X || mouse.Y != _previousMouse.Y)) { _campaignWindow.Hover(point); }
            if (_guiRoute is null && IsActive && mouse.LeftButton != _previousMouse.LeftButton && _campaignWindow.Pointer(point, mouse.LeftButton == ButtonState.Pressed) is { } clicked)
            { SendCampaignCommand(session, clicked); }
            if (_guiRoute is null && IsActive && mouse.ScrollWheelValue != _previousMouse.ScrollWheelValue)
            { _campaignWindow.MoveSelection(mouse.ScrollWheelValue > _previousMouse.ScrollWheelValue ? -1 : 1); }
            if (Pressed(keys, Keys.Tab)) { _campaignWindow.MoveFocus(keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift) ? -1 : 1); }
            if (Pressed(keys, Keys.Up)) { _campaignWindow.MoveSelection(-1); }
            if (Pressed(keys, Keys.Down)) { _campaignWindow.MoveSelection(1); }
            if (Pressed(keys, Keys.Left))
            { if (_campaignWindow.Phase == 10) { _campaignWindow.FocusScoreboard(replay: true); } else if (_campaignWindow.HorizontalCommand(-1) is { } previous) { SendCampaignCommand(session, previous); } }
            if (Pressed(keys, Keys.Right))
            { if (_campaignWindow.Phase == 10) { _campaignWindow.FocusScoreboard(replay: false); } else if (_campaignWindow.HorizontalCommand(1) is { } next) { SendCampaignCommand(session, next); } }
            if (Pressed(keys, Keys.Space) && _campaignWindow.ItemCommand(buy: true) is { } buy) { SendCampaignCommand(session, buy); }
            if (Pressed(keys, Keys.Delete) && _campaignWindow.ItemCommand(buy: false) is { } sell) { SendCampaignCommand(session, sell); }
            if (Pressed(keys, Keys.Enter) && _campaignWindow.ConfirmCommand() is { } command) { SendCampaignCommand(session, command); }
        }
        else if (_playRoute is not null)
        {
            if (_playRoute.Update(client, input, now, _campaignWindow?.Phase ?? 2, session.ClientId))
            { _hudCaptureLine = _playRoute.HudLine; _playRoute.Dispose(); _playRoute = null; _guiRoute!.FinishControls(); }
        }
        else if (_free || !IsActive || _guiRoute is not null)
        {
            Release();
            if (_free)
            {
                _camera.Update(gameTime, keys, mouse);
            }
        }
        else
        {
            Bind(keys, mouse, now);
        }

        // The menu route's GAME attack holds the attack button a while (diagnostics of the arena's characters).
        if (_routeAttackUntil > 0) { if (now < _routeAttackUntil) { input.Press(ControlButtons.Attack); } else { input.Release(ControlButtons.Attack); _routeAttackUntil = 0; } }
        _previousKeys = keys;
        _previousMouse = mouse;
        _previousPad = _pad;
        if (HostClock.Drops(gameTime.ElapsedGameTime.TotalSeconds))
        {
            // The server runs one tick for this gap: a record claiming more would cost the player
            // credit it never gets back.
            input.RestartClock();
        }

        input.Update(now);
        session.SendControls();

        // One host frame (Р11): the server here reads (its listeners poll UDP), ticks and sends; the
        // client takes what its transport received.
        // #26: the server part and the client's receive are timed for the measurement and the stall log.
        var serverStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        var serverCounters = MeasurementEnvironment.Counters();
        var worldChanged = false;
        var ran = 0;
        _network?.ReceiveAll();
        var timeLeap = server?[ServerWorld.GameObjectIndex] is GameObject { State.TimeLeap: true };
        var accelerated = timeLeap;
        var ticks = _clock.Advance(gameTime.ElapsedGameTime.TotalSeconds, _paused || server is null || server.Paused || timeLeap);
        // Пакет ограничен только для обслуживания окна/UDP; сценарий выполняет каждый такт.
        var preBytes = GC.GetAllocatedBytesForCurrentThread() - updateMark;
        _meter.PhaseAlloc(5, preBytes);
        _meter.BeginServer();
        for (var i = 0; i < ticks || timeLeap && i < 256; i++)
        {
            // An update after every tick (exe:435F75); a world change ends the frame's ticks.
            _bossMeasure?.BeforeTick();
            var beforeTick = server!.Tick;
            var changed = server!.Simulate();
            worldChanged |= changed;
            ran += server.Tick != beforeTick ? 1 : 0;
            if (_meter.Recording && server.Tick != beforeTick)
            {
                _measureTicks++;
                if (_bossMeasure?.Active == true) { _measureBossActiveTicks++; }
                if (_bossMeasure?.Attacking == true) { _measureBossAttackTicks++; }
                if (_bossMeasure?.Active == true && _bossMeasure.Attacking) { _measureBossActiveAttackTicks++; }
            }
            _network!.SendUpdates();
            if (timeLeap)
            {
                _network.ReceiveAll();
                if (!Remote) { session.ReceiveAll(_localClock); }
            }
            timeLeap = server[ServerWorld.GameObjectIndex] is GameObject { State.TimeLeap: true };
            accelerated |= timeLeap;
            if (changed || server.Paused)
            {
                break;
            }
        }

        _meter.EndServer();
        // ReviewV6 #274 (D6-4): update-post is measured from here - the mark used to
        // sit before BeginServer, so the phase silently included the server tick.
        updateMark = GC.GetAllocatedBytesForCurrentThread();

        if (accelerated) { _clock.Advance(0, paused: true); input.RestartClock(); }

        _network?.SendUpdates();
        var serverMilliseconds = _network is null ? 0 : System.Diagnostics.Stopwatch.GetElapsedTime(serverStarted).TotalMilliseconds;
        // Thread CPU against wall time tells a heavy tick from a preempted one; GC and JIT pauses show too.
        var serverSlow = serverMilliseconds > StallMilliseconds ? MeasurementEnvironment.SlowTick("host server", serverStarted, serverMilliseconds, serverCounters) : "";
        var receiveStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        _connector?.Poll();
        if (!Remote)
        {
            session.ReceiveAll(_localClock);
            client.Fraction = _clock.Fraction;
        }
        else
        {
            _networkClock.Now = now;
            session.ReceiveAll(_networkClock);
            client.Fraction = session.ServerPaused ? 0 : _networkClock.Fraction;
        }
        var receiveMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(receiveStarted).TotalMilliseconds;
        _meter.HostPhases(serverMilliseconds, receiveMilliseconds);
        if (serverMilliseconds > StallMilliseconds || receiveMilliseconds > StallMilliseconds)
        {
            // #26: what held the frame past two frames of 60 Hz - the server here (a heavy tick, a
            // world change) or the client's receive (a world's loading and precache).
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Host stall: server {serverMilliseconds:0.0} ms ({ran} ticks{(worldChanged ? ", world change" : "")}), client receive {receiveMilliseconds:0.0} ms ({session.State}), world {client.WorldName}, tick {ShownTick}{(serverSlow.Length > 0 ? "; " + serverSlow : "")}"));
        }
        CompleteMenuJoin(session);
        if (session.State == SessionState.Closed && _pendingNetwork is null && !ReturnFromMenuJoin(session))
        {
            var message = $"The session closed: {session.CloseReason}";
            Console.Error.WriteLine(message);
            // Decision 26: only the owned box keeps an exclusive fullscreen game from
            // minimizing - SDL reads the hint when the box takes the focus, and the game
            // exits after it, so Alt+Tab keeps SDL's default everywhere else.
            DisplayModes.PreventFullscreenMinimize();
            HostLog.ShowBox(message, DisplayModes.WindowOwner(Window.Handle));
            ExitCode = 1;
            Exit();
        }

        if (session.State == SessionState.InGame && !string.Equals(_cameraWorld, client.WorldName, StringComparison.OrdinalIgnoreCase))
        {
            input.Reset();
            PlaceCamera();
            if (_options.MeasureBoss && _bossMeasure is null && server is not null) { _bossMeasure = new BossMeasureStand(server); }
            _enteredTick = ShownTick;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Игрок готов: имя={PlayerName}, мир={client.WorldName}, объект={client.PlayerObject}, такт={ShownTick}, UDP={_server is null}"));
            if (_options.Cutscene is { } camera && server?[ServerWorld.GameObjectIndex] is GameObject cutsceneGame)
            {
                if (server.FindRandom(camera) is null) { Console.Error.WriteLine($"Не найдена камера ролика: {camera}."); }
                else { server.Post(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.DiagnosticCutscene,
                    Data: new CutsceneRequest(camera, _options.CutsceneDuration, _options.CutsceneFade,
                        StartObject: client.WorldName.Equals("Csd01", StringComparison.OrdinalIgnoreCase) ? "Master" : "", Scripted: _options.CutsceneScripted))); }
            }
        }

        if (_options.CutsceneSkip && !_cutsceneSkipRequested && session.State == SessionState.InGame
            && client.ServerTick - _enteredTick >= 12 && CutscenePresentation.Cinematic(client))
        {
            _cutsceneSkipRequested = input.Command(now, ControlCommands.SkipInGameCutscene);
            if (_cutsceneSkipRequested) { Console.WriteLine($"Диагностика: команда62 пропуска сцены, такт={client.ServerTick}."); }
        }

        // The frame's prediction (mode 0) up to now.
        if (session.State == SessionState.InGame && !input.Paused)
        {
            client.Prediction.Predict(input.PendingMilliseconds(now), now);
        }
        _campaignWindow?.Synchronize(client.Registry, session.ClientId, CampaignWorldReady(), client.WorldNumber);
        UpdateArena(client, session);
        UpdateStorybook();
        _frontend.SynchronizeCampaignCredits(client.Registry);
        UpdateMenuVideos();
        UpdateScoreboardMovie();
        UpdateCredits();
        if (_menuCampaignPending && CampaignWorldReady() && _campaignWindow?.Phase == 5 && client.Registry.Version(2) > _menuCampaignVersion)
        { _menuCampaignPending = false; }

        var (eye, forward, _, _, _, _) = View();
        if (_frontend.Scroller is not null) { client.Music?.UpdateMusic(_frontend.CreditsMusic.Length > 0 ? _frontend.CreditsMusic + ";" : "", 0); }
        else if (_frontend.MenuMusic) { client.Music?.UpdateMusic("enclavemain;", 0); }
        else { MusicBlock.Update(client, session.State == SessionState.InGame); }
        _sound?.Update(new System.Numerics.Vector3(eye.X, eye.Y, eye.Z), new System.Numerics.Vector3(forward.X, forward.Y, forward.Z), _paused || session.ServerPaused);
        var prediction = client.Prediction;
        // ReviewV2 №174: строка заголовка собирается раз в секунду, а не на кадр.
        var titleSecond = DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond;
        if (titleSecond != _titleSecond)
        {
            _titleSecond = titleSecond;
            Window.Title = string.Create(CultureInfo.InvariantCulture,
            $"Reclave{(WindowVersion is null ? "" : $" {WindowVersion}")} - {_options.Name ?? Environment.UserName} - {client.WorldName} - tick {ShownTick}{(_paused ? " (paused)" : "")} - {client.Count} objects - " +
            $"{(_network is null ? $"ping {session.Connection.RoundTrip.TotalMilliseconds:0} ms" : $"update {(_network.Sessions.Count > 0 ? _network.Sessions[0].LastRecords : 0)} records, {_network.Sessions.Count} clients")} - " +
            $"models {_renderer!.LastFrame.Drawn}/{_renderer.LastFrame.Drawn + _renderer.LastFrame.Culled} - " +
            $"camera {eye.X:0},{eye.Y:0},{eye.Z:0}{(_free ? " (free)" : "")} - " +
            $"{(prediction.Enabled ? $"prediction {prediction.Frames} frames, {prediction.Misses}/{prediction.Checks} missed" : "no prediction")}" +
            $"{(!Remote ? "" : $" - {(server is null ? "" : $"link {server.Tick - client.ServerTick} ticks behind, ")}{_networkClock.TargetDepth} waiting, dry {_networkClock.Starved} times")}" +
            $"{(_sound is null ? "" : $" - voices {_sound.Voices}, music {_sound.MusicVoices}")}" +
            $" - frame {_meter.LastSecondMean:0.0} ms, geometry {_renderer.LastFrame.GeometryMilliseconds:0.00} ms, " +
            $"{_renderer.LastFrame.Procedural} effects, {_renderer.LastFrame.Particles} particles, {_renderer.LastFrame.Batches} batches");
        }
        base.Update(gameTime);
        var postBytes = GC.GetAllocatedBytesForCurrentThread() - updateMark;
        _meter.PhaseAlloc(6, postBytes);
        // ReviewV6 #286 (D6-6) + ReviewV7 D7-7: phase 4 is the update outside the server tick (pre + post) - it was never fed and
        // the report's "alloc update kb" line always read 0.
        _meter.PhaseAlloc(4, preBytes + postBytes);
        _meter.EndUpdate();
        if (_meter.Recording && _server is { } measuredServer && _measureTick != measuredServer.Tick)
        {
            _measureTick = measuredServer.Tick;
            // ReviewV4 #242: the measure's own census walks the slots - an iterator and two LINQ
            // chains a tick used to land in the measured frame.
            var (ai, projectiles) = (0, 0);
            for (var index = 1; index < WorldLimits.Objects; index++)
            {
                switch (measuredServer[index])
                {
                    case CharacterObject { Brain.Active: true, IsDead: false }: ai++; break;
                    case ProjectileObject: projectiles++; break;
                }
            }
            _measureAi = Math.Max(_measureAi, ai);
            _measureProjectiles = Math.Max(_measureProjectiles, projectiles);
        }
    }

    // ReviewV4 #242: Update's lambdas closed over its locals (the session, a diagnostic death),
    // and C# made their closure on every Update - these are methods of their own instead.
    private bool NetworkInGame(int clientId)
    {
        var sessions = _network!.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            if (sessions[i].Id == clientId && sessions[i].State == SessionState.InGame) { return true; }
        }
        return false;
    }

    private static PlayerRecord[] DeathTargets(GameObject game, int death) =>
        [.. game.Records.Values.Where(record => death < 0 || record.Client == death)];

    // Every menu video has its first frame or has failed (a screenshot waits for them); a loop,
    // not LINQ - the frame calls it every time (ReviewV4 #242).
    private bool MenuVideosShown()
    {
        if (_frontend is not { } frontend) { return true; }
        var videos = frontend.MenuVideos;
        for (var i = 0; i < videos.Count; i++)
        {
            var video = videos[i];
            if (!_menuVideoFailures.Contains(video)
                && !(_menuVideos.TryGetValue(video.Surface, out var player) && (player.FrameTexture is not null || player.Error is not null)))
            { return false; }
        }
        return true;
    }

    private bool CampaignWorldReady() => _session!.State == SessionState.InGame && !_session.ServerPaused
        && (_server is null || !_server.PausedForLoading && _server.RequestedWorld is null && _server.WorldNumber == _client!.WorldNumber);

    protected override void Draw(GameTime gameTime)
    {
        CaptureScoreboardTransition();
        // Наблюдение caption работает и пока камера сцены перехватывает игровой ввод.
        if ((_hudCaptureLine ?? _playRoute?.HudLine) is { } hudLine && CampaignPlayRoute.CheckpointHudVisible(_client!, hudLine))
        {
            if (_playRoute?.HudLine is not null) { _playRoute.Dispose(); _playRoute = null; _guiRoute!.FinishControls(); }
            _hudCaptureLine = null;
            if (_options.Screenshot is { } hudPath) { CaptureCampaignRoute(Path.ChangeExtension(hudPath, $"hud{hudLine}-visible.png")); }
        }
        if (_routeCapture is { } capture && _options.Screenshot is { } capturePath)
        { _routeCapture = null; CaptureCampaignRoute(Path.ChangeExtension(capturePath, capture + ".png")); }
        var ready = _session!.State == SessionState.InGame && _enteredTick >= 0 && ShownTick - _enteredTick >= _options.Ticks
            && MenuVideosShown()
            && (_storybookData?.CreditsKind is not > 0 || _frontend?.Scroller is not null)
            && (_frontend?.Scroller?.Movie.Length is not > 0 || _creditsMovie?.FrameTexture is not null || _frontend.Error.Length > 0)
            && (_options.ScreenshotPhase is null || _campaignWindow?.Phase == _options.ScreenshotPhase)
            && (_options.ScreenshotPhase != 5 || _campaignWindow?.MapVideoReady == true)
            && _guiRoute?.Complete != false && _menuRoute?.Complete != false && !_menuCampaignPending && _hudCaptureLine is null;
        if (ready && _options.Measure is { } report && !_measured && Measure(gameTime, report))
        {
            return;
        }

        if (ready && _options.Screenshot is { } path && (_options.Measure is null || _measured))
        {
            // ReviewV3 №189: незаписанный диагностический снимок — ненулевой код.
            if (!SaveScreenshot(path)) { ExitCode = 1; }
            Exit();
            return;
        }

        _meter.BeginDraw();
        if (_client!.TimeLeap) { _client.Sound?.SetWorldVolume(0); }
        DrawScene((float)gameTime.ElapsedGameTime.TotalSeconds);
        var metrics = GraphicsDevice.Metrics;
        _meter.EndDraw(metrics.DrawCount, metrics.PrimitiveCount, _renderer!.LastFrame);
        base.Draw(gameTime);
    }

    protected override void EndDraw()
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        base.EndDraw();
        _meter.EndPresent(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    // --measure: settle, record, write the summary; then the screenshot or the exit. True when the
    // frame ended the game.
    private bool Measure(GameTime gameTime, string report)
    {
        if (_settleSeconds < 0)
        {
            _settleSeconds = 0;
        }
        else if (!_meter.Recording)
        {
            _settleSeconds += gameTime.ElapsedGameTime.TotalSeconds;
            if (_settleSeconds >= 2)
            {
                _measureEnvironment = MeasurementEnvironment.Header() + Environment.NewLine + GraphicsMeasurement.Context()
                    + $"; launch window style {Environment.GetEnvironmentVariable("RECLAVE_MEASURE_WINDOW_STYLE") ?? "unknown"}; game active {IsActive}";
                _meter.Start(_options.MeasureSeconds);
            }
        }
        else if (_meter.RecordedSeconds >= _options.MeasureSeconds)
        {
            var (eye, forward, _, _, _, _) = View();
            var size = GraphicsDevice.PresentationParameters;
            var bossSummary = string.Create(CultureInfo.InvariantCulture,
                $"boss-measure: ticks {_measureTicks}; active ticks {_measureBossActiveTicks} ({_measureBossActiveTicks * 100.0 / Math.Max(1, _measureTicks):0.###}%); " +
                $"attack ticks {_measureBossAttackTicks} ({_measureBossAttackTicks * 100.0 / Math.Max(1, _measureTicks):0.###}%); " +
                $"active+attack ticks {_measureBossActiveAttackTicks} ({_measureBossActiveAttackTicks * 100.0 / Math.Max(1, _measureTicks):0.###}%); " +
                $"combat verified {_measureTicks > 0 && _measureBossActiveTicks >= _measureTicks / 2.0 && _measureBossActiveAttackTicks > 0}");
            File.WriteAllText(report, _meter.Summary(_measureEnvironment + Environment.NewLine + bossSummary + Environment.NewLine + string.Create(CultureInfo.InvariantCulture,
                $"world {_client!.WorldName}, tick {ShownTick}, camera {eye.X:0.#},{eye.Y:0.#},{eye.Z:0.#} looking {forward.X:0.###},{forward.Y:0.###},{forward.Z:0.###}, " +
                $"{size.BackBufferWidth}x{size.BackBufferHeight}, vsync {(_options.VSync ? "on" : "off")}, AI peak {_measureAi}, projectiles peak {_measureProjectiles}, boss stand {_options.MeasureBoss}, fade alpha {CutscenePresentation.State(_client).Color(_client.ServerTick + _client.Fraction) >> 24}")));
            Console.WriteLine($"measured {report}");
            _bossMeasure?.WriteDiagnostics(Console.Out);
            _measured = true;
            if (_options.Screenshot is null)
            {
                Exit();
                return true;
            }
        }

        return false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _playRoute?.Dispose();
            RestoreVideoMode();
            SaveOptionsOnExit();
            // Goodbyes first: the server hears why its client left, the other players why the game ended.
            _session?.Disconnect("Quit.");
            _network?.Shutdown("The host quit.");
            _session?.Dispose();
            _network?.Dispose();
            _connector?.Dispose();
            _lanSearch?.Dispose();
            ClearMenuVideos();
            ClearScoreboardMovie();
            ClearCreditsMovie();
            _equipmentScene?.Dispose();
            _renderer?.Dispose();
            _displayColor?.Dispose();
            _storybookMovie?.Dispose();
            _sound?.Dispose();
        }

        base.Dispose(disposing);
    }

    // Назначения PC из 00404E60; мышь, удерживаемая в центре окна, поворачивает вид.
    private void Bind(KeyboardState keys, MouseState mouse, double now)
    {
        var input = _input!;
        if (_padReleaseRequired && DesktopGamePad.Neutral(_pad)) { _padReleaseRequired = false; }
        var playPad = _padReleaseRequired ? default : _pad;
        if (DesktopBindings.Update(_preferences, input, keys, _previousKeys, mouse, _previousMouse, now, playPad, _previousPad))
        {
            CharacterClient.CameraSettings(_client!).Cycle(0, 1);
        }

        if (playPad.IsConnected)
        {
            var elapsed = _lastPadLook < 0 ? 0 : Math.Clamp(now - _lastPadLook, 0, 0.1);
            var look = DesktopGamePad.Look(playPad, elapsed, _preferences.PadLookSpeed, _preferences.PadInvertY, input.MouseSpeedX, input.MouseSpeedY);
            input.Look(look.X, look.Y);
        }
        _lastPadLook = now;

        var middle = new Point(GraphicsDevice.Viewport.Width / 2, GraphicsDevice.Viewport.Height / 2);
        if (_captured)
        {
            input.Look(mouse.X - middle.X, mouse.Y - middle.Y);
        }

        Mouse.SetPosition(middle.X, middle.Y);
        _captured = true;
        IsMouseVisible = false;

    }

    // Nothing held while the window is away or the free camera flies.
    private void Release()
    {
        _input!.ReleaseAll();
        _input.SetMove(System.Numerics.Vector3.Zero);
        _captured = false;
        _padReleaseRequired = true;
        _lastPadLook = -1;
        IsMouseVisible = true;
    }

    private double _lastPadLook = -1;

    // Where the frame looks from: the camera of the character the client plays, the free one
    // without it; the vertical field of view for this window.
    // The eye, its axes, the vertical field of view and the far plane: the character's camera
    // (messages 32 and 36 — the far plane is cd+2604, 5000 unless 0x103D says otherwise), or the free
    // camera, which sees the whole level.
    private (Vector3 Eye, Vector3 Forward, Vector3 Up, float FieldOfView, float FarPlane, float LodFieldOfView) View()
    {
        if (!_free && _client!.TryGetCamera(out var camera))
        {
            var m = camera.Matrix;
            var vertical = Game.Client.SceneProjection.VerticalFieldOfView(camera.FieldOfView, Game.Client.SceneProjection.HeightOverWidth);
            var far = camera.FarPlane > NearPlane ? camera.FarPlane : FreeFarPlane;
            return (new Vector3(m.M41, m.M42, m.M43), new Vector3(m.M11, m.M12, m.M13), new Vector3(m.M31, m.M32, m.M33), vertical, far, camera.FieldOfView);
        }

        return (_camera.Position, _camera.Forward, Vector3.UnitZ, MathHelper.ToRadians(75), FreeFarPlane, 75);
    }

    // The free camera where the character's eye was.
    private void LookFrom(in ClientCamera camera)
    {
        var m = camera.Matrix;
        _camera.Position = new Vector3(m.M41, m.M42, m.M43);
        _camera.Yaw = MathHelper.ToDegrees(MathF.Atan2(m.M12, m.M11));
        _camera.Pitch = MathHelper.ToDegrees(MathF.Asin(Math.Clamp(m.M13, -1, 1)));
    }

    // Экраны кампании до входа на карту: шаг клиента без отрисовки локации и игрового HUD.
    private void DrawCampaignMenu(float seconds)
    {
        var client = _client!;
        client.Frame(seconds);
        GraphicsDevice.Clear(Color.Black);
        _renderer!.Overlay.PassTrace = _options.TraceHud ? TraceOverlayPass : null;
        RenderEquipmentScene();
        _renderer.Overlay.Begin();
        _campaignWindow!.Render(client.Registry, _renderer.Overlay,
            _campaignWindow.Phase is 9 or 12 ? (float)_loadingClock.Elapsed.TotalSeconds : (float)client.Time, DrawEquipmentScene);
        if (_frontend?.Name == "INGAME_BRIEFING") { _campaignWindow.RenderInGameBriefing(_renderer.Overlay); }
        _frontend?.Render(_renderer.Overlay, (float)_now);
    }

    // The frame passes of the client, after its frame step of the frame's seconds.
    private void DrawScene(float seconds, bool renderFade = true, bool hudBarsOnly = false)
    {
        var corrected = _displayColor!.Begin(_preferences.DeviceBrightness, _preferences.Overbright);
        try { DrawSceneContents(seconds, renderFade, hudBarsOnly); }
        finally { if (corrected) { _displayColor.End(); } }
    }

    private void DrawSceneContents(float seconds, bool renderFade, bool hudBarsOnly)
    {
        if (_session?.State != SessionState.InGame || _menuCampaignPending || _client!.TimeLeap)
        {
            if (!DrawLoadingScreen()) { GraphicsDevice.Clear(Color.Black); }
            return;
        }

        var client = _client!;
        if (_campaignWindow is { ShowsGameWorld: false }) { DrawCampaignMenu(seconds); return; }
        var (eye, forward, up, fieldOfView, far, lodFieldOfView) = View();
        var projection = Matrix.CreatePerspectiveFieldOfView(fieldOfView, GraphicsDevice.Viewport.AspectRatio, NearPlane, far);
        _renderer!.Begin(client, new FrameView(Matrix.CreateLookAt(eye, eye + forward, up), projection, eye, client.SurfaceTime, lodFieldOfView, far));
        var phaseStart = GC.GetAllocatedBytesForCurrentThread();
        client.Frame(seconds);
        _meter.PhaseAlloc(0, GC.GetAllocatedBytesForCurrentThread() - phaseStart);
        phaseStart = GC.GetAllocatedBytesForCurrentThread();
        client.Render(_renderMeter!, new System.Numerics.Vector3(eye.X, eye.Y, eye.Z));
        var renderBytes = GC.GetAllocatedBytesForCurrentThread() - phaseStart;
        _meter.PhaseAlloc(1, renderBytes);
        // ReviewV4 #242 (#151): inside the render - the visibility test, the sink's own work,
        // and the rest on the client's side between sink calls (sub-phases 7-9).
        var (visibilityBytes, sinkBytes) = _renderMeter!.Take();
        _meter.PhaseAlloc(7, visibilityBytes);
        _meter.PhaseAlloc(8, sinkBytes);
        _meter.PhaseAlloc(9, renderBytes - visibilityBytes - sinkBytes);
        phaseStart = GC.GetAllocatedBytesForCurrentThread();
        _renderer.End();
        _meter.PhaseAlloc(3, GC.GetAllocatedBytesForCurrentThread() - phaseStart);
        if (_options.Screenshot is not null)
        {
            var portals = _renderer.PortalStatistics;
            Console.WriteLine($"Порталы вида: отсечение {_settings.PortalCulling}; лист {portals.Leaf}; видимых {portals.VisibleLeaves}; проверок {portals.TestedPortals}; граней {portals.VisibleFaces}.");
        }
        if (_options.Screenshot is not null && !_sceneSamplerMeasured)
        {
            Console.WriteLine($"Простые тени: запросов {_renderer.DropShadowGeometry.Requests}; вершин {_renderer.DropShadowGeometry.Vertices}.");
            var shadows = _renderer.ShadowDecalGeometry;
            Console.WriteLine($"Силуэтные тени: режим {_settings.CharacterShadows}; запросов {shadows.Requests}; силуэтов {shadows.Silhouettes}; обновлений {shadows.Updates}; вершин {shadows.Vertices}.");
        }
        if (!_sceneSamplerMeasured && _options.Screenshot is not null && _renderer.LastFrame.Drawn > 0
            && GraphicsMeasurement.TextureSampling() is { } sampling)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"GPU фильтр сцены: текстура {sampling.Texture}; анизотропия {sampling.Anisotropy:R}."));
            var marks = _renderer.WallmarkGeometry;
            Console.WriteLine($"Следы сцены: включены {(_settings.Wallmarks ? 1 : 0)}; записей {marks.Records}; вершин {marks.Vertices}; индексов {marks.Indices}.");
            var geometry = _renderer.WorldGeometry;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Геометрия мира: детализация {_renderer.SplineDetail:R}; вершин {geometry.Vertices}; треугольников {geometry.Triangles}."));
            _sceneSamplerMeasured = true;
        }
        _renderer.Overlay.PassTrace = _options.TraceHud ? TraceOverlayPass : null;
        _renderer.Overlay.Begin();
        var subtitlesOff = _subtitlesOff;
        phaseStart = GC.GetAllocatedBytesForCurrentThread();
        HudPresentation.Render(client, _options.TraceHud ? new HudTraceOverlay(_renderer.Overlay, hudBarsOnly, _renderer.Surfaces) : _renderer.Overlay, subtitlesOff, _preferences.DamageIndication);
        if (hudBarsOnly) { _meter.PhaseAlloc(2, GC.GetAllocatedBytesForCurrentThread() - phaseStart); return; }
        CutscenePresentation.RenderBorders(client, _renderer.Overlay);
        SubtitlePresentation.Render(client, _renderer.Overlay, new System.Numerics.Vector3(eye.X, eye.Y, eye.Z), CutscenePresentation.Cinematic(client), subtitlesOff);
        if (renderFade) { CutscenePresentation.RenderFade(client, _renderer.Overlay); }
        _campaignWindow?.Render(client.Registry, _renderer.Overlay,
            _campaignWindow.Phase is 9 or 12 ? (float)_loadingClock.Elapsed.TotalSeconds : (float)client.Time);
        _arena?.Render(_renderer.Overlay, (float)_now);
        RenderStorybook();
        if (_frontend?.Name == "INGAME_BRIEFING") { _campaignWindow?.RenderInGameBriefing(_renderer.Overlay); }
        _frontend?.Render(_renderer.Overlay, (float)_now);
        _meter.PhaseAlloc(2, GC.GetAllocatedBytesForCurrentThread() - phaseStart);
    }

    // The client's sound from the Waves_*.xwc of Sbz1; none without an audio device.
    private SoundSystem? StartSound(ClientWorld client)
    {
        try
        {
            var catalog = SoundCatalog.Load(_sbz1, Console.WriteLine);
            Console.WriteLine($"sound: {catalog.Containers.Count} containers, {catalog.Containers.Sum(container => container.Sounds.Count)} sounds");
            var sound = new SoundSystem(catalog, number => (_client ?? client).Resources.NameOf(number)) { Log = Console.WriteLine };
            sound.ApplyPreferences(new SoundLevels(_preferences.SoundVolume, _preferences.MusicVolume, _preferences.Sound3D));
            Console.WriteLine(FormattableString.Invariant($"Audio options: SFX={sound.Volume:R}; music={sound.MusicVolume:R}; Sound3D={sound.Sound3D}."));
            client.Sound = sound;
            client.Music = sound;
            return sound;
        }
        catch (NoAudioHardwareException e)
        {
            Console.Error.WriteLine($"No sound: {e.Message}");
            return null;
        }
    }

    // The free camera at --camera in the first world, else over the first player start of the world.
    private void PlaceCamera()
    {
        if (_options.PlayerAt is { } spot && _cameraWorld is null && _server?.Players.FirstOrDefault(player => player is not null) is { Object: > 0 } player
            && !_server.Physics.PlaceAt(player.Object, new System.Numerics.Vector3(spot[0], spot[1], spot[2])))
        {
            Console.Error.WriteLine($"--player-at: the player does not fit at {spot[0]},{spot[1]},{spot[2]}.");
        }

        if (_options.Camera is { } camera && _cameraWorld is null)
        {
            _camera.Position = new Vector3(camera[0], camera[1], camera[2]);
            _camera.Yaw = camera[3];
            _camera.Pitch = camera[4];
        }
        else if (_client!.Objects.FirstOrDefault(obj => obj.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase)) is { } start)
        {
            var at = start.WorldMatrix.Translation;
            _camera.Position = new Vector3(at.X, at.Y, at.Z + EyeHeight);
            _camera.Yaw = 0;
            _camera.Pitch = 0;
        }

        _cameraWorld = _client!.WorldName;
    }

    // Читающий снимок реплики и существующего save: не задаёт игровой результат.
    private void CaptureCampaignRoute(string path)
    {
        var client = _client!;
        var snapshot = new System.Text.Json.Nodes.JsonObject
        {
            ["Client"] = _session!.ClientId, ["Tick"] = client.ServerTick, ["WorldNumber"] = client.WorldNumber,
            ["World"] = client.WorldName, ["Player"] = client.PlayerObject, ["Phase"] = _campaignWindow!.Phase,
            ["ResidentBspFiles"] = _renderer!.ResidentResources.BspFiles, ["ResidentBspMeshes"] = _renderer.ResidentResources.BspMeshes,
            ["ResidentModels"] = _renderer.ResidentResources.Models, ["ResidentTextures"] = _renderer.ResidentResources.Textures,
            ["ManagedBytes"] = GC.GetTotalMemory(forceFullCollection: false),
            ["Gold"] = client.Registry.Get(0, "GOLD"), ["Campaign"] = Node(client.Registry.Channel(2)),
            ["Scoreboard"] = Node(client.Registry.Channel(ClientRegistry.Scoreboard)),
        };
        File.WriteAllText(Path.ChangeExtension(path, ".json"), snapshot.ToJsonString());
        if (_options.SaveCampaign is { } save && File.Exists(save))
        { File.Copy(save, Path.ChangeExtension(path, ".save"), overwrite: false); }
        SaveScreenshot(path);

        static System.Text.Json.Nodes.JsonNode Node(Reclave.Formats.Registry.RegistryNode node) => new System.Text.Json.Nodes.JsonObject
        {
            ["Key"] = node.Key, ["Value"] = node.Value,
            ["Children"] = new System.Text.Json.Nodes.JsonArray([.. node.Children.Select(Node)]),
        };
    }

    /// <summary>Melee swings for the F9 dump: a bounded ring, the oldest lines dropped.</summary>
    private void CaptureMeleeTrace(string line)
    {
        if (_meleeTrace.Count > 60_000) { _meleeTrace.RemoveRange(0, 20_000); }
        _meleeTrace.Add(line);
    }

    /// <summary>F9: бой (персонажи и заметания оружия) и состояние ИИ в %TEMP% для ручной отладки.</summary>
    private void DumpAiDiagnostics(ServerWorld server)
    {
        var path = Path.Combine(Path.GetTempPath(), $"reclave-ai-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        using var writer = new StreamWriter(path);
        writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"world {server.WorldName} tick {server.Tick}"));
        writer.WriteLine("= characters =");
        foreach (var character in server.Objects.OfType<CharacterObject>().OrderBy(c => c.Index))
        {
            var at = server.WorldMatrix(character.Index).Translation;
            writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[{character.Index}] {character.Name} class {character.ClassName} player {character.PlayerNumber} team {character.Team} hp {character.State.Health} at ({at.X:0.0},{at.Y:0.0},{at.Z:0.0})"));
        }

        writer.WriteLine("= melee trace =");
        foreach (var line in _meleeTrace) { writer.WriteLine(line); }
        writer.WriteLine("= ai =");
        foreach (var character in AiWorld.Of(server).Characters.OrderBy(c => c.Index))
        { character.Brain.WriteDiagnostics(writer); }
        Console.WriteLine($"AI diagnostics: {path}");
    }

    // F12: a timestamped PNG in the screenshots folder; a bad folder never stops the game.
    private void SaveF12Screenshot()
    {
        string path;
        try { path = ScreenshotFiles.Reserve(_options.Screenshots, DateTime.Now); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { HostLog.WriteErrorLine($"screenshot: {e.Message}"); return; }
        SaveScreenshot(path);
    }

    // ReviewV3 №189: true — записан; false — ошибка уже показана, остаток удалён.
    // F12 терпит неудачу молча (игра продолжается), --screenshot ставит ExitCode = 1.
    private bool SaveScreenshot(string path) => ScreenshotFiles.SaveSafely(path, SaveScreenshotCore);

    private void SaveScreenshotCore(string path)
    {
        LogScreenshotHud("before");
        var width = GraphicsDevice.PresentationParameters.BackBufferWidth;
        var height = GraphicsDevice.PresentationParameters.BackBufferHeight;
        using var target = new RenderTarget2D(GraphicsDevice, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 4, RenderTargetUsage.DiscardContents);
        TextureBindings.Invalidate(GraphicsDevice);
        if (_options.TraceHud)
        {
            GraphicsDevice.SetRenderTarget(target);
            DrawScene(0, renderFade: false, hudBarsOnly: true);
            LogScreenshotHud("bars-only");
            GraphicsDevice.SetRenderTarget(null);
            using (var bars = File.Create(Path.ChangeExtension(path, ".bars-only.png")))
            { target.SaveAsPng(bars, width, height); }
            GraphicsDevice.SetRenderTarget(target);
            DrawScene(0, renderFade: false);
            LogScreenshotHud("without-fade");
            GraphicsDevice.SetRenderTarget(null);
            using var trace = File.Create(Path.ChangeExtension(path, ".without-fade.png"));
            target.SaveAsPng(trace, width, height);
        }
        GraphicsDevice.SetRenderTarget(target);
        DrawScene(0);
        LogScreenshotHud("after");
        GraphicsDevice.SetRenderTarget(null);
        using var file = File.Create(path);
        target.SaveAsPng(file, width, height);
        Console.WriteLine($"saved {path}");
    }

    private static void TraceCheckpointPrefab(CheckpointObject checkpoint, string stage)
    {
        var name = checkpoint.Name ?? ""; var separator = name.IndexOf('_');
        if (separator < 0) { return; }
        var prefix = name[..(separator + 1)];
        foreach (var part in checkpoint.World.Objects.Where(part => part.Name?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true))
        {
            Console.WriteLine($"Checkpoint effect {stage}: name={part.Name}; class={part.ClassName}; model={checkpoint.World.Resources.NameOf(part.Core.Model0)}; flags={(uint)part.Core.Flags:X8}; anim={part.Core.Anim0},{part.Core.Anim1}; data={part.Core.Data0}; sound={checkpoint.World.Resources.NameOf(part.Core.Sound0)}.");
        }
    }

    private void CaptureScoreboardTransition()
    {
        if (_guiRoute is null || _options.Screenshot is not { } path) { return; }
        if (_campaignWindow?.Phase != 10)
        { _scoreboardSaveCaptured = _scoreboardOutroCaptured = _scoreboardFailureCaptured = false; return; }
        string? suffix = null;
        if (_campaignWindow.SavingCampaign && !_scoreboardSaveCaptured)
        { _scoreboardSaveCaptured = true; suffix = ".saving.png"; }
        else if (_campaignWindow.ScoreboardBusy && !_campaignWindow.SavingCampaign && !_scoreboardOutroCaptured
            && _campaignWindow.ScoreboardVolume is > 0 and < 0.6f)
        { _scoreboardOutroCaptured = true; suffix = ".outro.png"; }
        else if (_campaignWindow.ScoreboardError.Length > 0 && !_scoreboardFailureCaptured)
        { _scoreboardFailureCaptured = true; suffix = ".error.png"; }
        if (suffix is not null) { SaveScreenshot(Path.ChangeExtension(path, suffix)); }
    }

    // Диагностический снимок связывает вид полос с подтверждённым состоянием, без изменения симуляции.
    private static void TraceOverlayPass(string name, MaterialPass pass)
    {
        if (!name.Equals("GUI_HUDHEALTH3_01", StringComparison.OrdinalIgnoreCase)) { return; }
        Console.WriteLine($"HUD health sampling: {GraphicsMeasurement.SamplingAndOutput()}.");
        Console.WriteLine($"HUD health channels: {GraphicsMeasurement.TextureChannels(pass.Unit0.Texture.GraphicsDevice)}.");
        Console.WriteLine($"HUD health pass: color {pass.Color}; binding {GraphicsMeasurement.TextureBinding(pass.Unit0.Texture)}.");
    }

    private sealed class HudTraceOverlay(IOverlaySink sink, bool barsOnly, SurfaceLibrary surfaces) : IOverlaySink
    {
        public float HudScale => sink.HudScale;
        public System.Numerics.Vector2 SurfaceSize(string name) => sink.SurfaceSize(name);
        public void Rectangle(System.Numerics.Vector4 rectangle, uint color) => sink.Rectangle(rectangle, color);
        public void Surface(string name, System.Numerics.Vector4 rectangle, uint color, float time, float fill = 1)
        {
            if (barsOnly && !name.StartsWith("GUI_HUD", StringComparison.Ordinal)) { return; }
            Console.WriteLine($"HUD draw surface: {name}; rectangle {rectangle}; color {color:X8}; time {time}; fill {fill}.");
            sink.Surface(name, rectangle, color, time, fill);
            if (name == "GUI_HUDHEALTH3_01" && surfaces.Surface(name) is { } material)
            {
                var passes = material.Passes(time, Vector2.One);
                if (!passes.IsEmpty)
                {
                    Console.WriteLine($"HUD health texture binding: {GraphicsMeasurement.TextureBinding(passes[0].Unit0.Texture)}.");
                }
            }
        }
        public void Model(string name, System.Numerics.Vector4 rectangle, float time) => sink.Model(name, rectangle, time);
        public void Text(string font, string text, System.Numerics.Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) =>
            sink.Text(font, text, position, size, color, width, centered, outline);
    }

    private void LogScreenshotHud(string phase)
    {
        if (_storybookMovie is { } book)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Storybook capture {phase}: id {_storybookId}; scene {_storybookScene}; start {_client!.Registry.GetInt(0, "STORYBOOKSTART")}; " +
                $"tick {_client.ServerTick}; seconds {book.Seconds:R}; frameSeconds {book.FrameSeconds:R}; " +
                $"pendingAudio {book.PendingAudioBuffers}; complete {book.Complete}; error {book.Error}."));
        }
        if (_frontend is { } frontend)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Frontend capture {phase}: window {frontend.Name}; active {frontend.ActiveWindow}; focus {frontend.DialogFocus}; " +
                $"capture {frontend.BindingCapture}; forward {_preferences.Binding("KB_MOVE_FWD")}; SFX {_preferences.SoundVolume:R}; " +
                $"dark {frontend.DarkCampaignUnlocked}; error {frontend.Error}."));
        }
        if (_server?[ServerWorld.GameObjectIndex] is GameObject diagnosticGame)
        {
            foreach (var record in diagnosticGame.Records.Values)
            {
                if (_server[record.Object] is CharacterObject actor)
                { Console.WriteLine($"Cheat capture {phase}: client={record.Client}; allowed={_server.PlayerOf(record.Client)?.Cheats}; giveall={(actor.State.Options & Reclave.Game.Characters.CharacterOptions.GiveAll) != 0}; received={_server.PlayerOf(record.Client)?.LastReceived}; applied={_server.PlayerOf(record.Client)?.LastControl}; queue={_server.PlayerOf(record.Client)?.Queue.Count}/{_server.PlayerOf(record.Client)?.Queue.Milliseconds}; inputPaused={_input?.Paused}; clientQueue={_client?.Controls.Count}/{_client?.Controls.Milliseconds}; phase={diagnosticGame.CampaignPhase}; result={diagnosticGame.LevelResult?.ToString(CultureInfo.InvariantCulture) ?? "none"}."); }
            }
        }
        if (_options.TraceHud && phase == "after" && _renderer?.Surfaces.Surface("GUI_HUDHEALTH3_01") is { } healthMaterial)
        {
            Console.WriteLine($"Health material capture: size {healthMaterial.ReferenceSize}; scale {_renderer.Overlay.HudScale}.");
            foreach (var pass in healthMaterial.Passes(0, Vector2.One))
            {
                var texture = pass.Unit0.Texture;
                var pixels = new Color[texture.Width * texture.Height];
                texture.GetData(pixels);
                var hash = System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()));
                Console.WriteLine($"Health pass capture: color {pass.Color}; texture {texture.Width}x{texture.Height}; hash {Convert.ToHexString(hash)}; matrix {pass.Unit0.Matrix}; blend {pass.Blend.ColorSourceBlend}/{pass.Blend.ColorDestinationBlend}.");
            }
        }
        if (_client is { } fadeClient)
        {
            var fade = CutscenePresentation.State(fadeClient);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Fade capture {phase}: color {fade.Color(fadeClient.ServerTick + fadeClient.Fraction):X8}; from {fade.FadeFrom:X8}; to {fade.FadeTo:X8}; start {fade.FadeStart}; milliseconds {fade.FadeMilliseconds}; mode {fade.GameMode}."));
        }
        if (_campaignWindow is { } campaign && _client is { } campaignClient)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Campaign capture {phase}: phase {campaign.Phase}; gold {campaignClient.Registry.Get(0, "GOLD")}; " +
                $"reply {campaignClient.Registry.Get(0, "CAMPAIGNACTIONREPLY")}; saving {campaign.SavingCampaign}; busy {campaign.ScoreboardBusy}; error {campaign.ScoreboardError}."));
        }
        if (_campaignWindow?.Phase == 10 && _client?.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD") is { } board)
        {
            var page = _campaignWindow.ScoreboardPages.ElementAtOrDefault(_campaignWindow.ScoreboardPage);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Scoreboard capture {phase}: sequence {board.GetValue("SEQUENCE")}; mode {board.GetValue("SCOREBOARDMODE")}; " +
                $"page {_campaignWindow.ScoreboardPage + 1}/{_campaignWindow.ScoreboardPages.Count}; type {page?.GetValue("TYPE")}; " +
                $"item type {page?.GetValue("ITEM_TYPE")}; model {page?.GetValue("MODEL")}; video {board.GetValue("VIDEO")}; " +
                $"seconds {_scoreboardMovie?.Seconds:R}; complete {_scoreboardMovie?.Complete}; " +
                $"frame {_scoreboardMovie?.FrameTexture?.Width}x{_scoreboardMovie?.FrameTexture?.Height}; " +
                $"saving {_campaignWindow.SavingCampaign}; busy {_campaignWindow.ScoreboardBusy}; volume {_campaignWindow.ScoreboardVolume:R}; " +
                $"reply {_client.Registry.Get(0, "CAMPAIGNACTIONREPLY")}; error {_campaignWindow.ScoreboardError}."));
        }
        if (_client?[_client.PlayerObject] is not { Class: CharacterClient } player) { return; }
        var state = System.Runtime.InteropServices.MemoryMarshal.Read<Reclave.Game.Characters.CharacterState>(player.State);
        var server = _server?[_client.PlayerObject] as CharacterObject;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"HUD capture {phase}: tick {_client.ServerTick}; fraction {_client.Fraction:R}; time {_client.Time:R}; player {_client.PlayerObject}; " +
            $"health {state.Health}/{state.MaxHealth}; mana {state.Mana}/{state.MaxMana}; mode {state.HudMode}; " +
            $"options {(uint)state.Options:X8}; flags {(uint)player.Core.Flags:X8}; server health {server?.State.Health}; server mana {server?.State.Mana}."));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"HUD notification capture {phase}: dialogue {_client.Resources.NameOf(state.PickupDialogue)}; line {state.PickupLine}; parameter {state.PickupParameter}; tick {state.PickupTick}; coins {state.HudCoins}; age {(_client.ServerTick + _client.Fraction - state.PickupTick) * 0.05f:R}."));
        var camera = View();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Camera capture {phase}: free {_free}; LOD FOV {camera.LodFieldOfView:R}; projection FOV {MathHelper.ToDegrees(camera.FieldOfView):R}; LOD offset {_settings.ModelLodOffset:R}."));
        if (_renderer is { } renderer)
        {
            Console.WriteLine($"Flare capture {phase}: enabled {_settings.Flares}; requests {renderer.FlareRequests}; drawn {renderer.FlaresDrawn}.");
            if (_options.TraceHud)
            {
                renderer.TraceFlares(phase);
                foreach (var light in _client.Objects.Concat(_client.ClientObjects).Where(obj => obj.Class is LightClient))
                {
                    var matrix = _client.InterpolatedMatrix(light);
                    var position = matrix.Translation;
                    var animation = LightFlare.TryAnimation(light.Core, matrix, _client.Eye, out var flare);
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"Flare light {phase}: index {light.Index}; position {position.X:R},{position.Y:R},{position.Z:R}; model {light.Core.Model0}; flags {(uint)light.Core.Flags:X8}; parentwait {light.WaitsForParent}; animation {animation}; size {flare.Anim0}; range {light.Core.Data5}; eye {_client.Eye.X:R},{_client.Eye.Y:R},{_client.Eye.Z:R}."));
                }
                if (_server is { } flareServer)
                {
                    var session = _network?.Sessions.FirstOrDefault(s => s.Id == _session?.ClientId);
                    foreach (var light in flareServer.Objects.OfType<LightObject>().Where(obj => obj.Core.Model0 != 0))
                    {
                        var position = flareServer.WorldMatrix(light.Index).Translation;
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"Flare interest {phase}: tick {flareServer.Tick}; index {light.Index}; position {position.X:R},{position.Y:R},{position.Z:R}; present {_client[light.Index] is not null}; wanted {session?.Wants(light.Index)}; current {session?.InCurrentSet(light.Index)}."));
                    }
                }
            }
        }
        var target = _client.Registry.GetInt(0, ClientRegistry.WindowCameraTarget);
        var generation = _client.Registry.GetInt(0, ClientRegistry.WindowCameraGeneration);
        var window = _client[target];
        var matches = !_free && _client.Registry.GetInt(0, ClientRegistry.ForceCameraTarget) == 0
            && window is not null && window.Generation == generation && _client.TryGetCamera(out var actual)
            && window.Class.TryCameraTarget(window, _client, out var expected) && actual.Matrix == expected;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Window camera capture {phase}: phase {_client.Registry.GetInt(0, "CAMPAIGNPHASE")}; target {target}/{generation}; " +
            $"class {window?.ClassName ?? "none"}; matches {matches}; cinematic {CutscenePresentation.Cinematic(_client)}."));
    }

    // Из ресурса вне списка переходим на первый или последний уровень.
    private string? SelectWorld(bool forward)
    {
        if (_worlds.Count == 0)
        {
            return null;
        }

        _worldIndex = _worldIndex < 0
            ? (forward ? 0 : _worlds.Count - 1)
            : (_worldIndex + (forward ? 1 : _worlds.Count - 1)) % _worlds.Count;
        _world = _worlds[_worldIndex];
        return _world;
    }

    private bool Pressed(KeyboardState keys, Keys key) => keys.IsKeyDown(key) && _previousKeys.IsKeyUp(key);

    // The campaign window shows a sent equipment command at once, until the server answers it.
    private void SendCampaignCommand(ServerSession session, string command)
    {
        // «Отменить» of the coop waiting screen: the guest disconnects, the host closes the game for all.
        if (command == CampaignWindow.LeaveGameCommand) { QuitMatchToMenu(FrontendWindow.MultiplayerWindow); return; }
        _campaignWindow?.Sent(command);
        session.GameCommand(command);
    }

    // A campaign started from the menu of a single world: what the keys had switched could not be
    // switched back there.
    private void UndoDebugKeys(ServerWorld? server, ClientWorld client)
    {
        _free = _options.Camera is not null;
        (_settings.Lightmaps, _settings.Sky, _settings.Fog) = (_options.Lightmaps, _options.Sky, _options.Fog);
        client.Prediction.Enabled = _options.Predict;
        if (server is not null && !_menuPaused) { server.PausedByHost = false; }
    }

    // ReviewV4 #242: key.ToString() allocated an enum name (and its reflection stub) on
    // every frame for every debug key; the names are cached after the first frame.
    private static readonly Dictionary<Keys, string> DebugKeyNames = [];
    private bool DebugPressed(KeyboardState keys, Keys key)
    {
        if (!DebugKeyNames.TryGetValue(key, out var name)) { DebugKeyNames[key] = name = key.ToString(); }
        return !_preferences.UsesBinding(name) && Pressed(keys, key);
    }
}
