using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class SurvivalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WavesUseTeamThenDistanceWaitForEveryEnemyAndAwardOnlyOnce(bool udp)
    {
        using var harness = Create(udp: udp);
        var game = Start(harness, "survival");
        PlacePlayers(harness, game);
        Assert.Equal<string>(["enemy_a+enemy_b", "enemy_c"], game.SurvivalWaves);
        harness.Frame();
        var a = Enemy(harness, "enemy_a"); var b = Enemy(harness, "enemy_b");
        Assert.Equal(-70, a.Core.Position.X); Assert.Equal(-35, b.Core.Position.X);
        Assert.Equal(AiPersonalityKind.Berserker, a.Brain.Personality); Assert.Equal(16000, a.Ai.Awareness);
        Assert.Equal(1, game.SurvivalWave); Assert.Equal(2, game.SurvivalSpawned);
        a.Die(-1, DamageType.None); harness.Frame();
        Assert.Equal(1, game.SurvivalDefeated); Assert.Equal(1, game.SurvivalWave);
        Assert.DoesNotContain(harness.World.Objects, o => o.TemplateName == "enemy_c");
        b.Die(-1, DamageType.None); harness.Frame();
        Assert.Equal(2, game.SurvivalWave); Assert.Equal(3, game.SurvivalSpawned);
        Enemy(harness, "enemy_c").Die(-1, DamageType.None); harness.Frame(); harness.Frame(22);
        Assert.Equal(10, game.CampaignPhase); Assert.Equal(1, game.LevelResult);
        Assert.Equal(3, game.SurvivalDefeated); Assert.Equal(125, game.Campaign!.Gold);
        Assert.True(game.Campaign.IsOpen("next"));
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.Registry.GetInt(0, "SURVIVALDEFEATED") == 3)));
        Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(0x128, 1))); harness.Frame(24);
        Assert.Equal(125, game.Campaign.Gold);
        Assert.True(game.AdvanceCampaign(0, 10)); harness.Frame(0); harness.Load();
        Enter(harness, game, "survival"); PlacePlayers(harness, game);
        Assert.Equal(0, game.SurvivalSpawned); Assert.Equal(0, game.SurvivalWave);
        for (var tick = 0; tick < 10 && game.CampaignPhase == 2; tick++)
        {
            harness.Frame();
            foreach (var enemy in harness.World.Objects.OfType<CharacterObject>().Where(c => c.PlayerNumber < 0 && !c.IsDead).ToList())
            { enemy.Die(-1, DamageType.None); }
            Assert.InRange(game.SurvivalWave, 0, 2);
        }
        Assert.Equal(3, game.CampaignPhase);
        harness.Frame(22); Assert.Equal(125, game.Campaign.Gold);
    }

    [Fact]
    public void WavesKeyOffTheLivingPartyCentroidInsteadOfTheFirstPlayer()
    {
        // ReviewV2 #139: players at (0,0,1) and (-140,0,1) put the centroid at (-70,0,1),
        // so the farthest team-1 start is -35, not -70 as it would be from the first player alone.
        using var harness = Create();
        var game = Start(harness, "survival");
        Assert.True(harness.World.Physics.Place(game.Records[0].Object, Matrix4x4.CreateTranslation(0, 0, 1)));
        Assert.True(harness.World.Physics.Place(game.Records[1].Object, Matrix4x4.CreateTranslation(-140, 0, 1)));
        harness.Frame();

        Assert.Equal(-35, Enemy(harness, "enemy_a").Core.Position.X);
        Assert.Equal(-70, Enemy(harness, "enemy_b").Core.Position.X);
    }

    [Fact]
    public void BlockedOrFailedSpawnsWaitWithoutEndingAndWorldSettingsOverrideHeroWaves()
    {
        using var harness = Create(worldWaves: "missing+enemy_b");
        harness.World.Classes.Register("missing", static () => new FailedSpawn());
        var game = Start(harness, "survival"); PlacePlayers(harness, game);
        Assert.Equal<string>(["missing+enemy_b"], game.SurvivalWaves);
        harness.Frame(3); Assert.Equal(2, game.CampaignPhase); Assert.Equal(0, game.SurvivalSpawned);
        harness.World.Classes.Register("missing", static () => new CharacterObject());
        // Все три точки заняты физическими препятствиями, CAMERA не является запасной точкой.
        List<int> blockers = [];
        foreach (var start in harness.World.Objects.Where(o => o.ClassName == "Info_Player_Start").ToList())
        {
            blockers.Add(harness.World.Create(TestWorld.Node("block", ("CLASSNAME", "Model"),
                ("PHYSPRIM0", "BOX,13,13,32,0,0,32,offset,character,character")), harness.World.WorldMatrix(start.Index)));
        }
        harness.Frame(3); Assert.Equal(0, game.SurvivalSpawned); Assert.Null(game.LevelResult);
        harness.World.Destroy(blockers[0]); harness.Frame();
        Assert.Equal(1, game.SurvivalSpawned); Assert.Equal(1, game.SurvivalWave);
        Assert.DoesNotContain(harness.World.Objects, o => o.TemplateName == "enemy_b");
        Enemy(harness, "missing").Die(-1, DamageType.None); harness.Frame();
        Assert.Equal(2, game.SurvivalSpawned); Assert.Equal(1, game.SurvivalDefeated);
        Enemy(harness, "enemy_b").Die(-1, DamageType.None); harness.Frame();
        Assert.Equal(1, game.LevelResult);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingWaveTemplateFailsWithDiagnosticAndNoRewardsInsteadOfHanging(bool udp)
    {
        using var harness = Create(udp: udp, worldWaves: "unknown_template");
        var log = new List<string>(); harness.World.Log = log.Add;
        var game = Start(harness, "survival"); harness.Frame();
        Assert.Equal(-1, game.LevelResult); Assert.Equal(3, game.CampaignPhase);
        Assert.Contains(log, line => line.Contains("unknown_template", StringComparison.Ordinal) && line.Contains("волна=1", StringComparison.Ordinal));
        harness.Frame(22); Assert.Equal(10, game.CampaignPhase); Assert.Equal(100, game.Campaign!.Gold);
        Assert.Equal(0, game.SurvivalSpawned); Assert.False(game.Campaign.IsCompleted("survival"));
        Assert.Contains("unknown_template", game.LevelResultReason, StringComparison.Ordinal);
        harness.Frame(4);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c =>
            c.World.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")?.Find("PAGE")?.GetValue("TEXT0") == game.LevelResultReason)),
            string.Join("; ", harness.Clients.Select(c => $"{c.State}: phase={c.World.Registry.GetInt(0, "CAMPAIGNPHASE")}, reason={c.World.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")?.Find("PAGE")?.GetValue("TEXT0")}")));
        Assert.False(game.Campaign.IsOpen("next"));
    }

    private sealed class FailedSpawn : ServerObject
    {
        protected override void OnCreate() => World.Destroy(Index);
    }

    [Fact]
    public void DestroyedEnemySlotDoesNotKeepWaveAliveAndRestartClearsPendingEnemies()
    {
        using var harness = Create(worldWaves: "enemy_a");
        var game = Start(harness, "survival"); PlacePlayers(harness, game); harness.Frame();
        var reference = harness.World.Reference(Enemy(harness, "enemy_a").Index);
        harness.World.Destroy(reference.Index);
        var unrelated = harness.World.Create(TestWorld.Node("other", ("CLASSNAME", "Character"), ("ORIGIN", "60,0,1")));
        Assert.Equal(reference.Index, unrelated); Assert.NotEqual(reference.Generation, harness.World[unrelated]!.Generation);
        harness.Frame(); Assert.Equal(1, game.LevelResult); Assert.Equal(1, game.SurvivalDefeated);
        harness.Frame(22); Assert.True(game.AdvanceCampaign(0, 10)); harness.Frame(0); harness.Load();
        Enter(harness, game, "survival"); PlacePlayers(harness, game); harness.Frame();
        Assert.Equal(1, game.SurvivalSpawned); Assert.Equal(0, game.SurvivalDefeated);
        harness.World.Send(game.Index, new ObjectMessage(0x128, 2)); harness.Frame(22);
        Assert.Equal(12, game.CampaignPhase); Assert.True(game.AdvanceCampaign(0, 12));
        harness.Frame(0); harness.Load(); Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.AdvanceCampaign(0, 9)); PlacePlayers(harness, game);
        Assert.Equal(0, game.SurvivalSpawned); Assert.Equal(0, game.SurvivalDefeated);
        harness.Frame(); Assert.Single(harness.World.Objects.OfType<CharacterObject>(), c => c.TemplateName == "enemy_a");
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void EitherPlayerDeathLosesSurvivalWithoutRewards(bool udp, int deadPlayer)
    {
        using var harness = Create(udp: udp); var game = Start(harness, "survival"); PlacePlayers(harness, game); harness.Frame();
        Player(harness, game, deadPlayer).Die(-1, DamageType.None); harness.Frame();
        Assert.False(Player(harness, game, 1 - deadPlayer).IsDead); Assert.Equal(3, game.CampaignPhase);
        harness.Frame(22);
        Assert.Equal(10, game.CampaignPhase); Assert.Equal(-1, game.LevelResult);
        Assert.Equal(100, game.Campaign!.Gold); Assert.False(game.Campaign.IsCompleted("survival"));
        Assert.False(game.Campaign.IsOpen("next"));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void FrenzyDeathRecordsBestGoldWithoutWinAwardsAndReplicatesKillCount(bool udp, int deadPlayer)
    {
        using var harness = Create(udp: udp); var game = Start(harness, "frenzy"); PlacePlayers(harness, game);
        Assert.Equal(100, game.State.CoinLimit);
        harness.World.Send(game.Index, new ObjectMessage(0x139, 500)); Assert.Equal(100, game.State.CoinLimit);
        var npc = harness.World.Create("enemy_a", Matrix4x4.CreateTranslation(-70, 0, 1));
        var enemy = Assert.IsType<CharacterObject>(harness.World[npc]);
        enemy.Die(-1, DamageType.None); enemy.Die(-1, DamageType.None); Assert.Equal(1, game.CampaignEnemyKills);
        Assert.Null(game.LevelResult); Assert.Equal(2, game.CampaignPhase);
        Assert.Equal(1, harness.World.Send(game.Records[0].Object, new ObjectMessage(GameMessages.AddCoins, 120)));
        Assert.Equal(100, Player(harness, game, 0).Coins); Assert.Equal(100, Player(harness, game, 0).State.HudCoins);
        Player(harness, game, deadPlayer).Die(-1, DamageType.None); harness.Frame();
        Assert.False(Player(harness, game, 1 - deadPlayer).IsDead); Assert.Equal(3, game.CampaignPhase);
        harness.Frame(22);
        Assert.Equal(-1, game.LevelResult); Assert.Equal(10, game.CampaignPhase);
        Assert.Equal((3, 100, 100), game.Campaign!.Result("frenzy")); Assert.Equal(200, game.Campaign.Gold);
        Assert.False(game.Campaign.IsOpen("next")); Assert.Equal(1, game.CampaignEnemyKills);
        harness.Frame(4);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.Registry.GetInt(0, "CAMPAIGNPHASE") == 10
            && c.World.Registry.GetInt(0, "CAMPAIGNENEMYKILLS") == 1)),
            string.Join("; ", harness.Clients.Select(c => $"{c.State}: phase={c.World.Registry.GetInt(0, "CAMPAIGNPHASE")}, kills={c.World.Registry.GetInt(0, "CAMPAIGNENEMYKILLS")}")));
        Assert.True(game.AdvanceCampaign(0, 10)); harness.Frame(0); harness.Load();
        Enter(harness, game, "frenzy"); PlacePlayers(harness, game);
        Assert.Equal(0, game.CampaignEnemyKills); Assert.Equal(0, Player(harness, game, 0).Coins);
        harness.World.Send(game.Records[0].Object, new ObjectMessage(GameMessages.AddCoins, 40));
        foreach (var record in game.Records.Values) { Player(harness, game, record.Client).Die(-1, DamageType.None); }
        harness.Frame(); harness.Frame(22);
        Assert.Equal(200, game.Campaign.Gold); Assert.Equal((3, 100, 100), game.Campaign.Result("frenzy"));
    }

    private static Harness Create(bool udp = false, string? worldWaves = null)
    {
        var nodes = RegistryText.Parse("""
            *Player_Paladin { *CLASSNAME Character }
            *enemy_a { *CLASSNAME Character }
            *enemy_b { *CLASSNAME Character }
            *enemy_c { *CLASSNAME Character }
            """).Children;
        foreach (var node in nodes.Where(n => n.Key.StartsWith("enemy_", StringComparison.Ordinal)))
        { node.SetValue("CLIENTFLAGS", ((uint)CharacterFlags.Immobile).ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        var templates = TemplateLibrary.FromNodes(nodes);
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"), templates, TemplateLibrary.FromNodes([]));
        files.AddWorld("Campaign", TestBsp.RoomWorld([("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")]));
        List<(string Key, string Value)[]> objects =
        [
            [("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")],
            [("CLASSNAME", "Info_Player_Start"), ("TEAM", "1"), ("ORIGIN", "-70,0,0")],
            [("CLASSNAME", "Info_Player_Start"), ("TEAM", "1"), ("ORIGIN", "-35,0,0")],
            [("CLASSNAME", "Info_Player_Start"), ("TEAM", "0"), ("ORIGIN", "70,0,0")],
            [("CLASSNAME", "Info_Intermission"), ("ORIGIN", "0,70,0")],
        ];
        if (worldWaves is not null) { objects.Add([("CLASSNAME", "Game_Settings"), ("SURVIVAL_ENEMIES", worldWaves)]); }
        files.AddWorld("Arena", TestBsp.RoomWorld([.. objects]));
        return new Harness(2, files: files, level: [], world: "Initial", udp: udp);
    }

    private static GameObject Start(Harness harness, string challenge)
    {
        harness.Load(); var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges {
                *survival { *TYPE Survival *CHARACTER paladin { *MAP Arena *SURVIVAL_ENEMIES enemy_a+enemy_b;enemy_c } *AWARD gold:25,challenge:next }
                *frenzy { *TYPE Mission *CHARACTER paladin { *MAP Arena } *NEVERFAIL 1 *ENEMYCOUNT 1 *FORCEMAXGOLD 100 *AWARD gold:999,challenge:next }
                *next { *TYPE Mission *CHARACTER paladin { *MAP Arena } }
            }
            *newgame_light { *CAMPAIGN Light { *survival "" *frenzy "" } *GOLD 100 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """));
        game.StartCampaign(definition, "Light", 1); harness.Frame(0); harness.Load();
        Enter(harness, game, challenge); return game;
    }

    private static void Enter(Harness harness, GameObject game, string challenge)
    {
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.SelectCampaignChallenge(0, challenge)); harness.Frame(0); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8));
        Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.AdvanceCampaign(0, 9));
    }

    private static CharacterObject Player(Harness harness, GameObject game, int client) =>
        Assert.IsType<CharacterObject>(harness.World[game.Records[client].Object]);

    private static CharacterObject Enemy(Harness harness, string template) =>
        Assert.Single(harness.World.Objects.OfType<CharacterObject>(), c => c.TemplateName == template && !c.IsDead);

    private static void PlacePlayers(Harness harness, GameObject game)
    {
        foreach (var record in game.Records.Values)
        { Assert.True(harness.World.Physics.Place(record.Object, Matrix4x4.CreateTranslation(0, record.Client * 40, 1))); }
    }
}
