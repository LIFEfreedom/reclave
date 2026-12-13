using System.Collections.Frozen;

namespace Reclave.Engine;

/// <summary>
/// Строки ремейка для окон и сообщений, которых нет в оригинале (мультиплеер, кооп, защиты Р15): в таблицах
/// игры таких ключей нет. Шрифт английского издания не содержит кириллицы, поэтому весь видимый текст
/// ремейка идёт через эти ключи, а не литералами.
/// Язык берётся по таблице установленного издания (<c>StringTable_Rus.txt</c> → русский); таблица игры
/// имеет приоритет, так что ключ оригинала с тем же именем никогда не подменяется.
/// </summary>
public static class RemakeStrings
{
    public const string English = "Eng", Russian = "Rus", German = "Ger";

    private static readonly FrozenDictionary<string, (string Eng, string Rus, string Ger)> Strings =
        new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["REMAKE_MULTIPLAYER"] = ("Multiplayer", "Мультиплеер", "Mehrspieler"),
            ["REMAKE_ONLYMOUSE"] = ("only mouse", "только мышь", "nur Maus"),
            ["REMAKE_HOST"] = ("Create", "Создать", "Erstellen"),
            ["REMAKE_COOP"] = ("Co-op", "Кооператив", "Koop"),
            ["REMAKE_COOPSTATS"] = ("Player statistics", "Статистика игроков", "Spielerstatistik"),
            ["REMAKE_DAMAGETAKEN"] = ("Damage taken", "Получено урона", "Erlittener Schaden"),
            ["REMAKE_DAMAGEDEALT"] = ("Damage dealt", "Нанесено урона", "Verursachter Schaden"),
            ["REMAKE_GOLDCOLLECTED"] = ("Gold collected", "Собрано золота", "Gesammeltes Gold"),
            ["REMAKE_ARENA"] = ("PvP Arena", "PvP Arena", "PvP-Arena"),
            ["REMAKE_CONNECTIP"] = ("Connect by IP", "Подключиться по IP", "Per IP verbinden"),
            ["REMAKE_GAMELIST"] = ("Game list", "Список игр", "Spieleliste"),
            ["REMAKE_SEARCHING"] = ("Searching for games...", "Поиск игр...", "Suche nach Spielen..."),
            ["REMAKE_NOGAMES"] = ("No games found", "Игры не найдены", "Keine Spiele gefunden"),
            ["REMAKE_BADIP"] = ("Enter an IP address, e.g. 192.168.0.10 or 192.168.0.10:28000", "Введите IP-адрес, например 192.168.0.10 или 192.168.0.10:28000", "IP-Adresse eingeben, z. B. 192.168.0.10 oder 192.168.0.10:28000"),
            ["REMAKE_LAUNCH"] = ("Launch", "Запуск", "Starten"),
            ["REMAKE_IPPORT"] = ("IP port", "IP-порт", "IP-Port"),
            ["REMAKE_BADPORT"] = ("Enter a port from 1 to 65535", "Введите порт от 1 до 65535", "Port von 1 bis 65535 eingeben"),
            ["REMAKE_BADNAME"] = ("Enter a player name", "Введите имя игрока", "Spielernamen eingeben"),
            ["REMAKE_OTHERVERSION"] = ("another version", "другая версия", "andere Version"),
            ["REMAKE_CONNECTFAILED"] = ("Connection failed: §p0", "Не удалось подключиться: §p0", "Verbindung fehlgeschlagen: §p0"),
            ["REMAKE_HOSTOPEN"] = ("Others can join on UDP port §p0", "Другие могут подключиться: UDP-порт §p0", "Andere können beitreten: UDP-Port §p0"),
            ["REMAKE_SIDE"] = ("Choose a side", "Выбор стороны", "Seite wählen"),
            ["REMAKE_CHANGEHERO"] = ("Change hero", "Сменить героя", "Held wechseln"),
            ["REMAKE_HEALTH"] = ("Health: §p0", "Здоровье: §p0", "Gesundheit: §p0"),
            ["REMAKE_WAITINGPLAYERS"] = ("Waiting for other players", "Ожидаем других игроков", "Warten auf andere Spieler"),
            ["REMAKE_CANCEL"] = ("Cancel", "Отменить", "Abbrechen"),
            ["REMAKE_PLAYERLEFT"] = ("Player §p0 has left", "Игрок §p0 отключился", "Spieler §p0 hat das Spiel verlassen"),
            ["REMAKE_SOMEPLAYERLEFT"] = ("A player has left", "Игрок отключился", "Ein Spieler hat das Spiel verlassen"),
            ["REMAKE_PLAYERN"] = ("Player §p0", "Игрок §p0", "Spieler §p0"),
            ["REMAKE_WAITINGHOST"] = ("Waiting for the host", "Ожидание ведущего", "Warten auf den Gastgeber"),
            ["REMAKE_WAITINGHOSTCHOICE"] = ("Waiting for the host's choice", "Ожидание выбора ведущего", "Warten auf die Wahl des Gastgebers"),
            ["REMAKE_SKIPSHAREDCUTSCENE"] = ("Enter: skip the shared cutscene", "Enter: пропустить общий ролик", "Enter: gemeinsame Zwischensequenz überspringen"),
            ["REMAKE_MAPHELP"] = ("Mouse: place and mission; arrows / Enter: select; Tab: focus", "Мышь: место и миссия; стрелки / Enter: выбор; Tab: фокус", "Maus: Ort und Mission; Pfeiltasten / Enter: Auswahl; Tab: Fokus"),
            ["REMAKE_ENTERCONTINUE"] = ("Enter: continue", "Enter: продолжить", "Enter: weiter"),
            ["REMAKE_SAVEFAILED"] = ("Could not save the campaign. Try again.", "Не удалось сохранить кампанию. Повторите действие.", "Die Kampagne konnte nicht gespeichert werden. Bitte erneut versuchen."),
            ["REMAKE_SURVIVALNOENEMY"] = ("Challenge unavailable.|The game data has no enemy '§p0' (wave §p1).", "Испытание недоступно.|В игровых данных нет врага «§p0» (волна §p1).", "Herausforderung nicht verfügbar.|In den Spieldaten fehlt der Gegner '§p0' (Welle §p1)."),
            ["REMAKE_NOSAVES"] = ("No saved games available.", "Нет доступных сохранений.", "Keine Spielstände vorhanden."),
            ["REMAKE_NOCREDITS"] = ("Credits text unavailable. Enter: continue; Escape: exit.", "Текст титров недоступен. Enter: продолжить; Escape: выход.", "Abspanntext nicht verfügbar. Enter: weiter; Escape: beenden."),
            ["REMAKE_PRESSKEY"] = ("Press a key or mouse button. Escape: cancel.", "Нажмите клавишу или кнопку мыши. Escape — отмена.", "Taste oder Maustaste drücken. Escape: abbrechen."),
            ["REMAKE_PRESSPADBUTTON"] = ("Press a gamepad button. Back: cancel.", "Нажмите кнопку геймпада. Back — отмена.", "Gamepad-Taste drücken. Back: abbrechen."),
            ["REMAKE_KEEPVIDEOMODE"] = ("Keep this video mode?", "Сохранить этот видеорежим?", "Diesen Videomodus beibehalten?"),
            ["REMAKE_KEEPVIDEOMODETIMER"] = ("Keep this video mode? Reverting in §p0 s.", "Сохранить этот видеорежим? Откат через §p0 с.", "Diesen Videomodus beibehalten? Zurücksetzen in §p0 s."),
            ["REMAKE_VIDEO"] = ("Video", "Видео", "Video"),
            ["REMAKE_OPTIONSSAVEFAILED"] = ("Could not save the settings: §p0", "Не удалось сохранить настройки: §p0", "Die Einstellungen konnten nicht gespeichert werden: §p0"),
            ["REMAKE_COMMANDQUEUEFULL"] = ("The command queue is full. Try again.", "Очередь команд заполнена. Повторите действие.", "Die Befehlswarteschlange ist voll. Bitte erneut versuchen."),
            ["REMAKE_MENUVIDEOFAILED"] = ("Menu animation unavailable.", "Анимация меню недоступна.", "Menüanimation nicht verfügbar."),
            ["REMAKE_VIDEOMODEFAILED"] = ("Video mode not applied: §p0", "Видеорежим не применён: §p0", "Videomodus nicht angewendet: §p0"),
            ["REMAKE_SAVEDVIDEOMODEFAILED"] = ("Saved video mode not applied: §p0", "Сохранённый видеорежим не применён: §p0", "Gespeicherter Videomodus nicht angewendet: §p0"),
            ["REMAKE_NEXTSPAWN"] = ("The new hero appears at the next respawn", "Новый герой появится при следующем возрождении", "Der neue Held erscheint beim nächsten Wiedereinstieg"),
            ["REMAKE_SEELOG"] = ("the reason is in the log", "причина записана в журнал", "der Grund steht im Protokoll"),
            ["REMAKE_ACTIONFAILED"] = ("Action failed: §p0", "Действие не выполнено: §p0", "Aktion fehlgeschlagen: §p0"),
            ["REMAKE_VIDEOFAILED"] = ("Video unavailable. Enter: continue.", "Видео недоступно. Enter: продолжить.", "Video nicht verfügbar. Enter: weiter."),
            ["REMAKE_MOVIEFAILED"] = ("Video unavailable.", "Видео недоступно.", "Video nicht verfügbar."),
            ["REMAKE_HOSTONLY"] = ("Only the host of the game can do this.", "Это может только ведущий игры.", "Das kann nur der Gastgeber des Spiels."),
            ["REMAKE_DARKLOCKED"] = ("The dark campaign is not unlocked yet.", "Тёмная кампания ещё не открыта.", "Die dunkle Kampagne ist noch nicht freigeschaltet."),
            ["REMAKE_BADSAVENAME"] = ("Enter a game name: 1 to 24 Latin letters, digits, spaces, '-' or '_'.", "Имя игры должно содержать 1–24 латинских буквы, цифры, пробелы, '-' или '_'.", "Spielname: 1 bis 24 lateinische Buchstaben, Ziffern, Leerzeichen, '-' oder '_'."),
            ["REMAKE_RESERVEDNAME"] = ("The name '§p0' cannot be used for a folder.", "Имя «§p0» не годится для каталога.", "Der Name '§p0' ist als Ordnername nicht möglich."),
            ["REMAKE_SAVESINSIDEINSTALL"] = ("The folder of the saves is inside the saves of the original game.", "Каталог ремейка находится внутри исходных сохранений.", "Der Speicherordner liegt in den Spielständen des Originalspiels."),
            ["REMAKE_PORTFAILED"] = ("Cannot open UDP port §p0: it may be in use.", "Не удалось открыть UDP-порт §p0: возможно, он занят.", "UDP-Port §p0 lässt sich nicht öffnen: Er ist vielleicht belegt."),
            ["REMAKE_ALREADYOPEN"] = ("The game is already open to others on port §p0.", "Игра уже открыта другим на порту §p0.", "Das Spiel ist bereits auf Port §p0 für andere offen."),
            ["REMAKE_NOMAP"] = ("The install has no map §p0.", "В установке нет карты §p0.", "Die Installation enthält keine Karte §p0."),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>Все ключи ремейка.</summary>
    public static IEnumerable<string> Keys => Strings.Keys;

    /// <summary>Текст ключа на языке издания (английский — для языка без перевода); null — ключа нет.</summary>
    public static string? Find(string language, string key) => Strings.TryGetValue(key, out var text)
        ? language.Equals(Russian, StringComparison.OrdinalIgnoreCase) ? text.Rus
            : language.Equals(German, StringComparison.OrdinalIgnoreCase) ? text.Ger : text.Eng
        : null;

    /// <summary>Язык по имени таблицы издания: <c>Registry\StringTable_ger.txt</c> → <c>Ger</c>; иначе английский.</summary>
    public static string LanguageOf(string tablePath)
    {
        var name = Path.GetFileNameWithoutExtension(tablePath.Replace('\\', '/').Split('/')[^1]);
        return name.EndsWith("_Rus", StringComparison.OrdinalIgnoreCase) ? Russian
            : name.EndsWith("_Ger", StringComparison.OrdinalIgnoreCase) ? German : English;
    }
}
