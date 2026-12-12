using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

/// <summary>
/// The HUD of the network modes, by the node MATCH the game object writes to the client's channel
/// <see cref="ClientRegistry.Scoreboard"/> (multiplayer.md §Урон, чат, зрители, табло): the time
/// left of the match and of the round at the top right (P3DM slot 98, 10053CF0), the round's
/// verdict of TeamDM between the rounds (10055660) and the scoreboard of DM after the match
/// (10053FA0) — where and how big the original's lines were, in 640 × 480. The original showed
/// the scoreboard also while the button <c>scores</c> was held; no bind has that button.
/// </summary>
public static class MatchPresentation
{
    private const string Font = "Clairvaux";
    private static readonly System.Collections.Immutable.ImmutableArray<string> Clocks = ["TIMELEFT", "ROUNDTIMELEFT"];

    // ReviewV9 C9-6: the clocks, the own score and the translated lines were made anew every frame;
    // a line is made again only when what it shows changes.
    private sealed class MatchText
    {
        private const int Limit = 64;
        private readonly Dictionary<string, string> _labels = new(StringComparer.Ordinal);
        private readonly (int Left, string Text)[] _clocks = [(-1, ""), (-1, "")];
        private (string? Frags, string? Limit, string Text)? _score;
        private (string? Mode, string Text)? _title;

        public string Label(TextLocalization text, string label)
        {
            if (_labels.TryGetValue(label, out var formatted)) { return formatted; }
            if (_labels.Count >= Limit) { _labels.Clear(); }
            return _labels[label] = text.Format(label);
        }

        public string Clock(int index, int left)
        {
            if (_clocks[index].Left == left) { return _clocks[index].Text; }
            var line = string.Create(CultureInfo.InvariantCulture, $"{left / 60}:{left % 60:00}");
            _clocks[index] = (left, line);
            return line;
        }

        public string Score(TextLocalization text, string? frags, string? limit)
        {
            if (_score is { } last && last.Frags == frags && last.Limit == limit) { return last.Text; }
            var line = Label(text, "§LSCORE_SCORE") + " " + (frags ?? "0") + (limit is not null ? "/" + limit : "");
            _score = (frags, limit, line);
            return line;
        }

        public string Title(TextLocalization text, string? mode)
        {
            if (_title is { } last && last.Mode == mode) { return last.Text; }
            var line = text.Format("§LSCORE_" + (mode ?? "DM"));
            _title = (mode, line);
            return line;
        }
    }

    public static void Render(ClientWorld world, IOverlaySink sink)
    {
        if (world.Registry.Channel(ClientRegistry.Scoreboard).Find("MATCH") is not { } board) { return; }
        var text = world.Service(static w => w.Files is { } files ? TextLocalization.Load(files) : new TextLocalization([]));
        var lines = world.Service(static _ => new MatchText());
        var state = Int(board, "STATE");
        var top = 15f;
        for (var i = 0; i < Clocks.Length; i++)
        {
            if (board.GetValue(Clocks[i]) is null) { continue; }
            sink.Text(Font, lines.Clock(i, Int(board, Clocks[i])), new Vector2(590, top), 20, 0xFFFFFFFF, 50, centered: false);
            top += 20;
        }

        // Ремейк (владелец, 2026-11-29): в DM под часами — свои фраги и лимит. У оригинала счёт был
        // только на табло (после матча или по кнопке scores, которая ни к чему не привязана).
        if (board.GetValue("MODE") == "DM" && state != 4 && board.GetValue("SELF") is { } place
            && board.Find("PLAYERS")?.Find(place) is { } self)
        {
            var line = lines.Score(text, self.GetValue("FRAGS"), board.GetValue("SCORELIMIT"));
            // На строке часов слева от них: под часами лежат слоты предметов HUD (зелья арены, 2026-11-30).
            var left = 590 - 12 - sink.TextWidth(Font, line, 20, 200);
            sink.Text(Font, line, new Vector2(left, 15), 20, 0xFFFFFFFF, 200, centered: false);
        }

        if (board.Find("TEAMS") is not null && state is 3 or 4)
        {
            sink.Text(Font, lines.Label(text, board.GetValue("LINE0") ?? ""), new Vector2(320, 120), 48, 0xFFFFFFFF);
            sink.Text(Font, lines.Label(text, board.GetValue("LINE1") ?? ""), new Vector2(320, 190), 20, 0xFFFFFFFF);
            return;
        }

        if (state != 4 || board.Find("PLAYERS") is not { } players) { return; }
        sink.Text(Font, lines.Title(text, board.GetValue("MODE")), new Vector2(320, 40), 48, 0xFFFFFFFF);
        sink.Text(Font, lines.Label(text, "§LSCORE_SCORE"), new Vector2(100, 110), 20, 0xFFFFFFFF, 100, centered: false);
        sink.Text(Font, lines.Label(text, "§LSCORE_NAME"), new Vector2(280, 110), 20, 0xFFFFFFFF, 300, centered: false);
        var y = 150f;
        var own = board.GetValue("SELF");
        foreach (var row in players.Children)
        {
            var color = row.Key == own ? 0xFFFFFF80u : 0xFFFFFFFFu;
            sink.Text(Font, row.GetValue("FRAGS") ?? "0", new Vector2(100, y), 20, color, 100, centered: false);
            sink.Text(Font, row.GetValue("NAME") ?? "", new Vector2(280, y), 20, color, 300, centered: false);
            y += 20;
        }
    }

    private static int Int(RegistryNode node, string key) => KeyFlags.Number(node.GetValue(key) ?? "0");
}
