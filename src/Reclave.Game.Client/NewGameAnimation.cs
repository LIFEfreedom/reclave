using System.Globalization;
using System.Numerics;

namespace Reclave.Game.Client;

/// <summary>
/// <c>CMWnd_P3NewGame</c> (GW:1003A2F0…1003BE00). Стадия <c>+336</c>: 1→2 — вход <c>Gui_NewTp_01</c>,
/// 3 — ввод имени, 4→5 — вход выбора (<c>Gui_NewES_01</c>, у закрытой Тьмы <c>GUI_ESDL_01</c>), 6 — выбор
/// кампании. Сторона <c>+340</c>: 1→2 вход <c>Gui_NewES_Light</c> и звук <c>guilight</c>, 3→4 цикл
/// <c>…LightG</c>; 5→6 вход <c>Gui_NewES_Dark</c> (<c>GUI_ESDL_Dark</c>) и <c>guidark</c>, 7→8 цикл
/// <c>…DarkG</c> (<c>GUI_ESDL_L_Dark</c>). Подтверждение запускает затемнение <c>10025A10</c> на 0,4 с.
/// </summary>
public sealed class NewGameAnimation
{
    public enum Stage { TypingIntro, Typing, CampaignIntro, Campaign }

    private const int ParticleSlots = 4;
    private static readonly MenuVideo SmallFocus = new("*VIDEO_Gui_NewTP_F1", 0);
    private static readonly MenuVideo WideFocus = new("*VIDEO_Gui_NewTP_F2", 0);
    private readonly (MenuVideo Video, Vector2 At, bool Active)[] _particles = new (MenuVideo, Vector2, bool)[ParticleSlots];
    private int _version, _nextParticle;
    private double _leaveStarted = -1;
    private readonly Queue<string> _sounds = [];

    public Stage Current { get; private set; } = Stage.TypingIntro;
    public MenuVideo Background { get; private set; } = new("*VIDEO_Gui_NewTp_01", 0, Sound: true);
    /// <summary>Видео половины экрана у выбора кампании; у прочих стадий null.</summary>
    public MenuVideo? Side { get; private set; }
    public bool SideDark { get; private set; }
    /// <summary>Тьма закрыта (GW:1003A950): ни <c>CAMPAIGN_DARKCAMPAIGNUNLOCKED</c>, ни секрета.</summary>
    public bool DarkLocked { get; private set; }
    public bool Ready => Current is Stage.Typing or Stage.Campaign && !Leaving;
    public bool Leaving => _leaveStarted >= 0;
    public string PendingCampaign { get; private set; } = "";

    public static string SmallFocusSurface => SmallFocus.Surface;
    public static string WideFocusSurface => WideFocus.Surface;

    public IReadOnlyList<MenuVideo> Videos
    {
        get
        {
            var videos = new List<MenuVideo>(8) { Background };
            if (Current == Stage.Typing)
            {
                videos.Add(SmallFocus); videos.Add(WideFocus);
                foreach (var particle in _particles) { if (particle.Active) { videos.Add(particle.Video); } }
            }
            if (Side is { } side) { videos.Add(side); }
            return videos;
        }
    }

    /// <summary>Активные частицы: поверхность и левый верхний угол кнопки, от которого они рисуются.</summary>
    public IEnumerable<(string Surface, Vector2 At)> Particles =>
        _particles.Where(particle => particle.Active).Select(particle => (particle.Video.Surface, particle.At));

    public string? TakeSound() => _sounds.TryDequeue(out var sound) ? sound : null;

    /// <summary>Стадия 4: вход выбора кампании; закрытая Тьма выбирает ролики с клеткой (GW:1003BE00).</summary>
    public void BeginCampaign(bool darkLocked)
    {
        DarkLocked = darkLocked; Current = Stage.CampaignIntro; Side = null; SideDark = false;
        Array.Clear(_particles);
        Background = new MenuVideo(darkLocked ? "*VIDEO_GUI_ESDL_01" : "*VIDEO_Gui_NewES_01", ++_version, Sound: true);
    }

    /// <summary>GW:1003AF30: ←/→ в состояниях 2/4 и 6/8 меняют сторону со звуком <c>menu_select</c>.</summary>
    public bool SelectSide(bool dark)
    {
        if (Current != Stage.Campaign || Leaving || dark == SideDark) { return false; }
        _sounds.Enqueue("menu_select");
        StartSide(dark);
        return true;
    }

    /// <summary>Подтверждение стороны: закрытая Тьма — <c>gui_error</c>, иначе <c>menu_ok</c> и затемнение.</summary>
    public bool Choose(double now)
    {
        if (Current != Stage.Campaign || Leaving) { return false; }
        if (SideDark && DarkLocked) { _sounds.Enqueue("gui_error"); return false; }
        _sounds.Enqueue("menu_ok");
        PendingCampaign = SideDark ? "Dark" : "Light";
        _leaveStarted = now;
        return true;
    }

    /// <summary>GW:10026260: затемнение (t − t₀) · 2.5 · 255; после 0,4 с выбор уходит хосту.</summary>
    public string? Update(double now)
    {
        if (!Leaving || now - _leaveStarted < 0.4) { return null; }
        _leaveStarted = -1;
        return PendingCampaign;
    }

    public float FadeAlpha(double now) => Leaving ? (float)Math.Clamp((now - _leaveStarted) * 2.5, 0, 1) : 0;

    /// <summary>Частица у кнопки нажатой клавиши: четыре слота по кругу (<c>+424</c>), каждый со своим роликом.</summary>
    public void Particle(Vector2 buttonCorner)
    {
        if (Current != Stage.Typing) { return; }
        var slot = _nextParticle;
        _nextParticle = (_nextParticle + 1) % ParticleSlots;
        var surface = "*VIDEO_GUI_Particle_0" + (slot + 1).ToString(CultureInfo.InvariantCulture);
        _particles[slot] = (new MenuVideo(surface, ++_version), buttonCorner, true);
    }

    public void Complete(MenuVideo video)
    {
        if (video == Background)
        {
            if (Current == Stage.TypingIntro) { Current = Stage.Typing; }
            else if (Current == Stage.CampaignIntro) { Current = Stage.Campaign; StartSide(dark: false); }
            return;
        }
        if (Side is { Loop: false } side && video == side)
        {
            Side = new MenuVideo(SideDark ? DarkLocked ? "*VIDEO_GUI_ESDL_L_Dark" : "*VIDEO_Gui_NewES_DarkG" : "*VIDEO_Gui_NewES_LightG",
                ++_version, Loop: true);
            return;
        }
        for (var i = 0; i < _particles.Length; i++)
        {
            if (_particles[i].Active && _particles[i].Video == video) { _particles[i].Active = false; }
        }
    }

    private void StartSide(bool dark)
    {
        SideDark = dark;
        Side = new MenuVideo(dark ? DarkLocked ? "*VIDEO_GUI_ESDL_Dark" : "*VIDEO_Gui_NewES_Dark" : "*VIDEO_Gui_NewES_Light", ++_version);
        _sounds.Enqueue(dark ? "guidark" : "guilight");
    }
}
