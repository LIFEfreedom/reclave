using Reclave.Audio;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Protocol;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework;

namespace Reclave.Desktop;

internal sealed partial class DesktopGame
{
    private void OpenPauseMenu()
    {
        var client = _client!;
        var ready = !_menuCampaignPending && CampaignWorldReady() && !client.TimeLeap
            && !CutscenePresentation.Cinematic(client)
            // The arena's window selectclass leaves the pause menu to Escape on its first screen.
            && (string.IsNullOrEmpty(client.Registry.Get(ClientRegistry.Main, "WINDOW")) || _arena?.Visible == true)
            && !client.WorldName.Equals("Campaign", StringComparison.OrdinalIgnoreCase);
        if (_frontend!.OpenPause(client.Registry.Channel(2).Find("GAMESTATE") is not null,
            client.Registry.GetInt(ClientRegistry.Main, "CAMPAIGNPHASE"), ready)) { RefreshSaves(); }
    }

    private void RefreshSaves() => ReadSaves();

    private IReadOnlyList<CampaignSaveEntry> ReadSaves()
    {
        var saves = _saveCatalog!.Read();
        _frontend!.SetSaves(saves, _saveCatalog.Error);
        if (_saveCatalog.Error.Length > 0) { Console.WriteLine("Каталог сохранений: " + _saveCatalog.Error); }
        return saves;
    }

    private void HandleFrontend(KeyboardState keys, MouseState mouse)
    {
        var window = _frontend!;
        window.IsNetworkHost = _udp is not null;
        if (!_preferences.DarkCampaignUnlocked && (window.DarkCampaignUnlocked
            || _client?.Registry.Channel(2).Find("GAMESTATE")?.GetValue("DARKCAMPAIGNUNLOCKED") == "1"))
        {
            _preferences.DarkCampaignUnlocked = true;
            try { _preferences.Save(_preferencesPath); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            { window.Error = window.Format("§LREMAKE_OPTIONSSAVEFAILED", window.Reason(e)); Console.WriteLine("Не удалось сохранить разблокировку: " + e.Message); }
        }
        // SDL применяет fullscreen-режим лишь видимому окну; LoadContent ещё слишком рано.
        if (!_savedVideoModeApplied && DisplayModes.Visible(Window.Handle))
        {
            _savedVideoModeApplied = true;
            try { ApplySavedVideoMode(); }
            catch (InvalidOperationException e) { Console.WriteLine("Сохранённый видеорежим не применён: " + e.Message); }
        }
        // Реальные10 секунд не зависят от ограничения GameTime при длинном разрыве кадра.
        if (_videoRollback is not null && window.VideoModeConfirmationOpen
            && System.Diagnostics.Stopwatch.GetElapsedTime(_videoConfirmationStarted).TotalSeconds >= 10
            && window.Cancel() is { } timedOut) { FrontendCommand(timedOut); }
        if (_videoRollback is not null && !window.VideoModeConfirmationOpen) { RestoreVideoMode(); }
        // GAME steps wait while the arena's window is open (no phase is -1).
        if (_menuRoute?.Update(window, _now, _arena?.Visible == true || _arenaAsked ? -1 : _campaignWindow?.Phase ?? 0) is { } routed) { FrontendCommand(routed); }
        if (window.CapturesInput && _menuRoute is null && _guiRoute is null)
        {
            if (IsActive && (!keys.Equals(_previousKeys) || mouse.X != _previousMouse.X || mouse.Y != _previousMouse.Y
                || mouse.ScrollWheelValue != _previousMouse.ScrollWheelValue || mouse.LeftButton != _previousMouse.LeftButton))
            { window.Activity(_now); }
            if (!IsActive)
            { window.CancelSecret(); window.CancelPointer(); if (_frontendWasActive && window.BindingCapture.Length > 0) { window.Cancel(); } }
            if (IsActive)
            {
                foreach (var key in keys.GetPressedKeys().Where(key => _previousKeys.IsKeyUp(key)))
                {
                    if (key is >= Keys.A and <= Keys.Z) { window.ScanKey((char)('a' + (int)key - (int)Keys.A)); }
                    else if (key is >= Keys.D0 and <= Keys.D9) { window.ScanKey((char)('0' + (int)key - (int)Keys.D0)); }
                    else if (key == Keys.Space) { window.ScanKey(' '); }
                    else if (key is >= Keys.NumPad0 and <= Keys.Divide || key.ToString().StartsWith("Oem", StringComparison.Ordinal)) { window.ScanKey('\0'); }
                }
            }
            var point = new System.Numerics.Vector2(mouse.X * 640f / GraphicsDevice.Viewport.Width, mouse.Y * 480f / GraphicsDevice.Viewport.Height);
            if (window.BindingCapture.Length > 0)
            {
                if (IsActive && (DesktopBindings.Capture(keys, _previousKeys, mouse, _previousMouse) ?? DesktopGamePad.Capture(_pad, _previousPad)) is { } key
                    && window.CaptureBinding(key) is { } binding)
                { FrontendCommand(binding); }
            }
            else
            {
                if (IsActive && (mouse.X != _previousMouse.X || mouse.Y != _previousMouse.Y)) { window.Hover(point); }
                if (IsActive && mouse.LeftButton != _previousMouse.LeftButton && window.Pointer(point, mouse.LeftButton == ButtonState.Pressed) is { } clicked)
                { FrontendCommand(clicked); }
                if (window.TextEditing && Pressed(keys, Keys.Back)) { window.EraseText(); }
                // GW:1003A5C0: Backspace стирает символ имени новой игры, Delete очищает его.
                if (window.AcceptsName && Pressed(keys, Keys.Back)) { window.TypeText('\b'); }
                if (window.AcceptsName && Pressed(keys, Keys.Delete)) { window.TypeText('\x7f'); }
                // GW:100361E0: клавиша Delete окна загрузки спрашивает об удалении выбранной игры.
                if (window.LoadAnimation is not null && Pressed(keys, Keys.Delete)) { window.RequestDelete(); }
                if (Pressed(keys, Keys.Tab)) { window.MoveFocus(keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift) ? -1 : 1); }
                if (Pressed(keys, Keys.Down)) { window.Navigate(1, horizontal: false); }
                if (Pressed(keys, Keys.Up)) { window.Navigate(-1, horizontal: false); }
                if (Pressed(keys, Keys.Left) && window.Navigate(-1, horizontal: true) is { } previous) { FrontendCommand(previous); }
                if (Pressed(keys, Keys.Right) && window.Navigate(1, horizontal: true) is { } next) { FrontendCommand(next); }
                if (Pressed(keys, Keys.Enter) && window.Confirm() is { } command) { FrontendCommand(command); }
            }
        }
        _frontendWasActive = IsActive;
        if (window.TakePreferencesDirty())
        {
            try { _preferences.Save(_preferencesPath); Console.WriteLine($"Имя игрока: {_preferences.PlayerName}."); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            { window.Error = window.Format("§LREMAKE_OPTIONSSAVEFAILED", window.Reason(e)); Console.WriteLine("Не удалось сохранить имя игрока: " + e.Message); }
        }
        UpdateLanSearch();
        // Сетевой клиент забирает лишь собственный ввод; общий мир останавливает только локальный хост.
        if (_server is { } server && _session!.State == SessionState.InGame)
        {
            if (window.CapturesInput && !server.PausedByHost) { server.PausedByHost = true; _menuPaused = true; }
            else if (!window.CapturesInput && _menuPaused) { server.PausedByHost = false; _menuPaused = false; }
        }
    }

    internal void FrontendCommand(FrontendAction action)
    {
        try
        {
            switch (action.Command)
            {
                case "new":
                    StartMenuCampaign(null, action.Argument); break;
                case "pausemenu":
                    OpenPauseMenu(); break;
                case "load":
                    StartMenuCampaign(action.Argument, null); break;
                case "continue":
                    if (ReadSaves().FirstOrDefault(save => !save.Broken) is not { Path.Length: > 0 } latest) { _frontend!.Error = _frontend.Format("§LREMAKE_NOSAVES"); }
                    else { StartMenuCampaign(latest.Path, null); }
                    break;
                case "delete":
                    var (deleted, hidden) = _saveCatalog!.Delete(action.Argument);
                    Console.WriteLine($"Меню: удалена игра {action.Argument}, файлов {deleted}, скрыто сохранений установки {hidden}.");
                    RefreshSaves();
                    break;
                case "option": ApplyMenuOption(action.Argument); break;
                case "applyvideomode": ApplyVideoMode(); break;
                case "revertvideomode": RestoreVideoMode(); break;
                case "keepvideomode": KeepVideoMode(); break;
                case "binding": Console.WriteLine("Назначение изменено: " + action.Argument); break;
                case "saveoptions":
                    var saved = false;
                    try { _preferences.Save(_preferencesPath); saved = true; Console.WriteLine("Настройки сохранены после InfoScreen."); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                    { _frontend!.Error = _frontend.Format("§LREMAKE_OPTIONSSAVEFAILED", _frontend.Reason(e)); Console.WriteLine("Не удалось сохранить настройки: " + e.Message); }
                    finally { _frontend!.CompleteOptionsSave(saved); }
                    break;
                case "quit": Exit(); break;
                case "giveall":
                    if (_session!.State == SessionState.InGame && !_input!.CommandForced(_now, ControlCommands.GiveAll))
                    { _frontend!.Open("CHEATMENU"); _frontend.Error = _frontend.Format("§LREMAKE_COMMANDQUEUEFULL"); }
                    break;
                case "endchallenge":
                    _session!.GameCommand("endchallenge " + action.Argument); _frontend!.Close(); break;
                case "quitcampaign":
                    _session!.GameCommand("quitcampaign"); _frontend!.Close(); break;
                case "credits": _frontend!.Open(action.Argument.Length > 0 ? action.Argument : "CREDITS_MENU"); break;
                case "hostcoop": HostCoop(action.Argument); break;
                case "hostarena": HostArena(action.Argument); break;
                case "loadout": OpenArenaLoadout(); break;
                case "quittomenu": QuitMatchToMenu(); break;
                case "routeattack": _routeAttackUntil = _now + 0.4; break;
                case "join":
                    var address = action.Argument;
                    _frontend!.ShowConnecting();
                    _pendingNetwork = () => JoinGame(address);
                    break;
                case "canceljoin":
                    // Ещё не начатое подключение просто снимается, начатое уступает место своей игре.
                    _pendingNetwork = _menuJoin ? CancelMenuJoin : null;
                    break;
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            _frontend!.Error = e is RemakeException ? _frontend.Reason(e) : _frontend.Format("§LREMAKE_ACTIONFAILED", _frontend.Reason(e));
            Console.WriteLine("Меню: " + e.Message + (e.InnerException is { } inner ? " " + inner.Message : ""));
        }
    }

    // Класс объекта игры кампании, с ним ServerOptions создаёт сервер без --mode.
    private static readonly string CampaignGame = new ServerOptions().GameClass;

    private void StartMenuCampaign(string? source, string? campaign)
    {
        if (_server is null)
        { throw new RemakeException("REMAKE_HOSTONLY"); }
        var files = _client!.Files!;
        var definition = CampaignDefinition.Load(files.FindFile(@"Registry\Campaign.xrg")!);
        if (source is null && campaign!.Equals("Dark", StringComparison.OrdinalIgnoreCase) && !_frontend!.DarkCampaignAllowed)
        { throw new RemakeException("REMAKE_DARKLOCKED"); }
        var progress = new CampaignProgress(definition, source is null ? definition.NewGame(campaign!, _frontend!.Difficulty) : CampaignSave.Load(source));
        new CampaignEquipment(files.RpgTemplates).Validate(progress, files.Templates);
        if (_server[ServerWorld.GameObjectIndex] is not GameObject game) { throw new InvalidDataException("В мире нет объекта игры."); }
        var destination = source is null ? _saveCatalog!.NewPath(_frontend!.SaveName) : _saveCatalog!.LoadPath(source);
        // Занятый порт кооператива — отказ до записи; неудачная запись порт освобождает.
        var udp = _frontend!.HostingCoop && _udp is null ? ListenUdp() : null;
        try { CampaignSave.Save(destination, progress.SaveFileState(DateTime.Now)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            udp?.Dispose();
            throw new RemakeException("REMAKE_SAVEFAILED", e);
        }
        if (udp is not null) { AcceptUdp(udp); }
        if (!_server.GameClass.Equals(CampaignGame, StringComparison.OrdinalIgnoreCase) && files.HasWorld("Campaign"))
        {
            // ReviewV11 C11-4: в объекте игры матча (--mode) кампания начиналась как DM с её миссиями.
            _server.UseGame(CampaignGame, null);
            _network!.GameType = "Campaign";
            _server.ChangeWorld("Campaign");
            game = (GameObject)_server[ServerWorld.GameObjectIndex]!;
        }
        game.CampaignSavePath = destination;
        _menuCampaignVersion = _client.Registry.Version(2);
        _menuCampaignPending = true;
        game.LoadCampaign(progress);
        _frontend!.Close();
        Console.WriteLine($"Меню: {progress.Name}, сложность {progress.Difficulty}, сохранение {destination}.");
    }

    // ReviewV12 C12-6: настройки пишет выход из их окна; закрытие игры прямо из него их теряло.
    private void SaveOptionsOnExit()
    {
        if (!_preferences.Changed) { return; }
        try { _preferences.Save(_preferencesPath); Console.WriteLine("Настройки сохранены при выходе."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        { Console.WriteLine("Не удалось сохранить настройки: " + e.Message); }
    }

    private void ApplyMenuOption(string name)
    {
        if (!int.TryParse(name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)) { return; }
        if (id == 25 && Services.GetService(typeof(IGraphicsDeviceManager)) is GraphicsDeviceManager manager)
        {
            manager.SynchronizeWithVerticalRetrace = DesktopOptions.MergeVSync(_options.VSync, _preferences.VSync); manager.ApplyChanges();
        }
        if (id == 26) { _renderer?.SetAnisotropy(_preferences.OptionValue(26, GraphicsMeasurement.MaximumAnisotropy())); }
        if (id == 21) { _renderer?.SetSplineDetail(_preferences.SplineDetail); }
        if (id is 15 or 16) { ApplyTexturePicmip(); }
        if (id is 8 or 22) { _renderer?.SetSurfaceOptions(_preferences.SurfaceOptions); }
        if (id == 7) { LogBrightness(); }
        if (id == 18)
        {
            _settings.Wallmarks = _preferences.Wallmarks;
            Console.WriteLine($"Следы поверхностей: включены {(_settings.Wallmarks ? 1 : 0)}.");
        }
        if (id == 19)
        {
            _settings.CharacterShadows = _preferences.CharacterShadows;
            Console.WriteLine($"Тени персонажей: режим {_settings.CharacterShadows}.");
        }
        _settings.ApplyRemakeOptions(_preferences);
        if (_input is { } input) { input.MouseSpeedX = _preferences.Presentation.MouseSpeedX; input.MouseSpeedY = _preferences.Presentation.MouseSpeedY; }
        _subtitlesOff = DesktopOptions.MergeSubtitlesOff(_options.SubtitlesOff, _preferences.SubtitlesOff);
        _soundVolume = _preferences.SoundVolume; _musicVolume = _preferences.MusicVolume;
        _sound?.ApplyPreferences(new SoundLevels(_preferences.SoundVolume, _preferences.MusicVolume, _preferences.Sound3D));
    }

    private void ApplyTexturePicmip()
    {
        for (var textureClass = 0; textureClass < 8; textureClass++)
        {
            if (_preferences.TryTexturePicmip(textureClass, out var level)) { _renderer?.SetTexturePicmip(textureClass, level); }
        }
    }

    private void LogBrightness() => Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"Яркость кадра: значение {_preferences.Brightness:R}; гамма {_preferences.DeviceBrightness:R}; overbright {_preferences.Overbright:R}."));
}
