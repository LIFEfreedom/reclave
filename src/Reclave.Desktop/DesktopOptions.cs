using System.Globalization;
using System.Net;
using Reclave.Transport;
using Reclave.Transport.LiteNetLib;
using Reclave.Engine;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;

namespace Reclave.Desktop;

/// <summary>Thrown when --help or -h asks for usage instead of a game.</summary>
internal sealed class HelpRequestedException : Exception;

/// <summary>Command line; see <see cref="Usage"/>.</summary>
internal sealed class DesktopOptions
{
    public const string Usage = """
        usage: reclave [--game <Enclave dir>] [--world <name>] [--host [[address:]port] | --connect <address[:port]>]
                       [--campaign Light|Dark | --load-campaign <file>] [--difficulty 0|1|2] [--save-campaign <file>]
                       [--gui-route <file>]
                       [--mode DM|TeamDM [--mode-key <key>=<value>]...] [--team <name>]
                       [--name <name>] [--model <template>] [--cheats] [--cheats-remote] [--rcon-password <password>]
                       [--debug-keys]
                       [--camera x,y,z,yaw,pitch] [--player-at x,y,z]
                       [--cutscene <camera>] [--cutscene-duration <seconds>] [--cutscene-fade <seconds>] [--cutscene-skip]
                       [--screenshot <out.png>] [--screenshots <dir>] [--ticks <n>] [--no-sky] [--no-fog] [--no-lightmaps]
                       [--measure <out.txt>] [--measure-seconds <s>] [--measure-boss] [--no-vsync]
                       [--no-sound] [--no-predict] [--show-misses] [--link latency[,jitter[,stall[,stall seconds]]]]
               reclave --find [seconds]
               reclave --help | -h
          --game        the original install (default: auto-detected via Steam and GOG; RECLAVE_GAME names it too)
          --world       отдельный мир в Sbz1\Worlds, например Csd01 или Prefab\Ballista
          --menu        главное меню; также открывается при обычном запуске без выбора мира
          --campaign    новая кампания Light или Dark; 0 — легко, 1 — нормально, 2 — сложно
          --load-campaign  загрузить сохранение кампании (оригинал только читается)
          --save-campaign  файл ремейка; по умолчанию LocalAppData\Reclave\Save\Current
          --gui-route   диагностический маршрут: строки <фаза> select <испытание> | click <x> <y> | enter | wait
                        wait <секунды>: пауза перед следующим действием, больше0 и не более30 секунд
                        свой сервер: 2 result 1|-1 (прямой результат); 10 page <номер> (локальная страница табло); 10 back (повтор)
                        8 equip: подтвердить снаряжение или принять исходный NOEQUIP-переход сразу в12
                        2 die <клиент>|all: диагностическая смерть через CharacterObject.Die на собственном сервере; без боя
                        2 coins <число>: диагностические монеты всем героям; 2 checkpoint <имя>: импульс исходному чекпоинту, без касания
                        2 place-near <имя>: начальное размещение для боя; 2 fight <объект> <тип оружия>, 2 walk <x> <y> <z>, 2 await-model <объект>: ввод через клиент
                        2 await-hud <1|2|3>: дождаться видимой и не истёкшей строки исходного чекпоинта по клиентской реплике
                        2 survive <тип оружия>: бой с видимыми NPC арены по реплике до победы/провала; только клиентский ввод
          --intro       вступление Swing/SBZ и анимированный логотип (обычный запуск); --menu сразу открывает MENU
          --menu-route  маршрут меню: <имя окна> select <ID> | movie <ID> | click <x> <y> | keys <ASCII> | enter | back | wait; меню, кампания или режим
                        ARENA enter|back|left|right|up|down|wait|click <x> <y>: окно выбора героя арены
                        GAME pause [фаза]: открыть паузу на экране кампании; по умолчанию фаза2
          --settings    локальный User.cfg ремейка; по умолчанию LocalAppData\Reclave\User.cfg
          --save-root   локальный каталог слотов меню; по умолчанию LocalAppData\Reclave\Save
                        (LocalAppData в Linux — ~/.local/share)
          --ffmpeg      путь к локальному FFmpeg для Bink-видео; иначе рядом с приложением, в PATH или Program Files
          --screenshot-phase  дождаться фазы кампании 2–12 перед диагностическим снимком
          --host        open the game to others over UDP on this port (default 28000) of every
                        interface, or of the one address given; Windows asks to let it through the
                        firewall the first time (not for 127.0.0.1)
          --connect     play in another's game: no server here, the client over UDP (port 28000
                        unless given); the client applies updates by the network clock
          --find        look for games on the local network for a while (default 2 s), list them, exit
          --help, -h    print this help and exit
        RECLAVE_NO_MESSAGEBOX=1  never pop the fatal-error box (for scripts; the box
                                     never pops either when stdout or stderr is redirected
                                     to a file or a pipe; NUL keeps no text, so it stays
                                     silent only with no console behind the process)
          --name        the player's name (default: the user's)
          --model       the character's template, e.g. Player_Paladin (the server gives that one for others)
          --mode        сетевой режим своего сервера по Sv<режим>.xrg: DM или TeamDM
          --mode-key    ключ режима поверх Sv*.xrg и умолчаний ремейка, например timelimit=300
          --team        команда игрока в TeamDM (консольное team оригинала): Light, Dark…
          --cheats      cheat commands (noclip, giveall…) work for the host's own player
          --cheats-remote  and for the other players too
          --debug-keys  the debug keys below work in a campaign, a match and another's game too
          --rcon-password  let players run `map` and `pause` on this server with this password
          --camera      look with the free camera from here: position and view angles in degrees (Z is up)
          --screenshot  once in the game (and after --ticks ticks), draw one frame to a PNG and exit
          --screenshots  F12 screenshots go here (default: Pictures\Reclave)
          --trace-hud    журнал полос и материала; дополнительный снимок без затемнения сцены
          --ticks       server ticks to run before the screenshot or the measurement (default 0)
          --measure     once in the game (and after --ticks ticks), record frame times for a while,
                        write their summary to this file and exit (a --screenshot comes after it)
          --measure-seconds  how long to record (default 10), after 2 s to settle
          --measure-boss  activate the resource arena with an immortal enemy target
          --no-vsync    do not wait for the display's refresh: frame times show the work, not 60 Hz
          --no-sky, --no-fog, --no-lightmaps  start with the sky, the fog or the lightmaps off
          --no-portal-culling  диагностическое сравнение кадра без клиентского обхода порталов
          --no-sound    no audio
          --subtitles-off  скрыть обычные субтитры (SUBTITLES_OFF из Sbz1/User.cfg)
          --cutscene    камера ролика; для Csd01: --cutscene Cam01
          --cutscene-duration  длительность в секундах (63)
          --cutscene-fade  затемнение перед концом в секундах (2)
          --cutscene-scripted  диагностический запуск исходного пути камеры с активатором игрока,
                               без заданного стендом таймера окончания
          --no-predict  the client does not predict its character (NOPREDICT)
          --show-misses  журнал промахов предсказания и их родов для ручной проверки
          --link        play over a worse link: seconds of latency and of jitter each way, the chance
                        a message holds its direction and for how long (default 0.3 s); the client
                        then applies updates by the network clock
        The server and the client run in this process and talk through the in-memory queue; the
        client plays the character the game gives it. With --connect only the client runs here.
        keys, the original's binds: WASD move, mouse look, Space jump, C crouch, mouse buttons attack,
              G camera mode, Q/Z weapon, E/X item, Esc — меню паузы;
              F — зелье здоровья; ПКМ — использовать подсвеченный объект или загрузить стрелу;
              ЛКМ — натянуть залповый лук и отпустить для выстрела;
              F12 screenshot; with a server of its own F9 combat+AI diagnostics to %TEMP%
        debug keys, with --world (with --debug-keys in a campaign, a match and another's game too):
              F2 free camera (WASD, right mouse look, Space/C up/down, Shift fast),
              F3 prediction, F5 lightmaps, F6 sky, F7 fog; with a server of its own
              P pause the server, PageUp/PageDown — уровни в корне Sbz1\Worlds
        """;

    public string? GameDirectory { get; internal set; }

    public string World { get; private set; } = "Csd01";
    public bool Menu { get; private set; }
    public bool PortalCulling { get; private set; } = true;
    public string? SaveRoot { get; private set; }
    public string? Campaign { get; private set; }
    public string? LoadCampaign { get; private set; }
    public string? SaveCampaign { get; private set; }
    public string? GuiRoute { get; private set; }
    public string? MenuRoute { get; private set; }
    public bool Intro { get; private set; }
    public string? Ffmpeg { get; private set; }
    public int? ScreenshotPhase { get; private set; }
    public int Difficulty { get; private set; } = 1;

    /// <summary>Проверка данных выполняется до открытия графического окна; оригинальные файлы не перезаписываются.</summary>
    public CampaignProgress? OpenCampaign(ResourceManager files)
    {
        if (Campaign is null && LoadCampaign is null) { return null; }
        var definition = CampaignDefinition.Load(files.FindFile(@"Registry\Campaign.xrg")
            ?? throw new InvalidDataException("Нет Registry\\Campaign.xrg."));
        var progress = new CampaignProgress(definition, LoadCampaign is { } path
            ? CampaignSave.Load(path) : definition.NewGame(Campaign!, Difficulty));
        new CampaignEquipment(files.RpgTemplates).Validate(progress, files.Templates);
        var save = Path.GetFullPath(SaveCampaign ?? Path.Combine(UserDirectory.Root, "Save", "Current"));
        if (LoadCampaign is { } loaded && save.Equals(Path.GetFullPath(loaded), StringComparison.OrdinalIgnoreCase) && SaveCampaign is null)
        { save += "-continued"; }
        var original = GameDirectory is { } install ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(install)) + Path.DirectorySeparatorChar : "";
        if (original.Length > 0 && save.StartsWith(original, StringComparison.OrdinalIgnoreCase))
        { throw new ArgumentException("Сохранение ремейка должно находиться вне оригинальной установки."); }
        if (LoadCampaign is { } source && save.Equals(Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
        { throw new ArgumentException("Для новой записи выберите файл, отличный от загружаемого сохранения."); }
        SaveCampaign = save;
        return progress;
    }

    public float[]? Camera { get; private set; }

    /// <summary>--player-at: the host's player is put there on entering the first world, so that the server sends what is near it.</summary>
    public float[]? PlayerAt { get; private set; }

    public string? Screenshot { get; private set; }
    public string? Screenshots { get; private set; }
    public bool TraceHud { get; private set; }

    public int Ticks { get; private set; }

    public string? Measure { get; private set; }
    public bool MeasureBoss { get; private set; }

    public double MeasureSeconds { get; private set; } = 10;

    public bool VSync { get; private set; } = true;

    public bool Sky { get; private set; } = true;

    public bool Fog { get; private set; } = true;

    public bool Lightmaps { get; private set; } = true;

    public bool Sound { get; private set; } = true;

    public bool SubtitlesOff { get; private set; }
    public string? SettingsPath { get; private set; }

    /// <summary>
    /// The key whose path lies in the install, or null (review V9, I9-9): the remake writes nothing into
    /// the original's folder; the catalog refused its save folder only, settings went anywhere. Links are
    /// followed as the catalog follows them.
    /// </summary>
    internal string? WritesIntoInstall(string gameDirectory)
    {
        var install = CampaignSaveCatalog.RealPath(gameDirectory) + Path.DirectorySeparatorChar;
        bool Inside(string path) => (CampaignSaveCatalog.RealPath(path) + Path.DirectorySeparatorChar)
            .StartsWith(install, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        return SettingsPath is { } settings && Inside(settings) ? "--settings"
            : SaveRoot is { } saves && Inside(saves) ? "--save-root" : null;
    }
    public string? Cutscene { get; private set; }
    public bool CutsceneSkip { get; private set; }
    public bool CutsceneScripted { get; private set; }
    public float CutsceneDuration { get; private set; } = 63;
    public float CutsceneFade { get; private set; } = 2;

    public bool Predict { get; private set; } = true;

    public bool ShowMisses { get; private set; }

    /// <summary>The link the client plays over, when not the in-memory queue as it is.</summary>
    public LinkProfile? Link { get; private set; }

    /// <summary>Where the game is open to others over UDP — any address means every interface —, null when it is not.</summary>
    public IPEndPoint? Host { get; private set; }

    /// <summary>The server to play on instead of one of its own.</summary>
    public IPEndPoint? Connect { get; private set; }

    /// <summary>Seconds to look for games on the local network, null to play.</summary>
    public double? Find { get; private set; }

    /// <summary>NAME of the client, null for the user's.</summary>
    public string? Name { get; private set; }

    /// <summary>MODEL of the client, null for the server's default.</summary>
    public string? Model { get; private set; }

    /// <summary>TEAM of the client (the original's console <c>team</c>), null for the server's default (Light).</summary>
    public string? Team { get; private set; }

    /// <summary>The network mode the server here plays (DM, TeamDM: Sv&lt;game&gt;.xrg), null for the campaign's game object.</summary>
    public string? Mode { get; private set; }

    private readonly List<KeyValuePair<string, string>> _modeKeys = [];

    /// <summary>Keys of the mode given on the command line; they replace those of the files and the remake's defaults.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> ModeKeys => _modeKeys;

    /// <summary>The debug keys in a campaign, a match or another's game too.</summary>
    public bool DebugKeys { get; private set; }

    /// <summary>
    /// Whether the debug keys (F2, F3, F5–F7, P, PageUp, PageDown) work: in a single world of the server
    /// here, where there is nothing to spoil; in a campaign, a match and another's game
    /// (<paramref name="game"/> null) only when asked for with --debug-keys.
    /// </summary>
    internal bool DebugKeysWork(GameObject? game) => DebugKeys || game is { Campaign: null, MatchState: null };

    /// <summary>Cheats for the host's own player.</summary>
    public bool Cheats { get; private set; }

    /// <summary>Cheats for the other players.</summary>
    public bool CheatsRemote { get; private set; }

    /// <summary>The rcon password of the server here, null for no rcon.</summary>
    public string? RconPassword { get; private set; }

    /// <summary>
    /// An address with an optional port: an IP address, <c>[IPv6]:port</c> or a host name; the
    /// game's port when none is given.
    /// </summary>
    /// <summary>Число в диапазоне: иначе ошибка разбора (Usage, код 2), а не исключение переполнения.</summary>
    private static int ParseInt(string option, string value, int min, int max) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max ? number
        : throw new ArgumentException($"{option}: '{value}' — целое число от {min} до {max}.");

    /// <summary>
    /// ReviewV2 №173: флаги командной строки действуют весь сеанс — итог CLI и настроек меню
    /// считается только здесь: отключение из командной строки переживает любое изменение в меню.
    /// </summary>
    public static bool MergeSubtitlesOff(bool commandLine, bool preferences) => commandLine || preferences;

    /// <summary>Итог vsync: --no-vsync из командной строки переживает включение в меню.</summary>
    public static bool MergeVSync(bool commandLine, bool preferences) => commandLine && preferences;

    public static IPEndPoint ParseAddress(string value)
    {
        // ReviewV12 C12-5: .NET reads a number with a leading zero as octal, so 192.168.001.010 was
        // 192.168.1.8; people write such addresses in decimal.
        var end = value.IndexOf(':', StringComparison.Ordinal) is var at and >= 0 ? at : value.Length;
        var numbers = value[..end].Split('.');
        if (numbers.Length == 4 && numbers.All(number => number.Length > 0 && number.All(char.IsAsciiDigit)))
        {
            value = string.Join('.', numbers.Select(number => number.TrimStart('0') is { Length: > 0 } trimmed ? trimmed : "0")) + value[end..];
        }

        if (IPEndPoint.TryParse(value, out var endpoint))
        {
            return endpoint.Port == 0 ? new IPEndPoint(endpoint.Address, LiteNetLibOptions.DefaultPort) : endpoint;
        }

        var colon = value.LastIndexOf(':');
        var host = colon < 0 ? value : value[..colon];
        var port = colon < 0 ? LiteNetLibOptions.DefaultPort : ParseInt("--connect", value[(colon + 1)..], 1, 65535);
        var addresses = Dns.GetHostAddresses(host);
        var address = addresses.FirstOrDefault(address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? addresses.FirstOrDefault()
            ?? throw new ArgumentException($"No address for '{host}'.");
        return new IPEndPoint(address, port);
    }

    public static DesktopOptions Parse(string[] args)
    {
        var options = new DesktopOptions();
        var explicitWorld = false;
        var explicitDifficulty = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--menu": options.Menu = true; continue;
                case "--intro": options.Menu = true; options.Intro = true; continue;
                case "--cutscene-skip": options.CutsceneSkip = true; continue;
                case "--cutscene-scripted": options.CutsceneScripted = true; continue;
                case "--no-sky":
                    options.Sky = false;
                    continue;
                case "--no-fog":
                    options.Fog = false;
                    continue;
                case "--no-sound":
                    options.Sound = false;
                    continue;
                case "--subtitles-off": options.SubtitlesOff = true; continue;
                case "--no-predict":
                    options.Predict = false;
                    continue;
                case "--show-misses": options.ShowMisses = true; continue;
                case "--help":
                case "-h": throw new HelpRequestedException();
                case "--trace-hud": options.TraceHud = true; continue;
                case "--debug-keys": options.DebugKeys = true; continue;
                case "--no-lightmaps":
                    options.Lightmaps = false;
                    continue;
                case "--no-portal-culling": options.PortalCulling = false; continue;
                case "--no-vsync":
                    options.VSync = false;
                    continue;
                case "--measure-boss": options.MeasureBoss = true; continue;
                case "--cheats":
                    options.Cheats = true;
                    continue;
                case "--cheats-remote":
                    options.CheatsRemote = true;
                    continue;
                case "--find":
                    // The seconds are optional.
                    options.Find = 2;
                    if (i + 1 < args.Length && double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
                    {
                        // ReviewV9 I9-8: NaN and Infinity were taken as seconds; Infinity searched for ever.
                        if (!double.IsFinite(seconds) || seconds <= 0) { throw new ArgumentException(Usage); }
                        options.Find = seconds;
                        i++;
                    }

                    continue;
                case "--host":
                    // The address and the port are optional.
                    options.Host = new IPEndPoint(IPAddress.Any, LiteNetLibOptions.DefaultPort);
                    if (i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var port))
                    {
                        if (port is < 1 or > 65535) { throw new ArgumentException($"--host: '{args[i + 1]}' — порт от 1 до 65535."); }
                        options.Host = new IPEndPoint(IPAddress.Any, port);
                        i++;
                    }
                    else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) && IPEndPoint.TryParse(args[i + 1], out var host))
                    {
                        options.Host = host.Port == 0 ? new IPEndPoint(host.Address, LiteNetLibOptions.DefaultPort) : host;
                        i++;
                    }

                    continue;
                default:
                    break;
            }

            var value = i + 1 < args.Length ? args[i + 1] : throw new ArgumentException(Usage);
            switch (args[i])
            {
                case "--campaign": options.Campaign = value; break;
                case "--load-campaign": options.LoadCampaign = value; break;
                case "--save-campaign": options.SaveCampaign = value; break;
                case "--gui-route": options.GuiRoute = value; break;
                case "--menu-route": options.MenuRoute = value; break;
                case "--settings": options.SettingsPath = Path.GetFullPath(value); break;
                case "--save-root": options.SaveRoot = Path.GetFullPath(value); break;
                case "--ffmpeg": options.Ffmpeg = value; break;
                case "--screenshot-phase":
                    options.ScreenshotPhase = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var phase) ? phase
                        : throw new ArgumentException("Фаза снимка должна быть 2–12.");
                    if (options.ScreenshotPhase is < 2 or > 12) { throw new ArgumentException("Фаза снимка должна быть 2–12."); }
                    break;
                case "--difficulty":
                    options.Difficulty = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var difficulty) ? difficulty
                        : throw new ArgumentException("Сложность должна быть 0–2.");
                    explicitDifficulty = true;
                    break;
                case "--cutscene": options.Cutscene = value; break;
                case "--cutscene-duration":
                    options.CutsceneDuration = float.Parse(value, CultureInfo.InvariantCulture);
                    if (!float.IsFinite(options.CutsceneDuration) || options.CutsceneDuration <= 0) { throw new ArgumentException(Usage); }
                    break;
                case "--cutscene-fade":
                    options.CutsceneFade = float.Parse(value, CultureInfo.InvariantCulture);
                    if (!float.IsFinite(options.CutsceneFade) || options.CutsceneFade < 0) { throw new ArgumentException(Usage); }
                    break;
                case "--game":
                    options.GameDirectory = value;
                    break;
                case "--world":
                    options.World = value;
                    explicitWorld = true;
                    break;
                case "--connect":
                    try
                    {
                        options.Connect = ParseAddress(value);
                    }
                    catch (System.Net.Sockets.SocketException e)
                    {
                        throw new ArgumentException($"Cannot find '{value}': {e.Message}", e);
                    }

                    break;
                case "--name":
                    options.Name = value;
                    break;
                case "--model":
                    options.Model = value;
                    break;
                case "--team":
                    options.Team = value;
                    break;
                case "--mode":
                    options.Mode = GameModes.Games.FirstOrDefault(game => game.Equals(value, StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException($"--mode: '{value}' — {string.Join(", ", GameModes.Games)}.");
                    break;
                case "--mode-key":
                    var equals = value.IndexOf('=', StringComparison.Ordinal);
                    if (equals <= 0) { throw new ArgumentException($"--mode-key: '{value}' — <ключ>=<значение>."); }
                    options._modeKeys.Add(new(value[..equals].Trim(), value[(equals + 1)..].Trim()));
                    break;
                case "--rcon-password":
                    options.RconPassword = value;
                    break;
                case "--screenshots":
                    options.Screenshots = value;
                    break;
                case "--screenshot":
                    options.Screenshot = value;
                    break;
                case "--measure":
                    options.Measure = value;
                    break;
                case "--measure-seconds":
                    options.MeasureSeconds = double.Parse(value, CultureInfo.InvariantCulture);
                    if (!double.IsFinite(options.MeasureSeconds) || options.MeasureSeconds <= 0)
                    {
                        throw new ArgumentException(Usage);
                    }

                    break;
                case "--ticks":
                    options.Ticks = ParseInt("--ticks", value, 0, int.MaxValue);
                    break;
                case "--camera":
                    options.Camera = [.. value.Split(',').Select(part => float.Parse(part, CultureInfo.InvariantCulture))];
                    if (options.Camera.Length != 5)
                    {
                        throw new ArgumentException(Usage);
                    }

                    break;
                case "--player-at":
                    options.PlayerAt = [.. value.Split(',').Select(part => float.Parse(part, CultureInfo.InvariantCulture))];
                    if (options.PlayerAt.Length != 3)
                    {
                        throw new ArgumentException(Usage);
                    }

                    break;
                case "--link":
                    var link = value.Split(',').Select(part => double.Parse(part, CultureInfo.InvariantCulture)).ToArray();
                    if (link.Length > 4 || link.Any(number => !double.IsFinite(number) || number < 0))
                    {
                        throw new ArgumentException(Usage);
                    }

                    options.Link = new LinkProfile
                    {
                        Latency = link[0],
                        Jitter = link.ElementAtOrDefault(1),
                        StallChance = link.ElementAtOrDefault(2),
                        StallSeconds = link.Length > 3 ? link[3] : 0.3,
                    };
                    break;
                default:
                    throw new ArgumentException(Usage);
            }

            i++;
        }

        if (options.CutsceneSkip && (options.Cutscene is null || options.Connect is not null))
        { throw new ArgumentException("--cutscene-skip требует локального --cutscene."); }
        if (options.CutsceneScripted && (options.Cutscene is null || options.Connect is not null))
        { throw new ArgumentException("--cutscene-scripted требует локального --cutscene."); }

        if (options.Connect is not null && options.Host is not null)
        {
            throw new ArgumentException("--host and --connect: a game is either opened here or joined." + Environment.NewLine + Usage);
        }

        var campaign = options.Campaign is not null || options.LoadCampaign is not null;
        if (options.Mode is not null && (campaign || options.Connect is not null || options.Find is not null)
            || options.Mode is null && options.ModeKeys.Count > 0)
        { throw new ArgumentException("--mode — режим своего сервера: без кампании и --connect; --mode-key только с --mode." + Environment.NewLine + Usage); }
        if (options.Difficulty is < 0 or > 2 || options.Campaign is { } name
            && !name.Equals("Light", StringComparison.OrdinalIgnoreCase) && !name.Equals("Dark", StringComparison.OrdinalIgnoreCase)
            || options.Campaign is not null && options.LoadCampaign is not null
            || campaign && (explicitWorld || options.Connect is not null || options.Find is not null)
            || !campaign && (explicitDifficulty || options.SaveCampaign is not null)
            || options.LoadCampaign is not null && explicitDifficulty)
        { throw new ArgumentException("Несовместимые параметры кампании." + Environment.NewLine + Usage); }
        if (campaign) { options.World = "Campaign"; }
        if (options.Menu && (explicitWorld || campaign || options.Connect is not null || options.Find is not null))
        { throw new ArgumentException("--menu несовместим с выбором мира, кампании или подключением."); }
        var directMenu = options.Menu;
        options.Menu |= !explicitWorld && !campaign && options.Connect is null && options.Find is null && options.Host is null
            && options.Screenshot is null && options.Measure is null && options.Camera is null && options.Cutscene is null && options.Mode is null;
        options.Intro |= options.Menu && !directMenu;
        if (options.Menu) { options.World = "Campaign"; }
        if (options.MenuRoute is not null && !options.Menu && !campaign && options.Connect is null && options.Mode is null) { throw new ArgumentException("--menu-route требует меню, кампанию, сетевой режим или подключение."); }
        if (options.GuiRoute is not null && !options.Menu && !campaign && options.Connect is null)
        { throw new ArgumentException("GUI-маршрут требует меню, кампанию или подключение к её серверу."); }

        return options;
    }
}
