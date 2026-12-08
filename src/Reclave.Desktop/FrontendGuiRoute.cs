using System.Globalization;
using System.Numerics;
using Reclave.Game.Client;

namespace Reclave.Desktop;

/// <summary>Диагностика оконного маршрута через API клиента, без системного ввода.</summary>
internal sealed class FrontendGuiRoute
{
    private readonly List<(string Window, string Verb, string Argument, Vector2 Point)> _steps = [];
    private int _next;
    private double _started = -1, _last = -1;
    public bool Complete => _next == _steps.Count;

    public FrontendGuiRoute(string path)
    {
        foreach (var line in File.ReadLines(path).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length < 2) { throw new ArgumentException("Неверная строка маршрута меню."); }
            var point = Vector2.Zero;
            var valid = words[1] switch
            {
                "enter" or "wait" or "ready" or "back" or "tab" or "left" or "right" => words.Length == 2,
                "attack" => words.Length == 2 && words[0].Equals("GAME", StringComparison.OrdinalIgnoreCase),
                "up" or "down" => words.Length == 2 && words[0].Equals("ARENA", StringComparison.OrdinalIgnoreCase),
                "pause" => words[0].Equals("GAME", StringComparison.OrdinalIgnoreCase)
                    && (words.Length == 2 || words.Length == 3
                        && int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out var phase)
                        && phase is 0 or 2 or 5 or 6 or 8 or 9 or 10 or 12),
                "select" or "movie" or "keys" or "type" => words.Length == 3,
                "bind" => words.Length == 3 && DesktopBindings.CanBind(words[2].ToUpperInvariant()),
                "delay" => words.Length == 3 && double.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var delay)
                    && double.IsFinite(delay) && delay is > 0 and <= 120,
                "click" or "hover" => words.Length == 4 && float.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out point.X)
                    && float.TryParse(words[3], NumberStyles.Float, CultureInfo.InvariantCulture, out point.Y) && float.IsFinite(point.X) && float.IsFinite(point.Y),
                _ => false,
            };
            if (!valid || _steps.Count >= 32) { throw new ArgumentException("Неверный маршрут меню (не более 32 шагов)."); }
            _steps.Add((words[0].ToUpperInvariant(), words[1], words.Length > 2 ? words[2] : "", point));
        }
        if (_steps.Count == 0) { throw new ArgumentException("Пустой маршрут меню."); }
    }

    public FrontendAction? Update(FrontendWindow window, double seconds, int campaignPhase = 0)
    {
        if (Complete) { return null; }
        if (_started < 0) { _started = seconds; }
        if (seconds - _started > 600) { throw new InvalidDataException("Маршрут меню не завершился: " + window.ActiveWindow); }
        var step = _steps[_next];
        var pausePhase = step.Verb == "pause" && step.Argument.Length > 0
            ? int.Parse(step.Argument, NumberStyles.None, CultureInfo.InvariantCulture) : 2;
        // A GAME step other than pause runs in the campaign's mission (2) or a match (0).
        var gamePhase = step.Verb == "pause" ? campaignPhase == pausePhase : campaignPhase is 0 or 2;
        if (step.Window == "ARENA" || (step.Window == "GAME" ? !gamePhase || window.CapturesInput : window.ActiveWindow != step.Window) || seconds - _last < 0.25
            || step.Verb == "delay" && seconds - Math.Max(_last, _started) < double.Parse(step.Argument, CultureInfo.InvariantCulture)
            || step.Window == "DIALOG" && !window.DialogReady && step.Verb != "back"
            || !window.AnimationReady && step.Verb is not ("wait" or "delay")
                && !(window.MenuAnimation?.Exiting == true && step.Verb is ("enter" or "back"))
            || step.Verb == "movie" && window.Scroller?.Movie != step.Argument) { return null; }
        _last = seconds; _next++;
        Console.WriteLine($"Меню-шаг {_next}: {step.Window} {step.Verb} {step.Argument}.");
        if (step.Verb == "pause") { return new FrontendAction("pausemenu"); }
        if (step.Verb == "attack") { return new FrontendAction("routeattack"); }
        if (step.Verb == "click") { window.Pointer(step.Point, down: true); return window.Pointer(step.Point, down: false); }
        if (step.Verb == "hover") { window.Hover(step.Point); return null; }
        if (step.Verb == "tab") { window.MoveFocus(1); return null; }
        if (step.Verb is "left" or "right") { return window.Navigate(step.Verb == "left" ? -1 : 1, horizontal: true); }
        if (step.Verb == "keys") { foreach (var key in step.Argument) { window.ScanKey(key); } return null; }
        // Ввод текста в поле окна «Мультиплеер» (имя, IP) или имени NEWGAME, как символы Window.TextInput.
        if (step.Verb == "type") { foreach (var c in step.Argument) { window.TypeText(c); } return null; }
        if (step.Verb == "bind") { return window.CaptureBinding(step.Argument); }
        return step.Verb == "enter" ? window.Confirm() : step.Verb == "back" ? window.Cancel() : step.Verb == "select" ? window.Select(step.Argument) : null;
    }

    /// <summary>
    /// The arena's window selectclass (decisions.md 44): <c>ARENA enter|back|left|right|up|down|wait|delay
    /// &lt;s&gt;|click &lt;x&gt; &lt;y&gt;|hover &lt;x&gt; &lt;y&gt;</c>, taken while the window takes input.
    /// </summary>
    public void UpdateArena(ArenaLoadoutWindow? arena, double seconds)
    {
        if (Complete || _steps[_next].Window != "ARENA" || arena is not { InputReady: true }) { return; }
        if (_started < 0) { _started = seconds; }
        var step = _steps[_next];
        if (seconds - _last < 0.25
            || step.Verb == "delay" && seconds - Math.Max(_last, _started) < double.Parse(step.Argument, CultureInfo.InvariantCulture)) { return; }
        _last = seconds; _next++;
        Console.WriteLine($"Меню-шаг {_next}: ARENA {step.Verb} {step.Argument} ({arena.Screen}).");
        switch (step.Verb)
        {
            case "click": arena.Hover(step.Point); arena.Pointer(step.Point, down: true); arena.Pointer(step.Point, down: false); break;
            case "hover": arena.Hover(step.Point); break;
            case "enter": arena.Confirm(); break;
            case "back": arena.Back(); break;
            case "left" or "right": arena.Horizontal(step.Verb == "left" ? -1 : 1); break;
            case "up" or "down": arena.Move(step.Verb == "up" ? -1 : 1); break;
        }
    }
}
