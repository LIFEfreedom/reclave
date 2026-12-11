using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Remake, coop: the players' statistics page at the end of the scoreboard (decisions.md 50).</summary>
public sealed class CoopStatsTests
{
    [Fact]
    public void ScoreboardEndsWithEachPlayersDamageGoldAndDeathsAndReplayKeepsOnlyTheDeaths()
    {
        using var harness = CampaignServerTests.Create(); var game = CampaignServerTests.StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = Heroes(harness, game);
        game.State.CoinLimit = 100;
        harness.World.Send(actors[0].Index, new ObjectMessage(GameMessages.AddCoins, 30));
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 15));
        // The purse is full at 100: the third pickup puts only 55 of its 90 into it (15 + 55 for the guest).
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 90));
        var enemy = Assert.IsType<CharacterObject>(harness.World[harness.World.Create("Player_Paladin", Matrix4x4.CreateTranslation(200, 0, 0))]);
        harness.Frame(4);
        var enemyHealth = enemy.State.Health; var heroHealth = actors[1].State.Health;
        harness.World.Send(enemy.Index, new ObjectMessage(GameMessages.Damage, Sender: actors[0].Index, Data: new DamageInfo(7, DamageType.None)));
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.Damage, Sender: enemy.Index, Data: new DamageInfo(4, DamageType.None)));
        var dealt = enemyHealth - enemy.State.Health; var taken = heroHealth - actors[1].State.Health;
        Assert.True(dealt > 0); Assert.True(taken > 0);
        actors[1].Die(-1, DamageType.None); harness.Frame(); harness.Frame(22);
        Assert.Equal(10, game.CampaignPhase);

        var rows = Rows(harness);
        Assert.Equal(["0", "1"], rows.Select(r => r.GetValue("CLIENT")));
        Assert.Equal(["0", dealt.ToString(), "30", "0"], Numbers(rows[0]));
        Assert.Equal([taken.ToString(), "0", "70", "1"], Numbers(rows[1]));

        // «Заново»: the same mission again — damage and gold start over, deaths carry on.
        var sequence = harness.World.PlayerOf(0)!.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")!.GetValue("SEQUENCE");
        Assert.Equal(1, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: $"gui_prev 10 {sequence} 1")));
        Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.AdvanceCampaign(0, 9)); harness.Frame(4);
        actors = Heroes(harness, game);
        actors[0].Die(-1, DamageType.None); harness.Frame(); harness.Frame(22);
        rows = Rows(harness);
        Assert.Equal(["0", "0", "0", "1"], Numbers(rows[0]));
        Assert.Equal(["0", "0", "0", "1"], Numbers(rows[1]));

        // Back on the map: the next chosen mission counts deaths from zero.
        Assert.True(game.AdvanceCampaign(0, 10)); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(5, game.CampaignPhase);
        Assert.True(game.SelectCampaignChallenge(0, "l_m1"));
        Assert.Empty(game.CoopStatistics);
    }

    // ReviewV10 H-5: a client's number is given again, and the new guest went on with the row of the one who left.
    [Fact]
    public void ANewGuestDoesNotContinueTheStatisticsOfTheOneWhoLeft()
    {
        using var harness = CampaignServerTests.Create(); var game = CampaignServerTests.StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        game.State.CoinLimit = 100;
        harness.World.Send(Heroes(harness, game)[1].Index, new ObjectMessage(GameMessages.AddCoins, 30));
        harness.Clients[1].Disconnect("bye"); harness.Frame(4);
        Assert.Single(game.Records);
        harness.Clients.RemoveAt(1);
        harness.Connect("Newcomer"); harness.Load(); harness.Frame(4);
        Assert.Equal([0, 1], game.Records.Keys.Order());
        harness.World.Send(Heroes(harness, game)[1].Index, new ObjectMessage(GameMessages.AddCoins, 5));
        Heroes(harness, game)[0].Die(-1, DamageType.None); harness.Frame(); harness.Frame(22);
        Assert.Equal(10, game.CampaignPhase);

        var rows = Rows(harness);
        Assert.Equal(["0", "-1", "1"], rows.Select(r => r.GetValue("CLIENT")));
        Assert.Equal(["0", "30", "5"], rows.Select(r => r.GetValue("COINS")));
    }

    [Fact]
    public void SinglePlayerScoreboardHasNoStatisticsPage()
    {
        using var harness = CampaignServerTests.Create(clients: 1); var game = CampaignServerTests.StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        Heroes(harness, game)[0].Die(-1, DamageType.None); harness.Frame(); harness.Frame(22);
        Assert.Equal(10, game.CampaignPhase);
        var board = harness.World.PlayerOf(0)!.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")!;
        Assert.DoesNotContain(board.FindAll("PAGE"), p => p.GetValue("TYPE") == "4");
    }

    [Fact]
    public void PagesBeforeTheStatisticsHaveOnlyContinueAndTheStatisticsHaveTheOriginalButtons()
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "scoreboard"); registry.Set(0, "CAMPAIGNPHASE", 10); registry.Set(0, "CAMPAIGNHOST", 0);
        registry.Channel(ClientRegistry.Scoreboard).Add(RegistryText.Parse("""
            *SCOREBOARD { *SEQUENCE 1 *SCOREBOARDMODE 0
                *PAGE { *TYPE 0 *TITLE defeat *TEXT0 died }
                *PAGE { *TYPE 4 *TITLE stats *PLAYERS {
                    *PLAYER 0 { *CLIENT 0 *NAME Host *DAMAGETAKEN 12 *DAMAGEDEALT 340 *COINS 55 *DEATHS 2 }
                    *PLAYER 1 { *CLIENT 1 *NAME Guest *DAMAGETAKEN 80 *DAMAGEDEALT 95 *COINS 15 *DEATHS 0 }
                    *PLAYER 2 { *CLIENT 2 *NAME "" *DAMAGETAKEN 1 *DAMAGEDEALT 1 *COINS 1 *DEATHS 1 } } }
            }
            """).Find("SCOREBOARD")!);
        registry.Touch(ClientRegistry.Scoreboard);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW scoreboard { *CLASSNAME P3ScoreBoard }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        Assert.True(view.HasCoopStats); Assert.False(view.ScoreboardFinalPage);

        var sink = Reveal(view, registry);
        Assert.Contains("MENU_CONTINUE", sink.Texts);
        Assert.DoesNotContain(sink.Texts, t => t.Contains("SCOREREPLAY", StringComparison.Ordinal));
        Assert.DoesNotContain(sink.Texts, t => t.Contains("ENDMISSION", StringComparison.Ordinal));
        // Escape/«Заново» does nothing before the statistics; Enter goes on to them.
        Assert.Null(view.ReplayCommand()); Assert.False(view.ScoreboardBusy);
        Assert.Null(view.ConfirmCommand()); Assert.Equal(1, view.ScoreboardPage); Assert.False(view.ScoreboardBusy);

        sink = Reveal(view, registry);
        Assert.True(view.ScoreboardFinalPage);
        Assert.Contains(sink.Texts, t => t.Contains("SCOREREPLAY", StringComparison.Ordinal));
        Assert.Contains(sink.Texts, t => t.Contains("ENDMISSION", StringComparison.Ordinal));
        Assert.DoesNotContain("MENU_CONTINUE", sink.Texts);
        foreach (var value in new[] { "Host", "Guest", "12", "340", "55", "2", "80", "95", "15", "0" }) { Assert.Contains(value, sink.Texts); }
        // A nameless player is named by the client from its row, in the edition's language.
        Assert.Contains("Игрок 3", sink.Texts);
        // The own row (client 0) is yellow, the other white.
        Assert.Equal(0xFFFFFF80u, sink.Labels.Last(l => l.Value == "Host").Color);
        Assert.Equal(0xFFFFFFFFu, sink.Labels.Last(l => l.Value == "Guest").Color);
        Assert.Null(view.ConfirmCommand()); Assert.True(view.ScoreboardBusy);
        Assert.Equal("gui_next 10 1 1", view.Update(0.41, registry));
    }

    private static CharacterObject[] Heroes(Harness harness, GameObject game) =>
        [.. game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object]))];

    private static RegistryNode[] Rows(Harness harness)
    {
        var board = harness.World.PlayerOf(0)!.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")!;
        var page = board.FindAll("PAGE").Last();
        Assert.Equal("4", page.GetValue("TYPE"));
        Assert.Equal("§LREMAKE_COOPSTATS", page.GetValue("TITLE"));
        return [.. page.Find("PLAYERS")!.FindAll("PLAYER")];
    }

    private static string[] Numbers(RegistryNode row) =>
        [row.GetValue("DAMAGETAKEN")!, row.GetValue("DAMAGEDEALT")!, row.GetValue("COINS")!, row.GetValue("DEATHS")!];

    private static Overlay Reveal(CampaignWindow view, ClientRegistry registry)
    {
        var sink = new Overlay();
        view.Render(registry, sink, 0);
        for (var i = 0; i < 200; i++) { view.Render(registry, sink, 2); }
        return sink;
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<string> Texts { get; } = [];
        public List<(string Value, uint Color)> Labels { get; } = [];
        public void Clip(Vector4? rectangle) { }
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) { }
        public void AdditiveImage(string name, Vector4 rectangle, uint color, Vector4? source = null) { }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Model(string name, Vector4 rectangle, float time, string animation, int sequence, float animationTime, string itemType = "") { }
        public int TextLines(string font, string text, float size, float width = 600) => text.Split('\n').Length;
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true)
        { Texts.Add(text); Labels.Add((text, color)); }
    }
}
