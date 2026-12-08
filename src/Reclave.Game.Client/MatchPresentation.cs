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

    public static void Render(ClientWorld world, IOverlaySink sink)
    {
        if (world.Registry.Channel(ClientRegistry.Scoreboard).Find("MATCH") is not { } board) { return; }
        var text = world.Service(static w => w.Files is { } files ? TextLocalization.Load(files) : new TextLocalization([]));
        var state = Int(board, "STATE");
        var top = 15f;
        foreach (var key in (string[])["TIMELEFT", "ROUNDTIMELEFT"])
        {
            if (board.GetValue(key) is null) { continue; }
            var left = Int(board, key);
            sink.Text(Font, string.Create(CultureInfo.InvariantCulture, $"{left / 60}:{left % 60:00}"), new Vector2(590, top), 20, 0xFFFFFFFF, 50, centered: false);
            top += 20;
        }

        // Ремейк (владелец, 2026-11-29): в DM под часами — свои фраги и лимит. У оригинала счёт был
        // только на табло (после матча или по кнопке scores, которая ни к чему не привязана).
        if (board.GetValue("MODE") == "DM" && state != 4 && board.GetValue("SELF") is { } place
            && board.Find("PLAYERS")?.Find(place) is { } self)
        {
            var line = text.Format("§LSCORE_SCORE") + " " + (self.GetValue("FRAGS") ?? "0")
                + (board.GetValue("SCORELIMIT") is { } limit ? "/" + limit : "");
            // На строке часов слева от них: под часами лежат слоты предметов HUD (зелья арены, 2026-11-30).
            var left = 590 - 12 - sink.TextWidth(Font, line, 20, 200);
            sink.Text(Font, line, new Vector2(left, 15), 20, 0xFFFFFFFF, 200, centered: false);
        }

        if (board.Find("TEAMS") is not null && state is 3 or 4)
        {
            sink.Text(Font, text.Format(board.GetValue("LINE0") ?? ""), new Vector2(320, 120), 48, 0xFFFFFFFF);
            sink.Text(Font, text.Format(board.GetValue("LINE1") ?? ""), new Vector2(320, 190), 20, 0xFFFFFFFF);
            return;
        }

        if (state != 4 || board.Find("PLAYERS") is not { } players) { return; }
        sink.Text(Font, text.Format("§LSCORE_" + (board.GetValue("MODE") ?? "DM")), new Vector2(320, 40), 48, 0xFFFFFFFF);
        sink.Text(Font, text.Format("§LSCORE_SCORE"), new Vector2(100, 110), 20, 0xFFFFFFFF, 100, centered: false);
        sink.Text(Font, text.Format("§LSCORE_NAME"), new Vector2(280, 110), 20, 0xFFFFFFFF, 300, centered: false);
        var y = 150f;
        foreach (var row in players.Children)
        {
            var color = row.Key == board.GetValue("SELF") ? 0xFFFFFF80u : 0xFFFFFFFFu;
            sink.Text(Font, row.GetValue("FRAGS") ?? "0", new Vector2(100, y), 20, color, 100, centered: false);
            sink.Text(Font, row.GetValue("NAME") ?? "", new Vector2(280, y), 20, color, 300, centered: false);
            y += 20;
        }
    }

    private static int Int(RegistryNode node, string key) => KeyFlags.Number(node.GetValue(key) ?? "0");
}
