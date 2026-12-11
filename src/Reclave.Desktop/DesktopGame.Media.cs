using System.ComponentModel;
using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Registry;
using Reclave.Formats.Videos;
using Reclave.Game.Client;

namespace Reclave.Desktop;

internal sealed partial class DesktopGame
{
    private float VideoSoundVolume => _soundVolume * (_preferences.Sound3D ? .6f : 1);
    private BinkPlayback? _scoreboardMovie;
    private MenuVideo? _scoreboardMovieVideo;

    private void ClearScoreboardMovie()
    {
        if (_scoreboardMovieVideo is { } video) { _renderer?.Overlay.SetVideoFrame(video.Surface, null); }
        _scoreboardMovie?.Dispose(); _scoreboardMovie = null; _scoreboardMovieVideo = null;
    }

    private void UpdateScoreboardMovie()
    {
        var video = _campaignWindow?.ScoreboardVideo;
        if (video != _scoreboardMovieVideo)
        {
            ClearScoreboardMovie(); _scoreboardMovieVideo = video;
            if (video is { } requested)
            {
                try
                {
                    var id = requested.Surface[7..];
                    if (id.Length is 0 or > 64 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
                    { throw new InvalidDataException("Неверное имя видео табло."); }
                    var path = _client!.Files!.FindFile(@"Videos\" + id + ".bik") ?? throw new InvalidDataException("Нет видео табло " + id);
                    _scoreboardMovie = new BinkPlayback(GraphicsDevice, FindFfmpeg() ?? throw new InvalidDataException("Не найден FFmpeg."), path,
                        _client.Files.Presentation.BinkSoundtrack, sound: _options.Sound && requested.Sound, loop: requested.Loop, audioDevice: _sound?.Device);
                    Console.WriteLine("Видео табло: " + id + ".");
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or Win32Exception)
                { Console.WriteLine("Видео табло: " + e.Message); _campaignWindow!.CompleteScoreboardVideo(requested); }
            }
        }
        if (_scoreboardMovie is not { } movie || video is not { } playing) { return; }
        movie.Update(_now, VideoSoundVolume * _campaignWindow!.ScoreboardVolume, _frontend!.CapturesInput || _paused || _session!.ServerPaused);
        _renderer!.Overlay.SetVideoFrame(playing.Surface, movie.FrameTexture);
        if (movie.Error is { } error)
        {
            Console.WriteLine("Видео табло: " + error);
            _campaignWindow!.CompleteScoreboardVideo(playing);
            _renderer.Overlay.SetVideoFrame(playing.Surface, null);
            movie.Dispose(); _scoreboardMovie = null;
        }
        else if (movie.Complete) { _campaignWindow!.CompleteScoreboardVideo(playing); }
    }

    private void ClearCreditsMovie()
    {
        if (_creditsMovieId.Length > 0) { _renderer?.Overlay.SetVideoFrame("*VIDEO_" + _creditsMovieId, null); }
        _creditsMovie?.Dispose(); _creditsMovie = null; _creditsMovieId = "";
    }

    private void UpdateCredits()
    {
        var frontend = _frontend!;
        if (_creditsWindow != frontend.Name)
        {
            _creditsWindow = frontend.Name;
            if (frontend.Scroller is not null) { Console.WriteLine((frontend.Cinematic ? "Фронтенд: " : "Титры: ") + frontend.Name + "."); }
        }
        var id = frontend.Scroller?.Movie ?? "";
        if (_creditsMovieId != id)
        {
            ClearCreditsMovie(); _creditsMovieId = id;
            if (id.Length > 0)
            {
                try
                {
                    if (id.Length > 64 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
                    { throw new InvalidDataException("Неверное имя видео титров."); }
                    var path = _client!.Files!.FindFile(@"Videos\" + id + ".bik") ?? throw new InvalidDataException("Нет видео титров " + id);
                    _creditsMovie = new BinkPlayback(GraphicsDevice, FindFfmpeg() ?? throw new InvalidDataException("Не найден FFmpeg."), path,
                        _client.Files.Presentation.BinkSoundtrack, _options.Sound, loop: frontend.MovieLoop, audioDevice: _sound?.Device);
                    Console.WriteLine((frontend.Cinematic ? "Видео фронтенда: " : "Видео титров: ") + id);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or Win32Exception)
                { frontend.Error = frontend.Format("§LREMAKE_VIDEOFAILED"); Console.WriteLine((frontend.Cinematic ? "Фронтенд: " : "Титры: ") + e.Message); }
            }
        }
        frontend.CreditsBorderY = _client!.Files!.Presentation.BorderY;
        _creditsMovie?.Update(_now, VideoSoundVolume, frontend.Scroller?.PlayMovie != true);
        if (_creditsMovie is { } movie)
        {
            _renderer!.Overlay.SetVideoFrame("*VIDEO_" + id, movie.FrameTexture);
            if (movie.Error is { } error && frontend.Error.Length == 0)
            { frontend.Error = frontend.Format("§LREMAKE_VIDEOFAILED"); Console.WriteLine((frontend.Cinematic ? "Фронтенд: " : "Титры: ") + error); }
        }
        if (frontend.Update(_now, _creditsMovie?.Complete == true) is { } action) { FrontendCommand(action); }
    }

    private void ClearMenuVideos(IReadOnlyList<MenuVideo>? preserve = null)
    {
        foreach (var (name, player) in _menuVideos.Where(pair => preserve is null || !preserve.Any(video => video.Surface == pair.Key && video.Version == _menuVideoVersions[pair.Key])).ToArray())
        { _renderer?.Overlay.SetVideoFrame(name, null); player.Dispose(); _menuVideos.Remove(name); _menuVideoVersions.Remove(name); }
        _menuVideoFailures.RemoveWhere(video => preserve is null || !preserve.Contains(video));
    }

    private void UpdateMenuVideos()
    {
        var frontend = _frontend!;
        if (!ReferenceEquals(_menuAnimation, frontend.MenuAnimation) || !ReferenceEquals(_bindingsAnimation, frontend.BindingsAnimation)
            || !ReferenceEquals(_optionsAnimation, frontend.OptionsAnimation) || !ReferenceEquals(_loadAnimation, frontend.LoadAnimation)
            || !ReferenceEquals(_difficultyAnimation, frontend.DifficultyAnimation) || !ReferenceEquals(_newGameAnimation, frontend.NewGameAnimation))
        {
            ClearMenuVideos([.. _campaignWindow?.CampaignVideos ?? [], .. _campaignWindow?.EquipmentStills ?? [], .. _arena?.Videos ?? []]); _menuAnimation = frontend.MenuAnimation; _bindingsAnimation = frontend.BindingsAnimation;
            _optionsAnimation = frontend.OptionsAnimation; _loadAnimation = frontend.LoadAnimation;
            _difficultyAnimation = frontend.DifficultyAnimation; _newGameAnimation = frontend.NewGameAnimation; _menuVideoError = false;
        }
        var map = _campaignWindow?.MapVideo;
        var arenaVideos = _arena?.Videos ?? [];
        // The equipment screen's stills stay loaded for the whole phase, so a state that draws one has its frame.
        var stills = _campaignWindow?.EquipmentStills ?? [];
        IReadOnlyList<MenuVideo> campaignVideos = arenaVideos.Count == 0 && stills.Count == 0 ? _campaignWindow?.CampaignVideos ?? []
            : [.. _campaignWindow?.CampaignVideos ?? [], .. stills, .. arenaVideos];
        // ReviewV4 #242: in the game there are no videos; the frame builds no concatenation for none.
        MenuVideo[] videos = frontend.MenuVideos.Count == 0 && campaignVideos.Count == 0 ? [] : [.. frontend.MenuVideos, .. campaignVideos];
        string[] playing = _menuVideos.Count == 0 ? [] : [.. _menuVideos.Keys];
        foreach (var name in playing)
        {
            if (videos.Any(v => v.Surface == name && v.Version == _menuVideoVersions[name])) { continue; }
            _renderer?.Overlay.SetVideoFrame(name, null); _menuVideos[name].Dispose();
            _menuVideos.Remove(name); _menuVideoVersions.Remove(name);
        }
        // У смены фокуса своя версия ролика: неудачи прошлых версий копились бы до закрытия меню.
        if (_menuVideoFailures.Count > 0) { _menuVideoFailures.IntersectWith(videos); }
        foreach (var video in videos)
        {
            var name = video.Surface;
            if (!_menuVideos.ContainsKey(name) && !_menuVideoFailures.Contains(video))
            {
                try
                {
                    if (!name.StartsWith("*VIDEO_", StringComparison.Ordinal)) { throw new InvalidDataException("Неверная поверхность видео меню."); }
                    var id = name[7..];
                    if (id.Length is 0 or > 64 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
                    { throw new InvalidDataException("Неверное имя видео меню."); }
                    var path = _client!.Files!.FindFile(@"Videos\" + id + ".bik") ?? throw new InvalidDataException("Нет видео " + id);
                    var ffmpeg = FindFfmpeg() ?? throw new InvalidDataException("Не найден FFmpeg.");
                    var startSeconds = map == video && _campaignWindow!.MapVideoSeekEnd || video.SeekEnd ? BinkInfo.Load(path).Duration : 0;
                    _menuVideos.Add(name, new BinkPlayback(GraphicsDevice, ffmpeg, path, _client.Files.Presentation.BinkSoundtrack,
                        sound: _options.Sound && video.Sound, loop: video.Loop, startSeconds: startSeconds, audioDevice: _sound?.Device));
                    _menuVideoVersions[name] = video.Version;
                    Console.WriteLine("Видео меню: " + id + (video.Loop ? " (цикл)." : "."));
                    if (startSeconds > 0) { Console.WriteLine("Видео " + id + ": пропуск к последнему кадру."); }
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or Win32Exception)
                {
                    _menuVideoFailures.Add(video);
                    if (!campaignVideos.Contains(video)) { frontend.Error = frontend.Format("§LREMAKE_MENUVIDEOFAILED"); }
                    Console.WriteLine("Видео меню: " + e.Message);
                }
            }
            if (_menuVideos.TryGetValue(name, out var player))
            {
                // GW:10026260: затемнение выбора кампании гасит и звук роликов окна.
                var volume = map == video ? _campaignWindow!.MapVideoVolume(_now)
                    : frontend.MenuAnimation?.Background == video ? frontend.MenuAnimation.VideoVolume(_now)
                    : frontend.NewGameAnimation is { } newGame && (newGame.Background == video || newGame.Side == video) ? 1 - newGame.FadeAlpha(_now) : 1;
                player.Update(_now, VideoSoundVolume * volume, paused: false);
                _renderer!.Overlay.SetVideoFrame(name, player.FrameTexture);
                if (player.Error is { } error && !_menuVideoError)
                {
                    _menuVideoError = true;
                    if (!campaignVideos.Contains(video)) { frontend.Error = frontend.Format("§LREMAKE_MENUVIDEOFAILED"); }
                    Console.WriteLine("Видео меню: " + error);
                }
            }
            if (player?.Complete == true || player?.Error is not null || _menuVideoFailures.Contains(video))
            {
                if (map == video) { _campaignWindow!.CompleteMapVideo(video); }
                else if (arenaVideos.Contains(video)) { _arena!.CompleteVideo(video); }
                else if (campaignVideos.Contains(video)) { _campaignWindow!.CompleteEquipmentVideo(video); }
                else if (frontend.CompleteMenuVideo(video, _now) is { } action) { FrontendCommand(action); }
            }
        }
        while (frontend.TakeSound() is { } sound) { _sound?.PlayUi(sound); Console.WriteLine("Звук меню: " + sound + "."); }
    }

    private string? _ffmpeg;

    // Найденный запоминается: поиск идёт по PATH и Program Files, а ролики меню сменяются на каждом экране.
    private string? FindFfmpeg()
    {
        if (_ffmpeg is null || !File.Exists(_ffmpeg)) { _ffmpeg = SearchFfmpeg(); }
        return _ffmpeg;
    }

    private string? SearchFfmpeg()
    {
        if (_options.Ffmpeg is { } configured) { return Path.GetFullPath(configured); }
        var name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var bundled = Path.Combine(AppContext.BaseDirectory, name);
        if (File.Exists(bundled)) { return bundled; }
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        { var path = Path.Combine(directory.Trim('"'), name); if (File.Exists(path)) { return Path.GetFullPath(path); } }
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (OperatingSystem.IsWindows() && Directory.Exists(programs))
        {
            foreach (var directory in Directory.EnumerateDirectories(programs, "ffmpeg*").OrderDescending(StringComparer.OrdinalIgnoreCase))
            { var path = Path.Combine(directory, "bin", name); if (File.Exists(path)) { return path; } }
        }
        return null;
    }

    private void UpdateStorybook()
    {
        var registry = _client!.Registry;
        var id = registry.GetInt(0, "CAMPAIGNPHASE") == 6 ? registry.Get(0, "STORYBOOK") ?? "" : "";
        var scene = registry.GetInt(0, "CAMPAIGNSCENE");
        if (_storybookId != id || _storybookScene != scene)
        {
            _storybookMovie?.Dispose(); _storybookMovie = null; _storybookData = null; _movieError = null; _storybookId = id;
            _storybookScene = scene;
            _movieText = null; _storybookSentAt = -1;
            _storybookOpenedAt = _now;
            if (id.Length > 0)
            {
                try
                {
                    if (id.Length > 64 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
                    { throw new InvalidDataException("Неверное имя сторибука."); }
                    var files = _client.Files!;
                    _movieText = TextLocalization.Load(files);
                    _storybookData = new StorybookData(RegistryText.Load(files.FindFile(@"Videos\" + id + ".xrg") ?? throw new InvalidDataException("Нет сторибука " + id)));
                    if (_storybookData.CreditsKind != 0) { Console.WriteLine("Отложенные титры кампании: " + id + "."); return; }
                    var path = files.FindFile(@"Videos\" + _storybookData.Video + ".bik") ?? throw new InvalidDataException("Нет видео " + _storybookData.Video);
                    var ffmpeg = FindFfmpeg() ?? throw new InvalidDataException("Для видео нужен FFmpeg; укажите --ffmpeg <путь>.");
                    _storybookMovie = new BinkPlayback(GraphicsDevice, ffmpeg, path, files.Presentation.BinkSoundtrack, _options.Sound,
                        startSeconds: StorybookSeconds(), audioDevice: _sound?.Device);
                    Console.WriteLine("Видео сторибука: " + id + ", " + _storybookData.Video + ".");
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or Win32Exception)
                { _movieError = _frontend!.Format("§LREMAKE_MOVIEFAILED"); Console.WriteLine("Видео: " + e.Message); }
            }
        }
        if (_storybookData?.CreditsKind > 0)
        {
            // Не открываем модальное окно до подтверждения перехода: оно остановило бы 20 обязательных тиков сцены.
            if (!_frontend!.CapturesInput && _campaignWindow?.CanAdvance == true && _now - _storybookOpenedAt >= 1.25 && _now - _storybookSentAt >= 1)
            {
                _storybookSentAt = _now;
                _session!.GameCommand("cutscene_next " + scene.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            return;
        }
        if (_storybookMovie is not { } movie) { return; }
        movie.Update(_now, VideoSoundVolume, _frontend!.CapturesInput || _paused || _session!.ServerPaused, StorybookSeconds());
        if (movie.Error is { } error && _movieError is null)
        { _movieError = _frontend!.Format("§LREMAKE_MOVIEFAILED"); Console.WriteLine("Видео: " + error); }
        if (movie.Complete && !_frontend!.CapturesInput && _campaignWindow?.CanAdvance == true && _now - _storybookSentAt >= 1)
        {
            _storybookSentAt = _now;
            Console.WriteLine("Сторибук завершён: " + id + ".");
            _session!.GameCommand("cutscene_next " + registry.GetInt(0, "CAMPAIGNSCENE").ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private double StorybookSeconds() => Math.Max(0, (_client!.ServerTick - _client.Registry.GetInt(0, "STORYBOOKSTART")) * TickTime.Seconds);

    private void RenderStorybook()
    {
        if (_storybookId.Length == 0) { return; }
        var sink = _renderer!.Overlay;
        if (_movieError is { } error)
        {
            sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
            sink.Text("Clairvaux", error, new Vector2(320, 220), 18, 0xFFFF7777, 560);
            sink.Text("Clairvaux", _frontend!.Format(_campaignWindow?.CanAdvance == true ? "§LREMAKE_ENTERCONTINUE" : "§LREMAKE_WAITINGHOST"),new Vector2(320, 458), 18, 0xFFFFFFFF);
            return;
        }
        _storybookMovie?.Render(sink, _client!.Files!.Presentation.BorderY);
        if (!_subtitlesOff && _storybookMovie is { } movie && _storybookData is { } book)
        {
            var text = _movieText!;
            var lines = book.ActiveSubtitles(movie.Seconds).Select(key => text.Format(key));
            sink.Text("Clairvaux", string.Join("\n", lines), new Vector2(320, 419), 16, 0xFFFFFFFF, 560);
        }
    }
}
