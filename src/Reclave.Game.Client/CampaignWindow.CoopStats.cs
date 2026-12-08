using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

public sealed partial class CampaignWindow
{
    private int _client = -1;

    // Columns of the statistics table in 640 × 480: x, width; the name left, the numbers centred.
    private static readonly ImmutableArray<(string Key, string Label, float X, float Width)> CoopStatsColumns =
    [
        ("NAME", "§LSCORE_NAME", 40, 190),
        ("DAMAGETAKEN", "§LREMAKE_DAMAGETAKEN", 230, 110),
        ("DAMAGEDEALT", "§LREMAKE_DAMAGEDEALT", 340, 110),
        ("COINS", "§LREMAKE_GOLDCOLLECTED", 450, 90),
        ("DEATHS", "§LSCORE_DEATHS", 540, 70),
    ];

    /// <summary>
    /// Remake, coop (decisions.md 50): the scoreboard's last page, a row per player of the mission —
    /// the title, the column names and the rows appear one after another like the original's lines.
    /// The own row is yellow, as in the remake's DM table.
    /// </summary>
    private void RenderCoopStats(IOverlaySink sink, RegistryNode page, float time)
    {
        sink.Text("Clairvaux", text.Format(page.GetValue("TITLE") ?? ""), new Vector2(320, 100), 22,
            Reveal(GuiWindow.BindingTextColor(time, 0, 1), 0), 600);
        var y = 160f;
        var headerLines = 1;
        foreach (var column in CoopStatsColumns)
        { headerLines = Math.Max(headerLines, sink.TextLines("Clairvaux", text.Format(column.Label), 15, column.Width - 6)); }
        if (_scoreboardRevealRow >= 1)
        {
            var color = Reveal(GuiWindow.BindingTextColor(time, 1, 2), 1);
            foreach (var column in CoopStatsColumns)
            { Cell(column, text.Format(column.Label), y, 15, color); }
        }
        y += 20 * headerLines + 12;
        var rows = page.Find("PLAYERS")?.FindAll("PLAYER").ToArray() ?? [];
        for (var i = 0; i < rows.Length; i++)
        {
            if (_scoreboardRevealRow < 2 + i) { break; }
            var own = rows[i].GetValue("CLIENT") == _client.ToString(CultureInfo.InvariantCulture);
            var color = Reveal(own ? 0xFFFFFF80u : 0xFFFFFFFFu, 2 + i);
            foreach (var column in CoopStatsColumns) { Cell(column, CoopStatsValue(rows[i], column.Key, i), y, 18, color); }
            y += 26;
        }

        uint Reveal(uint color, int index)
        {
            var alpha = _scoreboardRevealRow == index ? _scoreboardRevealAlpha : 1;
            return (uint)((color >> 24) * alpha) << 24 | (color & 0xFFFFFF);
        }

        // Имя игрока выводится как есть; безымянный (пустое NAME) — «Игрок N» по строке таблицы на языке издания.
        string CoopStatsValue(RegistryNode row, string key, int index)
        {
            var value = row.GetValue(key) ?? "";
            return key != "NAME" || value.Length > 0 ? value
                : text.Format("§LREMAKE_PLAYERN", (index + 1).ToString(CultureInfo.InvariantCulture));
        }

        void Cell((string Key, string Label, float X, float Width) column, string value, float top, float size, uint color)
        {
            var left = column.Key == "NAME";
            try
            {
                sink.Clip(new Vector4(column.X, 0, column.Width, 480));
                sink.Text("Clairvaux", value, new Vector2(left ? column.X : column.X + column.Width / 2, top), size, color,
                    column.Width - 6, centered: !left);
            }
            finally { sink.Clip(null); }
        }
    }
}
