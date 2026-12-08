using System.Globalization;
using System.Numerics;
using Reclave.Game.Client;

namespace Reclave.Desktop;

/// <summary>Ресурсный стенд GUI: действия внутри клиента, без управления системной мышью.</summary>
internal sealed class CampaignGuiRoute
{
    private readonly string[][] _steps;
    private int _index;
    private double _started = -1;
    private double _next;
    private int _phase = -1;
    private int _scene;
    private double _phaseStarted;
    private int? _result;
    private int? _death;
    private int? _coins;
    private string? _checkpoint;
    private string? _placement;
    private string[]? _controls;
    private string? _capture;
    private bool _playing;
    public bool Complete => _index == _steps.Length && !_playing;

    public int? TakeResult() { var result = _result; _result = null; return result; }
    public int? TakeDeath() { var death = _death; _death = null; return death; }
    public int? TakeCoins() { var coins = _coins; _coins = null; return coins; }
    public string? TakeCheckpoint() { var checkpoint = _checkpoint; _checkpoint = null; return checkpoint; }
    public string? TakePlacement() { var placement = _placement; _placement = null; return placement; }
    public string[]? TakeControls() { var controls = _controls; _controls = null; return controls; }
    public string? TakeCapture() { var capture = _capture; _capture = null; return capture; }
    public void FinishControls() => _playing = false;

    public CampaignGuiRoute(string path)
    {
        _steps = [.. File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))];
        if (_steps.Length is < 1 or > 64) { throw new InvalidDataException("GUI-маршрут должен содержать 1–64 действия."); }
        foreach (var step in _steps)
        {
            if (step.Length < 2 || !int.TryParse(step[0], CultureInfo.InvariantCulture, out var phase) || phase is < 2 or > 12)
            { throw new InvalidDataException("В GUI-маршруте нужна фаза 2–12 перед действием."); }
            var valid = step[1] switch
            {
                "select" or "playcutscene" => step.Length == 3,
                "enter" => step.Length == 2,
                "skip" => phase == 5 && step.Length == 2,
                "wait" => step.Length == 2 || step.Length == 3
                    && float.TryParse(step[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var delay) && float.IsFinite(delay) && delay is > 0 and <= 30,
                "back" => (phase is 8 or 10) && step.Length == 2,
                "equip" => phase == 8 && step.Length == 2,
                "left" or "right" or "up" or "down" => phase is 5 or 8 && step.Length == 2,
                "result" => phase == 2 && step.Length == 3 && step[2] is "1" or "-1",
                "die" => phase == 2 && step.Length == 3 && (step[2] == "all"
                    || int.TryParse(step[2], NumberStyles.None, CultureInfo.InvariantCulture, out var client) && client >= 0),
                "coins" => phase == 2 && step.Length == 3 && int.TryParse(step[2], NumberStyles.None, CultureInfo.InvariantCulture, out var coins) && coins >= 0,
                "checkpoint" => phase == 2 && step.Length == 3,
                "place-near" => phase == 2 && step.Length == 3,
                "capture" => step.Length == 3 && step[2].Length is > 0 and <= 40 && step[2].All(c => char.IsAsciiLetterOrDigit(c) || c == '-'),
                "fight" => phase == 2 && step.Length == 4 && int.TryParse(step[2], NumberStyles.None, CultureInfo.InvariantCulture, out var target) && target is > 0 and < 4096 && byte.TryParse(step[3], NumberStyles.None, CultureInfo.InvariantCulture, out _),
                "survive" => phase == 2 && step.Length == 3 && byte.TryParse(step[2], NumberStyles.None, CultureInfo.InvariantCulture, out _),
                "await-model" => phase == 2 && step.Length == 3 && int.TryParse(step[2], NumberStyles.None, CultureInfo.InvariantCulture, out var model) && model is > 0 and < 4096,
                "await-hud" => phase == 2 && step.Length == 3 && step[2] is "1" or "2" or "3",
                "walk" => phase == 2 && step.Length == 5 && step.Skip(2).All(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v)),
                "page" => phase == 10 && step.Length == 3 && int.TryParse(step[2], NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page is >= 1 and <= 32,
                "click" => step.Length == 4 && step.Skip(2).All(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v)),
                _ => false,
            };
            if (!valid) { throw new InvalidDataException("GUI-действия: select <испытание>, playcutscene <ролик>, click <x> <y>, enter, wait; снаряжение: 8 left|right|up|down|back|equip; диагностика: 2 result 1|-1, 2 die <клиент>|all, 10 page 1–32."); }
        }
    }

    public string? Update(CampaignWindow window, double now)
    {
        if (Complete || _playing) { return null; }
        if (_started < 0) { _started = now; }
        if (_phase != window.Phase || window.Phase == 6 && _scene != window.CutsceneSequence)
        { _phase = window.Phase; _scene = window.CutsceneSequence; _phaseStarted = now; }
        if (now - _started > (_steps.Any(s => s[1] == "survive" || s[0] == "6") ? 660 : 180)) { throw new InvalidDataException($"GUI-маршрут не достиг действия {_index + 1}; текущая фаза {_phase}."); }
        var step = _steps[_index];
        if (window.Phase == 5 && step[1] is "enter" or "click" or "left" or "right" or "up" or "down" && !window.MapVideoReady) { return null; }
        if (window.Phase == 10 && step[1] is "enter" or "back" or "click" && !window.ScoreboardVideoReady) { return null; }
        var skipEquipment = step[1] == "equip" && window.Phase is 9 or 12;
        var equipmentInput = window.Phase == 8 && step[1] is ("click" or "enter" or "back" or "equip" or "left" or "right" or "up" or "down");
        if (equipmentInput && !window.EquipmentInputReady) { return null; }
        if (now < _next || int.Parse(step[0], CultureInfo.InvariantCulture) != window.Phase && !skipEquipment
            || window.Phase == 6 && now - _phaseStarted < 1.25) { return null; }
        _index++; _next = now + 0.25;
        if (step[1] == "wait" && step.Length == 3) { _next = now + float.Parse(step[2], CultureInfo.InvariantCulture); }
        string? command = null;
        switch (step[1])
        {
            case "playcutscene": command = window.CutsceneCommand(step[2]) ?? throw new InvalidDataException("GUI-маршрут: ролик недоступен."); break;
            case "select":
                if (window.Phase != 5 || !window.Choices.Any(c => c.Key.Equals(step[2], StringComparison.OrdinalIgnoreCase)))
                { throw new InvalidDataException($"GUI-маршрут: испытание '{step[2]}' недоступно."); }
                if (!window.SelectMapChallenge(step[2])) { throw new InvalidDataException("GUI-маршрут: испытание недоступно."); }
                break;
            case "click":
                var point = new Vector2(float.Parse(step[2], CultureInfo.InvariantCulture), float.Parse(step[3], CultureInfo.InvariantCulture));
                window.Pointer(point, true); command = window.Pointer(point, false);
                break;
            case "result": _result = int.Parse(step[2], CultureInfo.InvariantCulture); break;
            case "die": _death = step[2] == "all" ? -1 : int.Parse(step[2], CultureInfo.InvariantCulture); break;
            case "coins": _coins = int.Parse(step[2], CultureInfo.InvariantCulture); break;
            case "checkpoint": _checkpoint = step[2]; break;
            case "place-near": _placement = step[2]; break;
            case "capture": _capture = step[2]; break;
            case "fight" or "survive" or "walk" or "await-model" or "await-hud": _controls = step; _playing = true; break;
            case "back":
                if (window.Phase == 8)
                {
                    if (!window.Back(out command)) { throw new InvalidDataException("GUI-маршрут: возврат из снаряжения недоступен."); }
                }
                else { window.ReplayCommand(); }
                break;
            case "equip":
                if (!skipEquipment)
                {
                    command = window.ReadyCommand();
                    if (window.Phase == 8 && window.EquipmentScreen != CampaignEquipmentScreen.Outro && !window.EquipmentWaiting)
                    { throw new InvalidDataException("GUI-маршрут: снаряжение недоступно."); }
                }
                break;
            case "left" or "right": command = window.HorizontalCommand(step[1] == "right" ? 1 : -1); break;
            case "up" or "down": window.MoveSelection(step[1] == "down" ? 1 : -1); break;
            case "page":
                var page = int.Parse(step[2], CultureInfo.InvariantCulture) - 1;
                if (page >= window.ScoreboardPages.Count) { throw new InvalidDataException("GUI-маршрут: нет страницы табло."); }
                window.MoveSelection(page - window.ScoreboardPage);
                break;
            case "skip": window.ConfirmCommand(); break;
            case "enter":
                var before = window.ScoreboardPage;
                command = window.ConfirmCommand();
                if (command is null && window.Phase != 8 && (window.Phase != 10 || window.ScoreboardPage == before && !window.ScoreboardBusy))
                { throw new InvalidDataException("GUI-маршрут: подтверждение недоступно."); }
                break;
        }
        Console.WriteLine($"GUI route {_index}/{_steps.Length}: {string.Join(' ', step)}; команда {command ?? "—"}; герой {window.Character}, свободное золото {window.FreeGold}.");
        return command;
    }
}
