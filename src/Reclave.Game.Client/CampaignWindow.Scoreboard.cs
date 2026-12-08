using System.Globalization;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

public sealed partial class CampaignWindow
{
    private RegistryNode? _scoreboard;
    private int _scoreboardVideoVersion;
    private bool _scoreboardVideoReady;
    private float _scoreboardStarted = float.NaN;
    private int _scoreboardRevealRow;
    private float _scoreboardRevealAlpha;

    public MenuVideo? ScoreboardVideo => Phase == 10 && _scoreboard?.GetValue("VIDEO") is { Length: > 0 } id
        ? new MenuVideo("*VIDEO_" + id, _scoreboardVideoVersion, Sound: true) : null;
    public bool ScoreboardVideoReady => ScoreboardVideo is null || _scoreboardVideoReady;

    public void CompleteScoreboardVideo(MenuVideo video)
    {
        if (ScoreboardVideo == video) { _scoreboardVideoReady = true; }
    }

    private void ResetScoreboard()
    {
        ResetScoreboardTransition();
        _scoreboardVideoVersion++; _scoreboardVideoReady = false;
        _scoreboardStarted = float.NaN;
        _scoreboardRevealRow = 0; _scoreboardRevealAlpha = 0;
    }

    private void SetScoreboardPage(int page)
    {
        if (ScoreboardBusy) { return; }
        if (_scoreboardPage == page) { return; }
        _scoreboardPage = page;
        _scoreboardRevealRow = 0; _scoreboardRevealAlpha = 0;
    }

    /// <summary>GW1005F670/1005E140: две колонки победы, центрированный провал и построчное появление.</summary>
    private void RenderScoreboard(IOverlaySink sink, float time)
    {
        if (float.IsNaN(_scoreboardStarted)) { _scoreboardStarted = time; }
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
        if (ScoreboardVideo is { } video)
        {
            // CRC_Util2D10022440: UV = координата * scale / размер текстуры, не обрезка ширины до80%.
            var special = video.Surface.Equals("*VIDEO_GUI_Scoreboard_1", StringComparison.OrdinalIgnoreCase)
                || video.Surface.Equals("*VIDEO_GUI_MFL_01", StringComparison.OrdinalIgnoreCase)
                || video.Surface.Equals("*VIDEO_GUI_MFD_01", StringComparison.OrdinalIgnoreCase);
            sink.Image(video.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7F,
                special ? new Vector4(0, 0, 512, 480) : new Vector4(0, 0, 640, 480));
            if (!_scoreboardVideoReady) { return; }
        }
        if (time - _scoreboardStarted <= 1) { return; }
        var page = ScoreboardPages[_scoreboardPage];
        _ = int.TryParse(page.GetValue("TYPE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var type);
        if (type == CoopStatsPage) { RenderCoopStats(sink, page, time); }
        else if (_scoreboard?.GetValue("SCOREBOARDMODE") != "1")
        {
            var y = 230f;
            Row("TITLE", 0, 22, 1, 0, 640, ref y, centered: true);
            y += 125;
            Row("TEXT0", 1, 18, 2, 0, 640, ref y, centered: true);
        }
        else
        {
            var y = 140f;
            Row("TITLE", 0, 22, 1, 75, 220, ref y);
            y += 25;
            if (type == 0)
            {
                Row("TEXT0", 2, 18, 2, 75, 220, ref y);
                Row("TEXT1", 3, 20, 0, 75, 220, ref y);
                y = 190;
                Row("TEXT2", 1, 18, 2, 355, 215, ref y);
                Row("TEXT3", 4, 20, 0, 355, 215, ref y);
            }
            else
            {
                Row("TEXT0", 1, 18, 2, 75, 220, ref y);
                Row("TEXT1", 2, 18, type == 1 ? 2 : 0, 75, 220, ref y);
                Row("TEXT2", 3, 18, 2, 75, 220, ref y);
            }
            if (type is 0 or 1 && page.GetValue("SURFACE") is { Length: > 0 } surface)
            { sink.Surface(surface, new Vector4(397, 170, 130, 127), 0xFF808080, time); }
            if (type is 2 or 3 && page.GetValue("MODEL") is { Length: > 0 } model)
            {
                var itemType = (page.GetValue("ITEM_TYPE") ?? "").Split('_')[0];
                var rectangle = type == 3 ? new Vector4(280, 80, 350, 350)
                    : itemType.Equals("SHIELD", StringComparison.OrdinalIgnoreCase) ? new Vector4(405, 175, 125, 125)
                    : itemType.Equals("MELEE", StringComparison.OrdinalIgnoreCase) || itemType.Equals("RANGED", StringComparison.OrdinalIgnoreCase)
                        ? new Vector4(340, 100, 250, 250) : new Vector4(280, 80, 350, 350);
                _ = int.TryParse(page.GetValue("ANIM_SEQ"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sequence);
                sink.Model(model, rectangle, time, page.GetValue("ANIM") ?? "", sequence, time - _scoreboardStarted, itemType);
            }
        }
        // Оригинал прибавляет0.1 на Paint, а не на такт сервера. Переключение страницы сбрасывает проявление.
        if (_scoreboardRevealRow < 16)
        {
            _scoreboardRevealAlpha = (float)((double)_scoreboardRevealAlpha + 0.1);
            if (_scoreboardRevealAlpha > 1) { _scoreboardRevealAlpha = 0; _scoreboardRevealRow++; }
        }

        void Row(string key, int index, float size, int palette, float x, float width, ref float y, bool centered = false)
        {
            var value = text.Format(page.GetValue(key) ?? "").Replace('|', '\n');
            if (value.Length == 0 || _scoreboardRevealRow < index) { return; }
            var color = GuiWindow.BindingTextColor(time, key == "TITLE" ? 0 : type == 0
                ? key == "TEXT0" ? 1 : key == "TEXT1" ? 2 : key == "TEXT2" ? 3 : 4 : index, palette);
            var alpha = _scoreboardRevealRow == index ? _scoreboardRevealAlpha : 1;
            color = (uint)((color >> 24) * alpha) << 24 | (color & 0xFFFFFF);
            try
            {
                sink.Clip(new Vector4(x, 0, width, 480));
                sink.Text("Clairvaux", value, new Vector2(x + (centered ? width / 2 : 0), y), size, color, width, centered);
                y += 22 * sink.TextLines("Clairvaux", value, size, width);
            }
            finally { sink.Clip(null); }
        }
    }
}
