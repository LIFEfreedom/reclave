namespace Reclave.Game.Client;

/// <summary>
/// GW:10035720, состояние <c>+1160</c> окна загрузки: 3→4 — вход <c>Gui_Load_01</c> один раз, 2 — окно
/// (список, панель, наплыв <c>01G</c>), 5→6 — выход <c>Gui_Load_01B</c>, после него — загрузка.
/// </summary>
public sealed class LoadGameAnimation
{
    // Однокадровые ролики (15 fps, 1 кадр): наплыв и картинки кампаний держат свой кадр.
    private static readonly MenuVideo Glow = new("*VIDEO_Gui_Load_01G", 0);
    private static readonly MenuVideo Light = new("*VIDEO_Gui_Load_01L", 0);
    private static readonly MenuVideo Dark = new("*VIDEO_Gui_Load_01D", 0);
    public MenuVideo Background { get; private set; } = new("*VIDEO_Gui_Load_01", 0, Sound: true);
    public bool Ready { get; private set; }
    public bool Exiting { get; private set; }
    /// <summary>Время перехода в состояние 2 (<c>+1104</c>): от него пульсирует наплыв <c>01G</c>.</summary>
    public double ReadySince { get; private set; }
    public FrontendAction Pending { get; private set; }
    public static string GlowSurface => Glow.Surface;
    public static string CampaignSurface(bool dark) => (dark ? Dark : Light).Surface;

    public IReadOnlyList<MenuVideo> Videos => Ready ? [Background, Glow, Light, Dark] : [Background];

    /// <summary>Enter в состоянии 4 (GW:100361E0 → 10025A80) пропускает вход.</summary>
    public void Skip(double now) { if (!Ready && !Exiting) { Ready = true; ReadySince = now; } }

    /// <summary>GW:100340F0: состояние 5 — выход <c>01B</c>, действие ждёт его конца.</summary>
    public bool BeginExit(FrontendAction action)
    {
        if (!Ready || Exiting) { return false; }
        Ready = false; Exiting = true; Pending = action;
        Background = new MenuVideo("*VIDEO_Gui_Load_01B", 1, Sound: true);
        return true;
    }

    /// <summary>Конец ролика: вход открывает окно, выход возвращает true (хост выполняет действие).</summary>
    public bool Complete(MenuVideo video, double now)
    {
        if (video != Background) { return false; }
        if (Exiting) { return true; }
        if (!Ready) { Ready = true; ReadySince = now; }
        return false;
    }

    /// <summary>GW:10035720: альфа <c>01G</c> = (sin(t − t₂ + 4.71) + 1) · 64, от 0 до 128.</summary>
    public uint GlowAlpha(double now) => (uint)Math.Clamp((int)((Math.Sin(now - ReadySince + 4.71) + 1) * 64), 0, 255);
}
