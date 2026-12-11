using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Numerics;
using Reclave.Engine;

namespace Reclave.Game.Client;

/// <summary>Игра в локальной сети, ответившая на поиск: адрес для подключения и её ServerInfo.</summary>
public readonly record struct LanGame(string Address, string Name, string GameType, string World, int Clients, int MaxClients, bool Compatible)
{
    /// <summary>
    /// Поиск идёт широковещанием IPv4 и многоадресной рассылкой IPv6, и один хост отвечает дважды —
    /// с 192.168.x.x и с fe80::…. Ответ IPv6 убирается, если та же игра (имя, режим, карта, порт)
    /// ответила по IPv4; две разные игры с одним именем на разных адресах IPv4 остаются обе.
    /// </summary>
    public static IReadOnlyList<LanGame> WithoutDuplicates(IEnumerable<LanGame> games)
    {
        var list = games.ToList();
        var ipv4 = list.Where(game => Family(game) == System.Net.Sockets.AddressFamily.InterNetwork).Select(Key).ToHashSet();
        return [.. list.Where(game => Family(game) != System.Net.Sockets.AddressFamily.InterNetworkV6 || !ipv4.Contains(Key(game)))];

        static System.Net.Sockets.AddressFamily? Family(LanGame game) =>
            IPEndPoint.TryParse(game.Address, out var endpoint) ? endpoint.Address.IsIPv4MappedToIPv6 ? System.Net.Sockets.AddressFamily.InterNetwork : endpoint.AddressFamily : null;
        static (string, string, string, int, bool, int) Key(LanGame game) =>
            (game.Name, game.GameType, game.World, game.MaxClients, game.Compatible, IPEndPoint.TryParse(game.Address, out var endpoint) ? endpoint.Port : -1);
    }
}

/// <summary>
/// Окно «Мультиплеер» — своё у ремейка (в P3Wnd его нет): фон, видео и рамки фокуса окна настроек.
/// Левая колонка — «Создать», «Присоединиться», внизу имя игрока; средняя — кооператив/арена
/// или игры локальной сети и «Подключиться по IP»; правая — новая игра/загрузка или поле IP.
/// Арена идёт шагами (владелец, 2026-11-30): левая колонка становится цепочкой выбранного
/// («Создать», «PvP Arena», режим) без выбора, средняя предлагает режим, затем карту, правая —
/// «Запуск», подпись «IP-порт» и поле порта. «Назад» снимает последний шаг. Действия уходят хосту
/// командами hostcoop, hostarena и join; новое имя и порт хост сохраняет по
/// <see cref="FrontendWindow.TakePreferencesDirty"/>.
/// </summary>
public sealed partial class FrontendWindow
{
    public const string MultiplayerWindow = "MULTIPLAYER";

    /// <summary>
    /// Карты арены — три карты мультиплеера оригинала (multiplayer.md: Eam2, Eam3, Eam4). Eam4 «The Duel» —
    /// дуэль на двоих с двумя мостами, командного боя на ней нет (владелец, 2026-11-29): только DM.
    /// Lexe — карта выживания кампании, только для TeamDM (владелец, 2026-12-04); все её 8 стартов
    /// светлые, поэтому тёмные появляются на случайном старте любой команды.
    /// </summary>
    public static readonly ImmutableArray<(string World, string Title, bool Deathmatch, bool TeamBattle)> ArenaMaps =
        [("Eam2", "Belle Isle", true, true), ("Eam3", "Tolvfors", true, true), ("Eam4", "The Duel", true, false), ("Lexe", "Lexe", false, true)];

    /// <summary>Карты выбранного режима арены: DM — без Lexe, TeamDM — без дуэли.</summary>
    public static ImmutableArray<(string World, string Title, bool Deathmatch, bool TeamBattle)> ArenaMapsFor(string mode) =>
        [.. ArenaMaps.Where(map => mode.Equals("TeamDM", StringComparison.OrdinalIgnoreCase) ? map.TeamBattle : map.Deathmatch)];

    private const int MultiplayerRows = 6;
    /// <summary>IPv4 и необязательный порт: «255.255.255.255:65535».</summary>
    private const int MaxIpLength = 21;
    private const int MaxPortLength = 5;
    private const string SelectedColor = "0xFFF5D7BE";

    public enum MultiplayerView { None, Host, Join }

    private MultiplayerView _mpView;
    private int _mpHostChoice = -1;
    private string _mpArenaMode = "";
    private int _mpMap = -1;
    private string _mpPortDraft = "";
    private bool _mpIpOpen;
    private string _mpIp = "";
    private string _mpEditing = "";
    private string _mpNameDraft = "";
    private IReadOnlyList<LanGame> _lanGames = [];
    private bool _lanSearched;
    private bool _preferencesDirty;

    public MultiplayerView MultiplayerMode => Name == MultiplayerWindow ? _mpView : MultiplayerView.None;

    /// <summary>Хост ищет игры в локальной сети, пока открыт список «Присоединиться».</summary>
    public bool LanSearchActive => Name == MultiplayerWindow && _mpView == MultiplayerView.Join;

    /// <summary>Идёт ввод текста (имя, IP или порт): хост отдаёт окну набранные символы.</summary>
    public bool TextEditing => Name == MultiplayerWindow && _mpEditing.Length > 0;
    public string EditingField => TextEditing ? _mpEditing : "";
    public string IpAddress => _mpIp;

    /// <summary>Настройки изменились (имя игрока); хост сохраняет их и сбрасывает флаг.</summary>
    public bool TakePreferencesDirty() { var dirty = _preferencesDirty; _preferencesDirty = false; return dirty; }

    /// <summary>Результат поиска; <paramref name="complete"/> — первый опрос закончен (иначе «Поиск игр...»).</summary>
    public void SetLanGames(IReadOnlyList<LanGame> games, bool complete)
    {
        var changed = complete != _lanSearched || games.Count != _lanGames.Count || !games.SequenceEqual(_lanGames);
        _lanGames = games; _lanSearched = complete;
        if (changed && LanSearchActive) { RefreshMultiplayer(); }
    }

    /// <summary>Подключение не удалось: хост вернул локальную игру и снова открывает окно с причиной.</summary>
    public void ShowMultiplayerError(string reason)
    {
        if (Name != MultiplayerWindow) { Open(MultiplayerWindow); }
        _mpView = MultiplayerView.Join; _mpConnecting = false; RefreshMultiplayer();
        Status = ""; Error = text.Format("§LREMAKE_CONNECTFAILED", text.Reason(reason));
    }

    /// <summary>Хост начал подключение: окно показывает «Соединение...» до входа в игру.</summary>
    public void ShowConnecting()
    {
        Error = ""; Status = text.Format("§LMENU_CONNECTING");
        _mpConnecting = Name == MultiplayerWindow;
    }

    // Идёт подключение: окно принимает только отказ от него — Escape или «Назад».
    private bool _mpConnecting;

    private FrontendAction CancelConnecting()
    {
        _mpConnecting = false; Status = ""; _sounds.Enqueue("menu_ok");
        return new FrontendAction("canceljoin");
    }

    private void ResetMultiplayer()
    {
        _mpView = MultiplayerView.None; _mpHostChoice = -1; _mpArenaMode = ""; _mpMap = -1; _mpIpOpen = false;
        _mpEditing = ""; _mpNameDraft = ""; _mpPortDraft = ""; _lanGames = []; _lanSearched = false; Status = "";
        _mpConnecting = false;
    }

    private void OpenMultiplayer()
    {
        if (_preferences.EnsurePlayerName(() => Environment.UserName, new Random())) { _preferencesDirty = true; }
        CancelPointer(); _sounds.Enqueue("menu_ok"); Open(MultiplayerWindow);
    }

    private void BuildMultiplayer()
    {
        for (var i = _data!.Children.Count - 1; i >= 0; i--)
        { if (_data.Children[i].Key.Equals("WINDOW", StringComparison.OrdinalIgnoreCase)) { _data.RemoveAt(i); } }
        AddButton("MP_TITLE", "§Z24§LREMAKE_MULTIPLAYER", new Vector4(0, 21, 640, 30));
        var title = _data.Children[^1]; title.SetValue("CLASSNAME", "P3Text");
        title.SetValue("STYLE", "NOCLIPPING"); title.SetValue("TEXTSTYLE", "TEXT_CENTER,TEXT_SHADOW");

        // Левая колонка: две верхние строки — выбор (у арены — цепочка выбранного), две нижние — имя игрока.
        if (ArenaSteps)
        {
            AddLeft("MP_STEP_HOST", "§LREMAKE_HOST", 0, button: false, true);
            AddLeft("MP_STEP_ARENA", "§LREMAKE_ARENA", 1, button: false, true);
            if (_mpArenaMode.Length > 0) { AddLeft("MP_STEP_MODE", ModeLabel(_mpArenaMode), 2, button: false, true); }
        }
        else
        {
            AddLeft("MP_HOST", "§LREMAKE_HOST", 0, button: true, _mpView == MultiplayerView.Host);
            AddLeft("MP_JOIN", "§LMENU_JOIN", 1, button: true, _mpView == MultiplayerView.Join);
        }
        AddLeft("MP_NAMELABEL", "§LMENU_PLAYERNAME", MultiplayerRows - 2, button: false, false);
        var name = _mpEditing == "NAME" ? Editing(_mpNameDraft) : _preferences.PlayerName;
        AddLeft("MP_NAME", Literal(name), MultiplayerRows - 1, button: true, _mpEditing == "NAME");

        if (ArenaSteps)
        {
            if (_mpArenaMode.Length == 0)
            {
                AddMiddle("MP_MODE_DM", ModeLabel("DM"), 0, false);
                AddMiddle("MP_MODE_TEAMDM", ModeLabel("TeamDM"), 1, false);
            }
            else
            {
                var maps = ArenaMapsFor(_mpArenaMode);
                for (var i = 0; i < maps.Length; i++)
                { AddMiddle("MP_MAP_" + i.ToString(CultureInfo.InvariantCulture), Literal(maps[i].Title), i, i == _mpMap); }
            }
            if (_mpMap >= 0)
            {
                AddRight("MP_LAUNCH", "§LREMAKE_LAUNCH", 0, false);
                AddRight("MP_PORTLABEL", "§LREMAKE_IPPORT", 1, false, button: false);
                var port = _mpEditing == "PORT" ? Editing(_mpPortDraft) : _preferences.HostPort.ToString(CultureInfo.InvariantCulture);
                AddRight("MP_PORT", port, 2, _mpEditing == "PORT");
            }
        }
        else if (_mpView == MultiplayerView.Host)
        {
            AddMiddle("MP_COOP", "§LREMAKE_COOP", 0, _mpHostChoice == 0);
            AddMiddle("MP_ARENA", "§LREMAKE_ARENA", 1, _mpHostChoice == 1);
            if (_mpHostChoice == 0)
            {
                AddRight("MP_NEWGAME", "§LMENU_NEWGAME", 0, false);
                AddRight("MP_LOADGAME", "§LMENU_LOADGAME", 1, false);
                if (_saves.Count == 0) { DisableOptionNode(); }
            }
        }
        else if (_mpView == MultiplayerView.Join)
        {
            // Первая строка — заголовок «Список игр», игры — в строках 1–4, последняя — «Подключиться по IP».
            AddMiddle("MP_GAMELIST", "§LREMAKE_GAMELIST", 0, true);
            _data.Children[^1].SetValue("CLASSNAME", "P3Text");
            var shown = Math.Min(_lanGames.Count, MultiplayerRows - 2);
            for (var i = 0; i < shown; i++)
            {
                var game = _lanGames[i];
                var label = game.Compatible
                    ? string.Create(CultureInfo.InvariantCulture, $"{game.Name} ({game.Clients}/{game.MaxClients})")
                    : game.Name + " — " + text.Format("§LREMAKE_OTHERVERSION");
                AddMiddle("MP_GAME_" + i.ToString(CultureInfo.InvariantCulture), Literal(label), i + 1, false);
                if (!game.Compatible) { DisableOptionNode(); }
            }
            if (shown == 0)
            {
                AddMiddle("MP_LANSTATUS", _lanSearched ? "§LREMAKE_NOGAMES" : "§LREMAKE_SEARCHING", 1, false);
                _data.Children[^1].SetValue("CLASSNAME", "P3Text");
            }
            AddMiddle("MP_CONNECTIP", "§LREMAKE_CONNECTIP", MultiplayerRows - 1, _mpIpOpen);
            if (_mpIpOpen)
            {
                var ip = _mpEditing == "IP" ? Editing(_mpIp) : _mpIp.Length > 0 ? _mpIp : "§LMENU_IPADDR";
                AddRight("MP_IP", _mpIp.Length > 0 || _mpEditing == "IP" ? Literal(ip) : ip, MultiplayerRows - 1, _mpEditing == "IP");
            }
        }
        AddOptionNode("BACK", "§LMENU_BACK", new Vector4(220, 420, 200, 28), true);
    }

    /// <summary>Арена выбрана в «Создать»: колонки идут шагами режим → карта → запуск.</summary>
    private bool ArenaSteps => _mpView == MultiplayerView.Host && _mpHostChoice == 1;

    private static string ModeLabel(string mode) => mode == "TeamDM" ? "§LSCORE_TDM" : "§LSCORE_DM";

    /// <summary>Поле в режиме ввода: в шрифте Clairvaux нет «_» и «|», поэтому текст берётся в «&lt;&gt;».</summary>
    private static string Editing(string value) => "<" + value + ">";

    /// <summary>Текст игрока и сети не разбирается как коды §: имя «§Lx» остаётся буквальным.</summary>
    private static string Literal(string value) => value.Replace("§", "", StringComparison.Ordinal);

    private void AddLeft(string id, string label, int row, bool button, bool selected)
    {
        AddOptionNode(id, label, LeftBounds(row), button);
        if (selected) { _data!.Children[^1].SetValue("TEXTCOLOR_BG", SelectedColor); }
    }

    private void AddMiddle(string id, string label, int row, bool selected)
    {
        AddOptionNode(id, label, new Vector4(238, 86 + 55 * row, 189, 20), true);
        if (selected) { _data!.Children[^1].SetValue("TEXTCOLOR_BG", SelectedColor); }
    }

    private void AddRight(string id, string label, int row, bool selected, bool button = true)
    {
        AddOptionNode(id, label, new Vector4(436, OptionsAnimation.ValueY(row) + 6, 160, 20), button);
        if (selected) { _data!.Children[^1].SetValue("TEXTCOLOR_BG", SelectedColor); }
    }

    private static Vector4 LeftBounds(int row) => new(40, 84 + 55 * row, 129, 20);

    private static bool MultiplayerCategory(string focus) => focus is "MP_HOST" or "MP_JOIN" or "MP_NAME";

    private Vector4? MultiplayerSelectedCategory() => _mpView switch
    {
        // У арены рамка стоит на последнем шаге цепочки.
        MultiplayerView.Host when ArenaSteps => LeftBounds(_mpArenaMode.Length > 0 ? 2 : 1),
        MultiplayerView.Host => LeftBounds(0),
        MultiplayerView.Join => LeftBounds(1),
        _ => null,
    };

    private void RefreshMultiplayer(string? focus = null)
    {
        if (Name != MultiplayerWindow || _data is null) { return; }
        focus ??= _gui?.Focus;
        CancelPointer(); BuildMultiplayer(); _gui = new GuiWindow(_data);
        if (focus is null || !_gui.SetFocus(focus)) { _gui.SetFocus(DefaultMultiplayerFocus()); }
        FocusMenu();
    }

    private string DefaultMultiplayerFocus() =>
        ArenaSteps ? _mpMap >= 0 ? "MP_LAUNCH" : _mpArenaMode.Length > 0 ? "MP_MAP_0" : "MP_MODE_DM"
        : _mpView == MultiplayerView.Join ? "MP_JOIN" : "MP_HOST";

    private FrontendAction? SelectMultiplayer(string id)
    {
        if (_mpConnecting) { return id == "BACK" ? CancelConnecting() : null; }
        // Щелчок мимо поля завершает ввод: имя и порт сохраняются, IP остаётся набранным, но не подключает;
        // неверный порт не запускает арену.
        if (TextEditing && id != EditingNode())
        {
            if (_mpEditing == "PORT") { if (!CommitPort() && id == "MP_LAUNCH") { return null; } }
            else { CommitEditing(connect: false); }
        }
        switch (id)
        {
            case "BACK":
                MultiplayerBack(); return null;
            case "MP_HOST":
                _mpView = MultiplayerView.Host; _mpHostChoice = -1; _mpArenaMode = ""; _mpMap = -1; Error = "";
                _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_HOST"); return null;
            case "MP_JOIN":
                _mpView = MultiplayerView.Join; _mpIpOpen = false; _lanSearched = false; _lanGames = []; Error = "";
                _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_JOIN"); return null;
            case "MP_NAME":
                if (_mpEditing == "NAME") { return CommitEditing(); }
                _mpEditing = "NAME"; _mpNameDraft = _preferences.PlayerName; Error = "";
                _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_NAME"); return null;
            case "MP_COOP" or "MP_ARENA" when _mpView == MultiplayerView.Host && !ArenaSteps:
                _mpHostChoice = id == "MP_COOP" ? 0 : 1; _mpArenaMode = ""; _mpMap = -1;
                _sounds.Enqueue("menu_ok"); RefreshMultiplayer(id == "MP_COOP" ? id : "MP_MODE_DM"); return null;
            case "MP_NEWGAME" when _mpHostChoice == 0:
                return HostAction(new FrontendAction("hostcoop", "new"));
            case "MP_LOADGAME" when _mpHostChoice == 0:
                if (_saves.Count == 0) { Error = text.Format("§LREMAKE_NOSAVES"); _sounds.Enqueue("gui_error"); return null; }
                return HostAction(new FrontendAction("hostcoop", "load"));
            case "MP_MODE_DM" or "MP_MODE_TEAMDM" when ArenaSteps && _mpArenaMode.Length == 0:
                _mpArenaMode = id == "MP_MODE_DM" ? "DM" : "TeamDM"; _mpMap = -1;
                _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_MAP_0"); return null;
            case "MP_LAUNCH" when ArenaSteps && _mpMap >= 0:
                return HostAction(new FrontendAction("hostarena", string.Create(CultureInfo.InvariantCulture,
                    $"{_mpArenaMode}|{ArenaMapsFor(_mpArenaMode)[_mpMap].World}|{_preferences.HostPort}")));
            case "MP_PORT" when ArenaSteps && _mpMap >= 0:
                if (_mpEditing == "PORT") { CommitPort(); return null; }
                _mpEditing = "PORT"; _mpPortDraft = _preferences.HostPort.ToString(CultureInfo.InvariantCulture); Error = "";
                _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_PORT"); return null;
            case "MP_CONNECTIP" when _mpView == MultiplayerView.Join:
                _mpIpOpen = true; _mpEditing = "IP"; Error = "";
                _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_IP"); return null;
            case "MP_IP" when _mpIpOpen:
                if (_mpEditing == "IP") { return CommitEditing(); }
                _mpEditing = "IP"; _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_IP"); return null;
        }
        if (id.StartsWith("MP_MAP_", StringComparison.Ordinal) && ArenaSteps && _mpArenaMode.Length > 0
            && int.TryParse(id.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out var map) && (uint)map < ArenaMapsFor(_mpArenaMode).Length)
        { _mpMap = map; _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_LAUNCH"); return null; }
        if (id.StartsWith("MP_GAME_", StringComparison.Ordinal) && _mpView == MultiplayerView.Join
            && int.TryParse(id.AsSpan(8), NumberStyles.None, CultureInfo.InvariantCulture, out var index) && (uint)index < _lanGames.Count)
        {
            if (!_lanGames[index].Compatible) { _sounds.Enqueue("gui_error"); return null; }
            return HostAction(new FrontendAction("join", _lanGames[index].Address));
        }
        return null;
    }

    private string EditingNode() => _mpEditing switch { "NAME" => "MP_NAME", "IP" => "MP_IP", "PORT" => "MP_PORT", _ => "" };

    private FrontendAction? HostAction(FrontendAction action)
    {
        if (_preferences.PlayerName.Length == 0) { Error = text.Format("§LREMAKE_BADNAME"); _sounds.Enqueue("gui_error"); return null; }
        _sounds.Enqueue("menu_ok");
        return action;
    }

    /// <summary>Символ из ввода текста хоста; '\b' стирает последний. Окно NEWGAME набирает им имя новой игры.</summary>
    public void TypeText(char c)
    {
        if (NewGameAnimation is not null) { TypeNewGame(c); return; }
        if (!TextEditing || InfoScreenOpen || DialogOpen) { return; }
        if (c == '\b') { EraseText(); return; }
        if (_mpEditing == "NAME")
        {
            if (char.IsControl(c) || c == '§' || _mpNameDraft.Length >= PlayerPreferences.MaxPlayerName) { return; }
            _mpNameDraft += c;
        }
        else if (_mpEditing == "PORT")
        {
            if (!char.IsAsciiDigit(c) || _mpPortDraft.Length >= MaxPortLength) { return; }
            _mpPortDraft += c;
        }
        else
        {
            if (!(char.IsAsciiDigit(c) || c == '.' || c == ':') || _mpIp.Length >= MaxIpLength) { return; }
            _mpIp += c;
        }
        RefreshMultiplayer();
    }

    public void EraseText()
    {
        if (!TextEditing) { return; }
        if (_mpEditing == "NAME" && _mpNameDraft.Length > 0) { _mpNameDraft = _mpNameDraft[..^1]; }
        else if (_mpEditing == "IP" && _mpIp.Length > 0) { _mpIp = _mpIp[..^1]; }
        else if (_mpEditing == "PORT" && _mpPortDraft.Length > 0) { _mpPortDraft = _mpPortDraft[..^1]; }
        RefreshMultiplayer();
    }

    /// <summary>Enter в поле: имя и порт сохраняются, IP подключает (<paramref name="connect"/>).</summary>
    private FrontendAction? CommitEditing(bool connect = true)
    {
        if (_mpEditing == "PORT") { CommitPort(); return null; }
        var field = _mpEditing; _mpEditing = "";
        if (field == "NAME")
        {
            var name = PlayerPreferences.CleanPlayerName(_mpNameDraft);
            if (name.Length == 0) { Error = text.Format("§LREMAKE_BADNAME"); _sounds.Enqueue("gui_error"); RefreshMultiplayer(); return null; }
            if (name != _preferences.PlayerName) { _preferences.SetPlayerName(name); _preferencesDirty = true; }
            Error = ""; _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_NAME");
            return null;
        }
        if (field == "IP")
        {
            RefreshMultiplayer("MP_IP");
            if (!connect) { return null; }
            if (!ValidIp(_mpIp)) { Error = text.Format("§LREMAKE_BADIP"); _sounds.Enqueue("gui_error"); return null; }
            Error = "";
            return HostAction(new FrontendAction("join", _mpIp));
        }
        return null;
    }

    /// <summary>Порт окончен: верный (1–65535) сохраняется в настройках, неверный оставляет прежний с ошибкой.</summary>
    private bool CommitPort()
    {
        _mpEditing = "";
        if (!ValidPort(_mpPortDraft, out var port))
        { Error = text.Format("§LREMAKE_BADPORT"); _sounds.Enqueue("gui_error"); RefreshMultiplayer("MP_PORT"); return false; }
        if (port != _preferences.HostPort) { _preferences.SetHostPort(port); _preferencesDirty = true; }
        Error = ""; _sounds.Enqueue("menu_ok"); RefreshMultiplayer("MP_PORT");
        return true;
    }

    /// <summary>UDP-порт 1–65535 из одних цифр.</summary>
    public static bool ValidPort(string value, out int port)
    {
        port = 0;
        return value.Length is > 0 and <= MaxPortLength && value.All(char.IsAsciiDigit)
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;
    }

    /// <summary>
    /// IPv4 из четырёх чисел 0–255 и необязательный «:порт» — поле принимает только цифры, точки и
    /// двоеточие; порт нужен, когда арена открыта не на 28000.
    /// </summary>
    public static bool ValidIp(string value)
    {
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            if (!ValidPort(value[(colon + 1)..], out _)) { return false; }
            value = value[..colon];
        }
        var parts = value.Split('.');
        return parts.Length == 4 && parts.All(part => part.Length is > 0 and <= 3 && part.All(char.IsAsciiDigit)
            && int.Parse(part, CultureInfo.InvariantCulture) <= 255) && IPAddress.TryParse(value, out _);
    }

    /// <summary>Escape: ввод отменяется, иначе окно закрывается к главному меню.</summary>
    private void MultiplayerBack()
    {
        if (TextEditing)
        {
            var node = EditingNode();
            if (_mpEditing == "NAME") { _mpNameDraft = _preferences.PlayerName; }
            _mpEditing = ""; RefreshMultiplayer(node); return;
        }
        // Арена: «Назад» снимает последний шаг — карту, режим, затем саму арену.
        if (ArenaSteps)
        {
            string focus;
            if (_mpMap >= 0) { focus = "MP_MAP_" + _mpMap.ToString(CultureInfo.InvariantCulture); _mpMap = -1; }
            else if (_mpArenaMode.Length > 0) { focus = _mpArenaMode == "DM" ? "MP_MODE_DM" : "MP_MODE_TEAMDM"; _mpArenaMode = ""; }
            else { focus = "MP_ARENA"; _mpHostChoice = -1; }
            Error = ""; _sounds.Enqueue("menu_ok"); RefreshMultiplayer(focus);
            return;
        }
        if (OptionsAnimation is { } options) { if (options.BeginExit("MENU")) { CancelPointer(); _sounds.Enqueue("menu_ok"); } }
        else { Open("MENU"); }
    }
}
