using System.Globalization;
using System.Net;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Diagnostics;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Protocol;
using Reclave.Transport;
using Reclave.Transport.LiteNetLib;

namespace Reclave.Desktop;

/// <summary>
/// Сеть хоста: свой сервер (локальная очередь и, по --host или окну «Мультиплеер», UDP) или клиент
/// чужого сервера. Окно «Мультиплеер» меняет её без перезапуска: открывает UDP, ставит режим арены
/// или снимает свой сервер и подключается к чужому; неудачное подключение возвращает свою игру.
/// </summary>
internal sealed partial class DesktopGame
{
    private ResourceManager? _files;
    private LoopbackListener? _loopback;
    private LiteNetLibListener? _udp;

    // Подключение из окна «Мультиплеер»: закрытая сессия возвращает свою игру, а не завершает процесс.
    private bool _menuJoin;

    // Смена сети ждёт начала следующего кадра: Update держит ссылки на сервер, клиента и сессию.
    private Action? _pendingNetwork;

    private LanDiscovery? _lanSearch;
    private double _lanAskedAt, _lanStartedAt;
    private bool _lanFailed;
    private readonly Dictionary<string, (LanGame Game, double Seen)> _lanFound = [];

    private string PlayerName => _options.Name ?? (_preferences.PlayerName.Length > 0 ? _preferences.PlayerName : Environment.UserName);

    private void CreateServer(ResourceManager files)
    {
        var serverClasses = new ServerClassRegistry();
        GameServerClasses.Register(serverClasses);
        // --mode: the game object of Sv<game>.xrg with its keys (GameModes); else the campaign's.
        var mode = _options.Mode is { } modeName ? GameModes.Load(files, modeName, _options.ModeKeys) : null;
        _server = new ServerWorld(serverClasses, files, mode?.Options()) { Log = Console.WriteLine };
        if (mode is not null) { Console.WriteLine($"Режим {mode.Game}: объект игры {mode.GameClass}."); }
        _server.DiagnosticMeleeTrace = CaptureMeleeTrace;
        _network = new ServerNetwork(_server, new ServerNetworkOptions
        {
            ServerName = ServerTitle(),
            GameType = mode?.Game ?? "Campaign",
            Schema = Schema,
            Cheats = _options.Cheats,
            CheatsRemote = _options.CheatsRemote,
            RconPassword = _options.RconPassword,
        });

        // The host's own queue is the trusted one.
        _loopback = new LoopbackListener();
        _network.AddListener(_loopback, trusted: true);
    }

    private string ServerTitle() => $"{PlayerName}'s server";

    /// <summary>Открывает свой сервер другим по UDP (один раз за сервер).</summary>
    private void OpenUdp(IPEndPoint? endpoint = null)
    {
        if (_udp is null) { AcceptUdp(ListenUdp(endpoint)); }
    }

    /// <summary>Занимает порт; до <see cref="AcceptUdp"/> сервер никого с него не принимает.</summary>
    private LiteNetLibListener ListenUdp(IPEndPoint? endpoint = null)
    {
        if (_network is null) { throw new RemakeException("REMAKE_HOSTONLY"); }
        endpoint ??= _options.Host ?? new IPEndPoint(IPAddress.Any, LiteNetLibOptions.DefaultPort);
        try
        {
            return new LiteNetLibListener(endpoint.Port, endpoint.Address.Equals(IPAddress.Any) ? null : endpoint.Address,
                new LiteNetLibOptions { MaxIncomingMessage = ClientRules.MaxMessage }) { Answer = _network.Answer };
        }
        catch (InvalidOperationException e) { throw new RemakeException("REMAKE_PORTFAILED", e, endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
    }

    private void AcceptUdp(LiteNetLibListener udp)
    {
        _udp = udp;
        _network!.AddListener(udp);
        Console.WriteLine($"Open to others on UDP port {udp.Port}.");
    }

    private void CreateClient(ResourceManager files)
    {
        var clientClasses = new ClientClassRegistry();
        GameClientClasses.Register(clientClasses);
        var client = new ClientWorld(clientClasses, files) { Log = Console.WriteLine };
        _client = client;
        client.Prediction.Enabled = _options.Predict;
        client.Prediction.ShowMisses = _options.ShowMisses;
        var input = new ControlInput(client.Controls)
        {
            MouseSpeedX = _preferences.Presentation.MouseSpeedX,
            MouseSpeedY = _preferences.Presentation.MouseSpeedY,
        };
        _input = input;
        if (_options.ShowMisses)
        {
            client.Prediction.Checked = check =>
            {
                if (check.Distance <= ClientPrediction.MissTolerance) { return; }
                var fighting = PredictionMissClassification.Fighting(client, input.Buttons);
                var kind = PredictionMissClassification.Classify(client, check, fighting, 128).Kind;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"Промах: род={kind}, такт={check.Tick}, расстояние={check.Distance:0.######}, возраст_удара={check.ImpactAge}"));
            };
        }
    }

    // ReviewV5 #261 (N5-3): connect last - Hello leaves in the first Update right after
    // this, so the HelloWait of 3 s cannot expire while the catalog, the device and the world load.
    private void Connect(IPEndPoint? server)
    {
        IConnection connection;
        if (server is not null)
        {
            Console.WriteLine($"Connecting to {server}...");
            _connector = new LiteNetLibConnector(server);
            connection = _connector.Connection;
        }
        else
        {
            connection = _loopback!.Connect();
        }

        List<KeyValuePair<string, string>> variables = [new("NAME", PlayerName)];
        // The arena asks a client without a MODEL of its own in the window selectclass (decisions.md 44).
        variables.Add(_options.Model is { } model ? new("MODEL", model) : new(ArenaLoadouts.WindowVariable, "1"));
        if (_options.Team is { } team) { variables.Add(new("TEAM", team)); }

        _session = new ServerSession(_options.Link is { } link ? new LinkConditioner(connection, link, () => _now) : connection, _client!, new ClientSessionOptions
        {
            Variables = variables,
            Build = "reclave",
            Schema = Schema,
        })
        {
            Precache = _renderer,
            ConsoleOutput = line => Console.WriteLine($"> {ClientRules.Printable(line, int.MaxValue)}"),
        };
        _session.Start();
    }

    /// <summary>Отложенная смена сети — в начале кадра, до того как Update возьмёт ссылки.</summary>
    internal void ApplyPendingNetwork()
    {
        if (_pendingNetwork is not { } pending) { return; }
        _pendingNetwork = null;
        try { pending(); }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or ArgumentException or System.Net.Sockets.SocketException)
        {
            Console.WriteLine("Сеть: " + e.Message);
            if (_session is null) { SwitchNetwork(null); }
            _frontend!.ShowMultiplayerError(e.Message);
        }
    }

    /// <summary>Снимает текущую сеть и поднимает свою игру (<paramref name="server"/> null) или клиента чужой.</summary>
    private void SwitchNetwork(IPEndPoint? server)
    {
        StopNetwork();
        var files = _files!;
        RemakeException? portBusy = null;
        if (server is null)
        {
            CreateServer(files);
            // Порт --host мог занять другой процесс: своя игра всё равно возвращается, закрытая для других.
            if (_options.Host is { } host)
            {
                try { OpenUdp(host); }
                catch (RemakeException e) { portBusy = e; Console.WriteLine("Сеть: " + e.Message); }
            }
        }
        CreateClient(files);
        // Без рендера сеть меняют только тесты (HostNetworkTests): ему нужно графическое устройство.
        if (_renderer is { } renderer)
        {
            renderer.UnloadWorld();
            renderer.RegisterModels(_client!.Models);
            if (_server is not null) { _server.WorldUnloading += renderer.UnloadWorld; }
        }
        // Звук остаётся тем же: его устройство играет и видео меню; имена звуков он берёт у текущего клиента.
        if (_sound is { } sound) { sound.StopAll(); _client!.Sound = sound; _client.Music = sound; }
        _server?.ChangeWorld(_world);
        _frontend!.IsGuest = server is not null;
        Connect(server);
        if (portBusy is not null) { _frontend.Error = _frontend.Reason(portBusy); }
    }

    private void StopNetwork()
    {
        _session?.Disconnect("Left for another game.");
        _network?.Shutdown("The host left the game.");
        _session?.Dispose();
        _network?.Dispose();
        _connector?.Dispose();
        _session = null; _network = null; _connector = null; _server = null; _udp = null; _loopback = null;
        _cameraWorld = null; _enteredTick = -1; _menuCampaignPending = false; _menuPaused = false;
        _campaignWindow = null; _paused = false; _bossMeasure = null; _arena?.Close(); _arenaAsked = false;
        _networkClock.Restart();
    }

    /// <summary>
    /// Кооператив: обычные «Новая игра»/«Загрузка», но начатая кампания открывается другим
    /// (<see cref="StartMenuCampaign"/>). Раньше начала гостю входить некуда.
    /// </summary>
    private void HostCoop(string kind)
    {
        if (_server is null || _network is null) { throw new ArgumentException("Создать игру может только ведущий."); }
        _network.ServerName = ServerTitle();
        _session!.SendVariables([new("NAME", PlayerName)]);
        _frontend!.Open(kind == "load" ? "LOADGAME" : "SELECTDIFFICULTY");
        _frontend.Status = "";
        _frontend.HostingCoop = true;
        Console.WriteLine($"Мультиплеер: выбор кампании кооператива ({kind}).");
    }

    /// <summary>
    /// Арена: режим DM/TeamDM (Sv&lt;режим&gt;.xrg) на выбранной карте того же сервера, открытого другим
    /// на UDP-порту окна («режим|карта|порт»; без порта — --host или 28000).
    /// </summary>
    private void HostArena(string argument)
    {
        if (_server is null || _network is null) { throw new ArgumentException("Создать игру может только ведущий."); }
        var parts = argument.Split('|');
        if (parts.Length is not (2 or 3) || !GameModes.Games.Contains(parts[0], StringComparer.OrdinalIgnoreCase))
        { throw new ArgumentException("Неизвестный режим арены: " + argument); }
        IPEndPoint? endpoint = null;
        if (parts.Length == 3)
        {
            if (!FrontendWindow.ValidPort(parts[2], out var port)) { throw new ArgumentException("Неверный порт арены: " + parts[2]); }
            endpoint = new IPEndPoint(_options.Host?.Address ?? IPAddress.Any, port);
            if (_udp is not null && _udp.Port != port)
            { throw new RemakeException("REMAKE_ALREADYOPEN", _udp.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        }
        if (!FrontendWindow.ArenaMapsFor(parts[0]).Any(map => map.World.Equals(parts[1], StringComparison.OrdinalIgnoreCase)))
        { throw new ArgumentException($"Карта {parts[1]} не для режима {parts[0]}."); }
        if (_files!.GetWorld(parts[1]) is null) { throw new RemakeException("REMAKE_NOMAP", parts[1]); }
        var mode = GameModes.Load(_files, parts[0], _options.ModeKeys);
        OpenUdp(endpoint);
        _server.UseGame(mode.GameClass, mode.Keys);
        _network.GameType = mode.Game;
        _network.ServerName = ServerTitle();
        _session!.SendVariables([new("NAME", PlayerName)]);
        _server.RequestWorldChange(parts[1]);
        _frontend!.Close();
        Console.WriteLine($"Мультиплеер: арена {mode.Game} ({mode.GameClass}) на карте {parts[1]}.");
    }

    /// <summary>
    /// «Выход в меню» матча или кампании: гость отключается, хост арены или кооператива закрывает игру другим, и своя игра
    /// возвращается в начальный мир с главным меню. Иначе окно «Мультиплеер» видело прежнюю сессию
    /// подключения и сразу закрывалось обратно в матч. Матч без сети (--mode) просто открывает меню.
    /// </summary>
    private void QuitMatchToMenu(string window = "MENU")
    {
        if (!_frontend!.IsGuest && _udp is null) { _frontend.Open(window); return; }
        // Ведущий кооператива сохраняет кампанию, как quitcampaign: вместе с сетью закрывается и его сервер.
        if (_server?[ServerWorld.GameObjectIndex] is GameObject game && !game.SaveBeforeLeaving()) { _frontend.Close(); return; }
        _menuJoin = false;
        _frontend.Close();
        _pendingNetwork = () => { SwitchNetwork(null); _frontend!.Open(window); };
        Console.WriteLine("Мультиплеер: выход из сетевой игры в меню.");
    }

    private void JoinGame(string address)
    {
        var endpoint = DesktopOptions.ParseAddress(address);
        SwitchNetwork(endpoint);
        _menuJoin = true;
        _frontend!.ShowConnecting();
        Console.WriteLine($"Мультиплеер: подключение к {endpoint}.");
    }

    private void CancelMenuJoin()
    {
        _menuJoin = false;
        SwitchNetwork(null);
        Console.WriteLine("Мультиплеер: подключение отменено.");
    }

    /// <summary>
    /// Сессия чужой игры закрылась (не подключились, сервер ушёл): своя игра возвращается, окно
    /// «Мультиплеер» показывает причину. Возвращает false, если подключение было не из окна.
    /// </summary>
    private bool ReturnFromMenuJoin(ServerSession session)
    {
        if (!_menuJoin) { return false; }
        _menuJoin = false;
        var reason = session.CloseReason ?? "";
        Console.WriteLine("Мультиплеер: сессия закрыта: " + reason);
        _pendingNetwork = () => { SwitchNetwork(null); _frontend!.ShowMultiplayerError(reason); };
        return true;
    }

    /// <summary>Подключение из окна вошло в игру — окно закрывается.</summary>
    private void CompleteMenuJoin(ServerSession session)
    {
        if (_menuJoin && session.State == SessionState.InGame && _frontend!.Name == FrontendWindow.MultiplayerWindow)
        { _frontend.Close(); }
    }

    /// <summary>Поиск игр локальной сети, пока открыт список «Присоединиться»: запрос раз в 2 с.</summary>
    private void UpdateLanSearch()
    {
        var window = _frontend!;
        if (!window.LanSearchActive)
        {
            if (_lanSearch is not null) { _lanSearch.Dispose(); _lanSearch = null; _lanFound.Clear(); }
            _lanFailed = false;
            return;
        }
        if (_lanFailed) { return; }
        if (_lanSearch is null)
        {
            // Не вышло — до следующего открытия списка больше не пробуем: иначе сокет и ошибка каждый кадр.
            try { _lanSearch = new LanDiscovery(); }
            catch (InvalidOperationException e) { _lanFailed = true; window.Error = window.Reason(e); return; }
            _lanStartedAt = _now; _lanAskedAt = double.NegativeInfinity; _lanFound.Clear();
        }
        if (_now - _lanAskedAt >= 2) { _lanSearch.Broadcast(ServerInfo.Request()); _lanAskedAt = _now; }
        _lanSearch.Poll();
        foreach (var (from, answer) in _lanSearch.Answers)
        {
            if (!ServerInfo.TryReadSchema(answer, out var schema)) { continue; }
            var address = from.ToString();
            LanGame game;
            if (schema != Schema) { game = new LanGame(address, address, "", "", 0, 0, false); }
            else
            {
                try
                {
                    var info = ServerInfo.Read(answer);
                    game = new LanGame(address, ClientRules.Printable(info.Name, 40), info.GameType, info.World, info.Clients, info.MaxClients, true);
                }
                catch (ProtocolException) { continue; }
            }
            _lanFound[address] = (game, _now);
        }
        _lanSearch.Answers.Clear();
        // Игра, не отвечавшая два запроса подряд, ушла.
        foreach (var gone in _lanFound.Where(pair => _now - pair.Value.Seen > 5).Select(pair => pair.Key).ToArray()) { _lanFound.Remove(gone); }
        var games = LanGame.WithoutDuplicates(_lanFound.Values.Select(entry => entry.Game)).OrderBy(game => game.Name, StringComparer.OrdinalIgnoreCase).ThenBy(game => game.Address, StringComparer.Ordinal).ToArray();
        window.SetLanGames(games, _now - _lanStartedAt >= 1.5);
    }

    private void OnTextInput(object? sender, Microsoft.Xna.Framework.TextInputEventArgs e)
    {
        // Backspace идёт клавишей (HandleFrontend), управляющие символы ввода не печатаются.
        if (IsActive && _frontend is { } window && (window.TextEditing || window.AcceptsName) && !char.IsControl(e.Character)) { window.TypeText(e.Character); }
    }
}
