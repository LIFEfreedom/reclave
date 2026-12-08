namespace Reclave.Game.Client;

/// <summary>
/// <c>CMWnd_P3SelectDifficulty</c> (GW:10046F70, 10047430, 10047640), состояние <c>+260</c>: 2→3 — вход
/// <c>GUI_Difficulty_1</c>, 5 — выбор (подписи и пульс фокуса кнопок), 6→7 — выход <c>GUI_Difficulty_2</c>,
/// 1 — <c>cg_menu "NEWGAME"</c>. Подтверждение на входе перематывает его к последнему кадру и сразу даёт
/// выбор, на выходе — сразу открывает NEWGAME.
/// </summary>
public sealed class DifficultyAnimation(IReadOnlyList<string> focusSurfaces)
{
    private int _version;
    public MenuVideo Background { get; private set; } = new("*VIDEO_GUI_Difficulty_1", 0, Sound: true);
    public bool Ready { get; private set; }
    public bool Exiting { get; private set; }

    /// <summary>Однокадровые рамки фокуса (<c>TEXTURE</c> кнопок) нужны только в выборе.</summary>
    public IReadOnlyList<MenuVideo> Videos => Ready ? [Background, .. focusSurfaces.Select(surface => new MenuVideo(surface, 0))] : [Background];

    /// <summary>GW:10047640, состояние 3: <c>10025A80</c> с переходом к концу ролика, затем 5.</summary>
    public void Skip()
    {
        if (Ready || Exiting) { return; }
        Background = new MenuVideo(Background.Surface, ++_version, SeekEnd: true);
        Ready = true;
    }

    /// <summary>Состояние 5 → 6: выход <c>GUI_Difficulty_2</c>; новое окно откроется после него.</summary>
    public bool BeginExit()
    {
        if (!Ready || Exiting) { return false; }
        Ready = false; Exiting = true;
        Background = new MenuVideo("*VIDEO_GUI_Difficulty_2", ++_version, Sound: true);
        return true;
    }

    /// <summary>Конец ролика: вход даёт выбор, выход возвращает true (открыть NEWGAME).</summary>
    public bool Complete(MenuVideo video)
    {
        if (video != Background) { return false; }
        if (Exiting) { return true; }
        Ready = true;
        return false;
    }

    /// <summary>GW:100471D0: альфа рамки фокуса (sin 8t · 64 + 192) / 4, от 32 до 64.</summary>
    public static uint FocusAlpha(double time) => (uint)Math.Clamp((int)((Math.Sin(time * 8) * 64 + 192) * 0.25), 0, 255);
}
