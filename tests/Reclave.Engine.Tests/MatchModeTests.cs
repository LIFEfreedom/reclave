using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The network modes DM, TeamDM and CTF (archive #27; analysis/gameplay/multiplayer.md): the choice
/// of the game object by Sv*.xrg, the match and its rounds, respawns and spectators, win conditions,
/// starts, gold, the damage filter and the scoreboard the clients get — on synthetic worlds with two
/// to four clients.
/// </summary>
public sealed class MatchModeTests
{
    // Sv.xrg as shipped, the keys that matter (multiplayer.md §Данные мультиплеера).
    private const string Sv = """
        *cheats 1
        *spawnmask -1
        *selffire 1
        *enterwindow selectclass
        *enterspectator 1
        *enterintermission 1
        *rcon_password "asdf"
        *roundcountdown 0
        *templates { *include Templates.xrg }
        """;

    private static readonly Dictionary<string, string> Own = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DM"] = "*gameclass EnclaveDM\n*gamename \"Deathmatch\"\n*defaultrespawntime 10",
        ["TeamDM"] = "*gameclass P3TeamDM\n*fixedteams 1\n*numfixedteams 2\n*friendlyfire 1\n*infoteamspawn 0",
    };

    private static TemplateLibrary Templates() => TemplateLibrary.FromNodes(RegistryText.Parse("""
        *Player_Paladin { *CLASSNAME Character *RPGOBJECT char }
        *EnclaveDM { *classname P3DM *script_test "void OnHurt() {}" }
        """).Children);

    private static readonly (string Key, string Value)[][] Starts =
    [
        [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "-60,-60,0"), ("TEAM", "0")],
        [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "-60,60,0"), ("TEAM", "0")],
        [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "60,-60,0"), ("TEAM", "1")],
        [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "60,60,0"), ("TEAM", "1")],
        [("CLASSNAME", "Info_Intermission"), ("ORIGIN", "0,0,150")],
    ];

    private static GameMode Mode(string game, params (string Key, string Value)[] keys) =>
        GameModes.Make(Templates(), game, RegistryText.Parse(Sv), RegistryText.Parse(Own[game]),
            [.. keys.Select(k => new KeyValuePair<string, string>(k.Key, k.Value))]);

    // A room with the starts, the mode's game object and the clients (name, TEAM) in the game.
    private static (Harness Harness, GameObject Game) Start(GameMode mode, (string Name, string Team)[] players, params (string Key, string Value)[][] extra)
    {
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "modes-no-install"), Templates());
        files.AddWorld("Arena", TestBsp.RoomWorld([[("CLASSNAME", "WorldSpawn")], .. Starts, .. extra]));
        var harness = new Harness(0, files: files, level: [], world: "Initial", serverOptions: mode.Options());
        harness.World.ChangeWorld("Arena");
        foreach (var (name, team) in players)
        {
            harness.Connect(name, new ClientSessionOptions { Variables = [new("NAME", name), new("TEAM", team)], Build = "tests" });
        }

        harness.Load();
        harness.Frame(2);
        return (harness, Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]));
    }

    private static CharacterObject Character(Harness harness, GameObject game, int client) =>
        Assert.IsType<CharacterObject>(harness.World[game.Records[client].Object]);

    private static MatchRules Rules(GameObject game) => Assert.IsAssignableFrom<MatchRules>(game.Match);

    private static void Kill(Harness harness, GameObject game, int victim, int killer) =>
        Character(harness, game, victim).Die(killer < 0 ? -1 : game.Records[killer].Object, DamageType.None);

    private static void AskRespawn(Harness harness, GameObject game, int client)
    {
        var body = Character(harness, game, client);
        harness.World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.RespawnRequest, body.PlayerNumber, 0, body.Index));
    }

    private static RegistryNode Board(Harness harness, int client) =>
        Assert.IsType<RegistryNode>(harness.Clients[client].World.Registry.Channel(ClientRegistry.Scoreboard).Find("MATCH"));

    [Fact]
    public void TheServerRegistryNamesTheGameObjectAndTheRemakeFillsTheMissingKeys()
    {
        var dm = Mode("DM");
        Assert.Equal("P3DM", dm.GameClass);
        var dmKeys = dm.Keys.Children.ToDictionary(k => k.Key.ToUpperInvariant(), k => k.Value);
        Assert.Contains("SCRIPT_TEST", dmKeys.Keys);
        Assert.Equal("0", dmKeys["NORESPAWN"]);
        Assert.Equal("20", dmKeys["SCORELIMIT"]);
        Assert.Equal("1800", dmKeys["TIMELIMIT"]);
        // DM: no round timer (owner, 2026-11-29) - the match ends first; TeamDM keeps 3000 below.
        Assert.Equal("0", dmKeys["ROUNDTIMELIMIT"]);
        Assert.Equal("0", dmKeys["ROUNDCOUNTDOWN"]);
        Assert.DoesNotContain("CHEATS", dmKeys.Keys);
        Assert.DoesNotContain("RCON_PASSWORD", dmKeys.Keys);
        Assert.DoesNotContain("TEMPLATES", dmKeys.Keys);

        var team = Mode("TeamDM", ("TIMELIMIT", "600"));
        Assert.Equal("P3TeamDM", team.GameClass);
        Assert.Equal(["TEAM_LIGHT_WINCONDITION0", "TEAM_DARK_WINCONDITION0"],
            team.Keys.Children.Where(k => k.Key.Contains("WINCONDITION", StringComparison.Ordinal)).Select(k => k.Key));
        Assert.DoesNotContain(team.Keys.Children, k => k.Key == "NORESPAWN");
        Assert.Equal("3000", team.Keys.Children.Last(k => k.Key.Equals("ROUNDTIMELIMIT", StringComparison.OrdinalIgnoreCase)).Value);
        // A key given last wins: the files' order, the defaults, then the host's keys.
        Assert.Equal("600", team.Keys.Children.Last(k => k.Key.Equals("TIMELIMIT", StringComparison.OrdinalIgnoreCase)).Value);

        Assert.Throws<InvalidDataException>(() => GameModes.Make(Templates(), "DM", RegistryText.Parse(Sv), RegistryText.Parse("*gameclass GameTest")));
    }

    [Fact]
    public void AnArenaAfterAHardCampaignStartsWithNothingOfIt()
    {
        // ReviewV10 C-1: the menu starts the arena on the server the campaign ran on. The client took
        // the campaign's GAMESTATE, phase and window for the arena's and drew no world, and the level's
        // objects were chosen by the mask of a hard campaign.
        using var harness = CampaignServerTests.Create();
        CampaignServerTests.StartMission(harness, 2);
        harness.Frame(4);
        Assert.Equal(4, harness.World.SpawnMask);
        Assert.All(harness.Clients, client => Assert.NotNull(client.World.Registry.Channel(2).Find("GAMESTATE")));

        var mode = Mode("DM");
        harness.World.UseGame(mode.GameClass, mode.Keys);
        harness.World.RequestWorldChange("Arena", [.. Starts
            .Prepend([("CLASSNAME", "WorldSpawn")])
            .Select(keys => TestWorld.Node("OBJECT", keys))]);
        harness.Frame(0); harness.Load(); harness.Frame(4);

        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        Assert.NotNull(game.Match);
        Assert.Equal(1, harness.World.SpawnMask);
        Assert.All(harness.Clients, client =>
        {
            var registry = client.World.Registry;
            Assert.Null(registry.Channel(2).Find("GAMESTATE"));
            Assert.Null(registry.Get(0, "CAMPAIGNPHASE"));
            Assert.Null(registry.Get(0, "CAMPAIGNMENU"));
            Assert.NotNull(registry.Channel(ClientRegistry.Scoreboard).Find("MATCH"));
        });
    }

    [Fact]
    public void ADeathmatchPlayerAppearsAtTheStartFarthestFromTheOthers()
    {
        // Four starts in the corners of a 120 × 120 square: whoever comes second takes the far corner.
        var (harness, game) = Start(Mode("DM"), [("Ann", "Light"), ("Bob", "Light")]);
        using var _ = harness;
        var ann = harness.World.WorldMatrix(game.Records[0].Object).Translation;
        var bob = harness.World.WorldMatrix(game.Records[1].Object).Translation;
        Assert.InRange(Vector2.Distance(new Vector2(ann.X, ann.Y), new Vector2(bob.X, bob.Y)), 165, 175);
    }

    // ReviewV12 C12-1.
    [Fact]
    public void TheHostsDebugKeysDoNotWorkInAMatch()
    {
        var (harness, game) = Start(Mode("DM"), [("Ann", "Light")]);
        using var _ = harness;
        Assert.False(Reclave.Desktop.DesktopOptions.Parse(["--world", "Arena", "--mode", "DM"]).DebugKeysWork(game));
    }

    [Fact]
    public void TheDuelGetsAStartOnEachBridgeInsteadOfTheIsland()
    {
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "modes-no-install"), Templates());
        files.AddWorld("Eam4", TestBsp.RoomWorld([[("CLASSNAME", "WorldSpawn")],
            [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "0,0,16"), ("ANGLES", "0,0,180")]]));
        files.AddWorld("Arena", TestBsp.RoomWorld([[("CLASSNAME", "WorldSpawn")],
            [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "0,0,16"), ("ANGLES", "0,0,180")]]));
        using var harness = new Harness(0, files: files, level: [], world: "Initial", serverOptions: Mode("DM").Options());
        Vector3[] StartsOf(string world)
        {
            harness.World.ChangeWorld(world);
            return [.. harness.World.Objects.Where(o => !o.IsDestroyed && o.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase))
                .Select(o => harness.World.WorldMatrix(o.Index).Translation).OrderBy(p => p.X)];
        }

        Assert.Equal([new Vector3(-680, 0, 8), new Vector3(680, 0, 8)], StartsOf("Eam4"));
        // Only Eam4: the same start elsewhere stays.
        Assert.Equal([new Vector3(0, 0, 16)], StartsOf("Arena"));
    }

    [Fact]
    public void DeathmatchCountsFragsRespawnsAndSendsTheScoreboard()
    {
        var (harness, game) = Start(Mode("DM"), [("Ann", "Light"), ("Bob", "Light"), ("Cid", "Light")]);
        using var _ = harness;
        var rules = Assert.IsType<DeathmatchRules>(game.Match);
        Assert.Equal(MatchState.Playing, rules.State);
        Assert.Equal("P3DM", game.ClassName);
        for (var client = 0; client < 3; client++)
        {
            var body = Character(harness, game, client);
            Assert.False(body.IsSpectator);
            // Two players of one template could not hurt each other in the original; the remake's -4.
            Assert.Equal(-4, body.Team);
        }

        Kill(harness, game, 1, 0);
        Kill(harness, game, 2, 2);
        Assert.Equal((1, 0), (game.Records[0].Frags, game.Records[0].Deaths));
        Assert.Equal((0, 1), (game.Records[1].Frags, game.Records[1].Deaths));
        Assert.Equal((-1, 1), (game.Records[2].Frags, game.Records[2].Deaths));

        // NORESPAWN 0 (the remake's default for DM): the dead appear again as players.
        var dead = game.Records[1].Object;
        AskRespawn(harness, game, 1);
        harness.Frame();
        Assert.NotEqual(dead, game.Records[1].Object);
        Assert.False(Character(harness, game, 1).IsDead);
        Assert.False(Character(harness, game, 1).IsSpectator);

        harness.Frame(8);
        var board = Board(harness, 1);
        Assert.Equal("DM", board.GetValue("MODE"));
        Assert.Equal("2", board.GetValue("STATE"));
        Assert.Equal("1", board.GetValue("SELF"));
        var rows = Assert.IsType<RegistryNode>(board.Find("PLAYERS")).Children;
        Assert.Equal(["Ann", "Bob", "Cid"], rows.Select(r => r.GetValue("NAME")));
        Assert.Equal(["1", "0", "-1"], rows.Select(r => r.GetValue("FRAGS")));
        Assert.InRange(int.Parse(board.GetValue("TIMELEFT")!, System.Globalization.CultureInfo.InvariantCulture), 1798, 1800);
        // One timer in DM: no round limit, so the HUD gets no round time.
        Assert.Null(board.GetValue("ROUNDTIMELEFT"));
    }

    [Fact]
    public void FragLimitEndsTheMatchAndTheIntermissionLastsTheRestartDelay()
    {
        var (harness, game) = Start(Mode("DM", ("SCORELIMIT", "2"), ("RESTARTDELAY", "1")), [("Ann", "Light"), ("Bob", "Light")]);
        using var _ = harness;
        var rules = Rules(game);
        Kill(harness, game, 1, 0);
        AskRespawn(harness, game, 1);
        harness.Frame();
        Kill(harness, game, 1, 0);
        harness.Frame();
        Assert.Equal(MatchState.Intermission, rules.State);
        Assert.Equal(game.Records[0].Place, rules.Winner);
        harness.Frame();
        Assert.All(game.Records.Values, r => Assert.Equal("SpectatorIntermission", harness.World[r.Object]!.ClassName));
        harness.Frame(8);
        Assert.Equal("4", Board(harness, 1).GetValue("STATE"));

        // Р15: the restart comes RESTARTDELAY after the intermission began, not at TIMELIMIT.
        harness.Frame(16);
        Assert.Equal(MatchState.Playing, rules.State);
        Assert.All(game.Records.Values, r => Assert.Equal(0, r.Frags));
        Assert.All(game.Records.Values, r => Assert.False(Character(harness, game, r.Client).IsSpectator));
    }

    [Fact]
    public void TimeLimitEndsTheMatch()
    {
        var (harness, game) = Start(Mode("DM", ("TIMELIMIT", "2"), ("RESTARTDELAY", "100")), [("Ann", "Light"), ("Bob", "Light")]);
        using var _ = harness;
        var rules = Rules(game);
        harness.Frame(30);
        Assert.Equal(MatchState.Playing, rules.State);
        harness.Frame(12);
        Assert.Equal(MatchState.Intermission, rules.State);
        Assert.Equal(-1, rules.Winner);
    }

    [Fact]
    public void CountdownFreezesThePlayersAndEndsWithoutARoundLimit()
    {
        // Р15: the original counts the countdown only with ROUNDTIMELIMIT, and froze the players for good.
        var (harness, game) = Start(Mode("DM", ("ROUNDCOUNTDOWN", "2"), ("ROUNDTIMELIMIT", "0")), [("Ann", "Light"), ("Bob", "Light")]);
        using var _ = harness;
        var rules = Rules(game);
        Assert.Equal(MatchState.Countdown, rules.State);
        Assert.All(game.Records.Values, r => Assert.NotEqual((ObjectFlags)0, Character(harness, game, r.Client).Core.Flags & CharacterFlags.Immobile));
        harness.Frame(45);
        Assert.Equal(MatchState.Playing, rules.State);
        Assert.All(game.Records.Values, r => Assert.Equal((ObjectFlags)0, Character(harness, game, r.Client).Core.Flags & CharacterFlags.Immobile));
    }

    [Fact]
    public void TeamDeathmatchLeavesTheDeadSpectatingAndWipeoutWinsTheRound()
    {
        var (harness, game) = Start(Mode("TeamDM", ("TEAM_LIGHT_KILLGOLD", "300"), ("TEAM_LIGHT_ROUNDGOLD", "100"),
                ("TEAM_LIGHT_ROUNDWINGOLD", "1000"), ("TEAM_DARK_STARTGOLD", "800")),
            [("Ann", "Light"), ("Bob", "dark"), ("Cid", "dark"), ("Dee", "Light")]);
        using var _ = harness;
        var rules = Assert.IsType<TeamDeathmatchRules>(game.Match);
        Assert.Equal(["Light", "Dark"], rules.Teams.Select(t => t.Name));
        Assert.Equal([0, 1, 1, 0], game.Records.Values.OrderBy(r => r.Client).Select(r => r.TeamIndex));
        Assert.Equal("Dark", game.Records[1].Team);
        Assert.Equal([5100, 800, 800, 5100], game.Records.Values.OrderBy(r => r.Client).Select(r => r.Gold));
        harness.Frame(8);
        Assert.Equal("5100", harness.Clients[0].World.Registry.Get(ClientRegistry.Main, "GOLD"));
        Assert.Equal("1", harness.Clients[1].World.Registry.Get(ClientRegistry.Main, "TEAM"));
        Assert.Equal("ICON_Dark", harness.Clients[1].World.Registry.Get(ClientRegistry.Main, "TEAMICON"));

        // NORESPAWN 1 (the class default the remake keeps for TeamDM): dead until the round ends.
        Kill(harness, game, 1, 0);
        var place = harness.World.WorldMatrix(game.Records[1].Object).Translation;
        Assert.Equal(MatchFlags.Eliminated, game.Records[1].Flags & MatchFlags.Eliminated);
        Assert.Equal(5400, game.Records[0].Gold);
        AskRespawn(harness, game, 1);
        harness.Frame();
        var spectator = harness.World[game.Records[1].Object]!;
        Assert.Equal("Spectator", spectator.ClassName);
        var distance = Vector3.Distance(place, harness.World.WorldMatrix(spectator.Index).Translation);
        Assert.True(distance < 1, $"The spectator is {distance} from the death place {place}.");
        Assert.Equal(MatchState.Playing, rules.State);

        Kill(harness, game, 2, 3);
        harness.Frame();
        Assert.Equal(MatchState.RoundOver, rules.State);
        Assert.Equal(1, rules.Teams[0].Wins);
        Assert.Equal(["§LGAME_ROUNDEND_VICTORY", "§LGAME_ROUNDEND_WIPEOUT0"], rules.Teams[0].Lines);
        Assert.Equal(["§LGAME_ROUNDEND_DEFEAT", "§LGAME_ROUNDEND_WIPEOUT1"], rules.Teams[1].Lines);
        Assert.Equal(5400 + 1000, game.Records[0].Gold);
        Assert.Equal(5100 + 300 + 1000, game.Records[3].Gold);
        harness.Frame(8);
        Assert.Equal("§LGAME_ROUNDEND_DEFEAT", Board(harness, 2).GetValue("LINE0"));
        Assert.Equal("1", Board(harness, 2).Find("TEAMS")!.Find("0")!.GetValue("SCORE"));

        // ROUNDRESTARTDELAY (5 s) later a new round: everybody plays again, the lines go.
        harness.Frame(100);
        Assert.Equal(MatchState.Playing, rules.State);
        Assert.All(game.Records.Values, r => Assert.False(Character(harness, game, r.Client).IsSpectator));
        Assert.All(game.Records.Values, r => Assert.Equal(MatchFlags.None, r.Flags & MatchFlags.Eliminated));
        Assert.Equal(["", ""], rules.Teams[0].Lines);
        Assert.Equal(5400 + 1000 + 100, game.Records[0].Gold);
    }

    // ReviewV9 G9-2: a spectator or a record not yet in the game counted as alive, so Dark's last
    // fighter falling left the round Playing until ROUNDTIMELIMIT (3000 s by the remake's default).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASpectatorOrAnAbsentRecordDoesNotHoldOffAWipeout(bool spectator)
    {
        var (harness, game) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Bob", "Dark"), ("Cid", "Dark")]);
        using var _ = harness;
        var rules = Assert.IsType<TeamDeathmatchRules>(game.Match);
        if (spectator)
        {
            harness.Clients[2].GameCommand("cmd2 spectator 1");
            harness.Frame(4);
            Assert.Equal(MatchFlags.Spectator, game.Records[2].Flags & MatchFlags.Spectator);
        }
        else
        {
            // Connected and in the team, not yet in the game: no character either.
            game.Records[2].Entered = false;
            harness.World.Destroy(game.Records[2].Object);
            game.Records[2].Object = 0;
        }

        Assert.Equal(MatchState.Playing, rules.State);
        Kill(harness, game, 1, 0);
        harness.Frame();
        Assert.Equal(MatchState.RoundOver, rules.State);
        Assert.Equal(1, rules.Teams[0].Wins);
        Assert.Equal("§LGAME_ROUNDEND_WIPEOUT0", rules.Teams[0].Lines[1]);
    }

    // ReviewV9 G9-2: a team of spectators alone is nobody to wipe out, as an empty team (Р15).
    [Fact]
    public void ATeamOfSpectatorsIsNobodyToWipeOut()
    {
        var (harness, game) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Bob", "Dark")]);
        using var _ = harness;
        var rules = Assert.IsType<TeamDeathmatchRules>(game.Match);
        harness.Clients[1].GameCommand("cmd2 spectator 1");
        harness.Frame(20);
        Assert.Equal(MatchState.Playing, rules.State);
        Assert.Equal(0, rules.Teams[0].Wins);
    }

    [Fact]
    public void WonRoundsEndTheMatchAndARestartClearsThem()
    {
        // Р15: the original kept the won rounds over the restart, so the match ended again at once.
        var (harness, game) = Start(Mode("TeamDM", ("SCORELIMIT", "1"), ("RESTARTDELAY", "1")), [("Ann", "Light"), ("Bob", "Dark")]);
        using var _ = harness;
        var rules = Assert.IsType<TeamDeathmatchRules>(game.Match);
        Kill(harness, game, 1, 0);
        harness.Frame();
        Assert.Equal(MatchState.RoundOver, rules.State);
        harness.Frame(101);
        Assert.Equal(MatchState.Intermission, rules.State);
        Assert.Equal(0, rules.Winner);
        harness.Frame(22);
        Assert.Equal(MatchState.Playing, rules.State);
        Assert.Equal([0, 0], rules.Teams.Select(t => t.Wins));
        Assert.All(game.Records.Values, r => Assert.Equal(5000, r.Gold));
    }

    [Fact]
    public void ALoneTeamWipesOutNobody()
    {
        // Р15: with everyone in one team the original's TEAMWIPEOUT held at once, round after round.
        var (harness, game) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Dee", "Light")]);
        using var _ = harness;
        harness.Frame(10);
        Assert.Equal(MatchState.Playing, Rules(game).State);
        // Every mode's game object has the client class of the game, its state reaches the clients.
        Assert.All(harness.Clients, c => Assert.IsType<Reclave.Game.Client.GameClient>(c.World[ServerWorld.GameObjectIndex]!.Class));
    }

    [Fact]
    public void ALeaverEmptiesItsTeam()
    {
        // Р15: the original counted the members only at a team change: a team its last player left
        // still had one, and the others won by wiping out nobody.
        var (harness, game) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Bob", "Dark")]);
        using var _ = harness;
        var rules = Assert.IsType<TeamDeathmatchRules>(game.Match);
        harness.Clients[1].Disconnect("Quit");
        harness.Frame(4);
        Assert.False(game.Records.ContainsKey(1));
        Assert.Equal([1, 0], rules.Teams.Select(t => t.Members));
        Assert.Equal(MatchState.Playing, rules.State);
    }

    [Theory]
    [InlineData("DM")]
    [InlineData("TeamDM")]
    public void EveryModesGameObjectHasTheGamesClientClass(string mode)
    {
        var (harness, _) = Start(Mode(mode), [("Ann", "Light")]);
        using var __ = harness;
        Assert.IsType<Reclave.Game.Client.GameClient>(harness.Clients[0].World[ServerWorld.GameObjectIndex]!.Class);
    }

    [Fact]
    public void TheSecondTeamsWipeoutLooksAtTheCharacters()
    {
        // Р15: the original took the team from the condition's number, so Dark's condition 0 won
        // without looking whether a Light character still lived.
        var (harness, game) = Start(Mode("TeamDM", ("TEAM_LIGHT_WINCONDITION0", "ROUNDTIMEOUT"), ("TEAM_DARK_WINCONDITION0", "TEAMWIPEOUT")),
            [("Ann", "Light"), ("Bob", "Dark")],
            [("CLASSNAME", "Character"), ("TARGETNAME", "guard"), ("ORIGIN", "0,0,1"), ("TEAM", "0"), ("FLAGS", "WaitSpawn")]);
        using var _ = harness;
        var rules = Assert.IsType<TeamDeathmatchRules>(game.Match);
        var guard = Assert.IsType<CharacterObject>(Assert.Single(harness.World.FindAll("guard")));
        harness.World.Send(guard.Index, new ObjectMessage(GameMessages.WaitSpawn));
        Kill(harness, game, 0, 1);
        harness.Frame();
        Assert.Equal(MatchState.Playing, rules.State);
        guard.Die(-1, DamageType.None);
        harness.Frame();
        Assert.Equal(MatchState.RoundOver, rules.State);
        Assert.Equal([0, 1], rules.Teams.Select(t => t.Wins));
    }

    [Fact]
    public void RoundTimeoutAndKillCharWinConditions()
    {
        var (harness, game) = Start(Mode("TeamDM", ("ROUNDTIMELIMIT", "1"), ("TEAM_LIGHT_WINCONDITION0", "KILLCHAR,boss"),
                ("TEAM_DARK_WINCONDITION0", "ROUNDTIMEOUT")),
            [("Ann", "Light"), ("Bob", "Dark")],
            [("CLASSNAME", "Character"), ("TARGETNAME", "boss"), ("ORIGIN", "0,0,1"), ("RPGOBJECT", "char"), ("AI_ONSTART_PAUSE", "1")]);
        using var _ = harness;
        var rules = Assert.IsType<TeamDeathmatchRules>(game.Match);
        harness.Frame(25);
        Assert.Equal(MatchState.RoundOver, rules.State);
        Assert.Equal([0, 1], rules.Teams.Select(t => t.Wins));
        Assert.Equal("§LGAME_ROUNDEND_TIMEOUT0", rules.Teams[1].Lines[1]);
        Assert.Equal("§LGAME_ROUNDEND_TIMEOUT1", rules.Teams[0].Lines[1]);

        harness.Frame(105);
        Assert.Equal(MatchState.Playing, rules.State);
        var boss = Assert.IsType<CharacterObject>(Assert.Single(harness.World.FindAll("boss")));

        boss.Die(-1, DamageType.None);
        harness.Frame();
        Assert.Equal(MatchState.RoundOver, rules.State);
        Assert.Equal([1, 1], rules.Teams.Select(t => t.Wins));
        Assert.Equal("§LGAME_ROUNDEND_KILLCHAR2", rules.Teams[0].Lines[1]);
    }

    [Fact]
    public void ExitConditionsWantAPlayerInTheZone()
    {
        var (harness, game) = Start(Mode("TeamDM", ("TEAM_LIGHT_WINCONDITION0", "EXIT,exitzone"), ("TEAM_DARK_WINCONDITION0", "EXITCHAR,exitzone,Bob")),
            [("Ann", "Light"), ("Bob", "Dark")],
            [("CLASSNAME", "Null"), ("TARGETNAME", "exitzone"), ("ORIGIN", "0,0,0"), ("PHYSPRIM0", "BOX,20,20,40,0,0,40,,OFFSET+ROTATION,0,0")]);
        using var _ = harness;
        var rules = Assert.IsType<TeamDeathmatchRules>(game.Match);
        harness.Frame();
        Assert.Equal(MatchState.Playing, rules.State);
        Assert.True(harness.World.Physics.Place(game.Records[1].Object, Matrix4x4.CreateTranslation(0, 0, 1)));
        harness.Frame();
        Assert.Equal(MatchState.RoundOver, rules.State);
        Assert.Equal([0, 1], rules.Teams.Select(t => t.Wins));
        // Р15: the losers get EXITCHAR1, not the winners' EXITCHAR0.
        Assert.Equal("§LGAME_ROUNDEND_EXITCHAR0§p0Bob§pq", rules.Teams[1].Lines[1]);
        Assert.Equal("§LGAME_ROUNDEND_EXITCHAR1§p0Bob§pq", rules.Teams[0].Lines[1]);

        // The next round: Light's member in the zone wins it by EXIT.
        harness.Frame(102);
        Assert.Equal(MatchState.Playing, rules.State);
        Assert.True(harness.World.Physics.Place(game.Records[0].Object, Matrix4x4.CreateTranslation(0, 0, 1)));
        harness.Frame();
        Assert.Equal([1, 1], rules.Teams.Select(t => t.Wins));
        Assert.Equal(["§LGAME_ROUNDEND_VICTORY", "§LGAME_ROUNDEND_EXIT0"], rules.Teams[0].Lines);
    }

    [Fact]
    public void TeamStartsAreTakenFreeFirst()
    {
        var (harness, game) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Bob", "Light"), ("Cid", "Dark"), ("Dee", "Dark")]);
        using var _ = harness;
        Vector3 At(int client) => harness.World.WorldMatrix(game.Records[client].Object).Translation;
        Assert.NotEqual(At(0).Y > 0, At(1).Y > 0);
        Assert.All((int[])[0, 1], c => Assert.Equal(-60, At(c).X, 1f));
        Assert.NotEqual(At(2).Y > 0, At(3).Y > 0);
        Assert.All((int[])[2, 3], c => Assert.Equal(60, At(c).X, 1f));
    }

    [Fact]
    public void FriendlyFireAndSelfFireFilterTheDamage()
    {
        var (harness, game) = Start(Mode("TeamDM", ("FRIENDLYFIRE", "0"), ("SELFFIRE", "0")), [("Ann", "Light"), ("Bob", "Light"), ("Cid", "Dark")]);
        using var _ = harness;
        int Filter(int attacker, int victim) => harness.World.Send(ServerWorld.GameObjectIndex,
            new ObjectMessage(GameMessages.DamageFilter, 10, game.Records[attacker].Object, game.Records[victim].Object));
        Assert.Equal(0, Filter(0, 1));
        Assert.Equal(10, Filter(0, 2));
        Assert.Equal(0, Filter(0, 0));

        var (open, openGame) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Bob", "Light"), ("Cid", "Dark")]);
        using var __ = open;
        // SvTeamDM's friendlyfire 1 and Sv.xrg's selffire 1.
        Assert.Equal(10, open.World.Send(ServerWorld.GameObjectIndex,
            new ObjectMessage(GameMessages.DamageFilter, 10, openGame.Records[0].Object, openGame.Records[1].Object)));
        Assert.Equal(10, open.World.Send(ServerWorld.GameObjectIndex,
            new ObjectMessage(GameMessages.DamageFilter, 10, openGame.Records[0].Object, openGame.Records[0].Object)));
    }

    // ReviewV10 H-9: SELFFIRE 1 is the installation's own value, and the filter lets the blow through, but
    // the character drops it before the filter, as the original does (decision 41).
    [Fact]
    public void OnesOwnBlowDoesNoHarmEvenWithSelfFire()
    {
        var (harness, game) = Start(Mode("DM"), [("Ann", "Light"), ("Bob", "Light")]);
        using var _ = harness;
        Assert.True(Rules(game).SelfFire);
        var ann = Character(harness, game, 0);
        var health = ann.State.Health;
        harness.World.Send(ann.Index, new ObjectMessage(GameMessages.Damage, Sender: ann.Index, Data: new DamageInfo(10, DamageType.None)));
        Assert.Equal(health, ann.State.Health);
        harness.World.Send(ann.Index, new ObjectMessage(GameMessages.Damage, Sender: game.Records[1].Object, Data: new DamageInfo(10, DamageType.None)));
        Assert.True(ann.State.Health < health);
    }

    // ReviewV9 G9-3: with SELFFIRE 0 a player does not hurt itself, but an NPC or the world hitting
    // an NPC is no "oneself": both have no record, which compared equal as null.
    [Fact]
    public void SelfFireIsAboutPlayersNotAboutPartiesWithoutARecord()
    {
        var (harness, game) = Start(Mode("DM", ("SELFFIRE", "0")), [("Ann", "Light")]);
        using var _ = harness;
        var ann = Character(harness, game, 0);
        var first = harness.World.Create("Player_Paladin", Matrix4x4.CreateTranslation(-60, 0, 0));
        var second = harness.World.Create("Player_Paladin", Matrix4x4.CreateTranslation(60, 0, 0));
        harness.World.Simulate();
        int Filter(int attacker, int victim) => harness.World.Send(ServerWorld.GameObjectIndex,
            new ObjectMessage(GameMessages.DamageFilter, 10, attacker, victim));
        Assert.Equal(10, Filter(first, second));
        Assert.Equal(10, Filter(0, second));
        Assert.Equal(10, Filter(ann.Index, second));
        Assert.Equal(10, Filter(first, ann.Index));
        Assert.Equal(10, Filter(0, ann.Index));
        Assert.Equal(0, Filter(ann.Index, ann.Index));
    }

    // ReviewV9 G9-1: every player's character in a mode is team −4, an enemy of all (decision 41),
    // and a companion took its summoner's team, so the druid's golem turned on the druid. A companion
    // now fights for its summoner: it neither targets nor hurts it, and in TeamDM its hits on the
    // summoner's team-mates go through FRIENDLYFIRE as the summoner's own.
    [Fact]
    public void ACompanionFightsForItsSummoner()
    {
        var (harness, game) = Start(Mode("TeamDM", ("FRIENDLYFIRE", "0")), [("Ann", "Light"), ("Bob", "Light"), ("Cid", "Dark")]);
        using var _ = harness;
        var (ann, bob, cid) = (Character(harness, game, 0), Character(harness, game, 1), Character(harness, game, 2));
        Assert.Equal(-4, ann.Team);
        var index = harness.World.Create("Player_Paladin", Matrix4x4.CreateTranslation(-60, 0, 0), ann.Index);
        ann.Enlist(index, new Reclave.Game.Server.Rpg.RpgWeapon("staff", "staffsummon"));
        harness.World.Simulate();
        var golem = Assert.IsType<CharacterObject>(harness.World[index]);
        Assert.Equal(-4, golem.Team);
        Assert.Same(ann, golem.Camp);

        var knowledge = golem.Brain.Knowledge;
        Assert.False(knowledge.Enemy(ann));
        Assert.True(knowledge.Friend(ann));
        Assert.False(knowledge.Enemy(bob));
        Assert.True(knowledge.Enemy(cid));

        int Filter(CharacterObject attacker, CharacterObject victim) => harness.World.Send(ServerWorld.GameObjectIndex,
            new ObjectMessage(GameMessages.DamageFilter, 10, attacker.Index, victim.Index));
        Assert.Equal(0, Filter(golem, bob));
        Assert.Equal(10, Filter(golem, cid));

        var health = ann.Rpg.Attribute("health").Current;
        harness.World.Send(ann.Index, new ObjectMessage(GameMessages.Damage, Sender: golem.Index, Data: new DamageInfo(10, DamageType.None)));
        Assert.Equal(health, ann.Rpg.Attribute("health").Current);
    }

    // ReviewV10 H-2: the golem's kill had no record, and the victim paid for it as for a suicide.
    [Fact]
    public void ACompanionsKillIsItsSummoners()
    {
        var (harness, game) = Start(Mode("DM"), [("Ann", "Light"), ("Bob", "Light")]);
        using var _ = harness;
        var golem = Golem(harness, Character(harness, game, 0));
        harness.World.Send(game.Records[1].Object, new ObjectMessage(GameMessages.Damage, Sender: golem.Index,
            Data: new DamageInfo(3000, DamageType.None)));
        Assert.Equal((1, 0), (game.Records[1].Deaths, game.Records[1].Frags));
        Assert.Equal(1, game.Records[0].Frags);
    }

    // ReviewV11 H11-1: what a player had shot was nobody's once he had a new body: its victim died as a
    // suicide, and in TeamDM FRIENDLYFIRE 0 did not spare the team.
    [Fact]
    public void ABlowThatLandsAfterTheShootersRespawnIsStillHis()
    {
        var (harness, game) = Start(Mode("TeamDM", ("FRIENDLYFIRE", "0"), ("NORESPAWN", "0")), [("Ann", "Light"), ("Bob", "Light"), ("Cid", "Dark")]);
        using var _ = harness;
        var first = Character(harness, game, 0);
        var shot = harness.World[harness.World.Create(TestWorld.Node("shot", ("CLASSNAME", "Null")), Matrix4x4.Identity, first.Index)]!;
        Assert.Equal(first.Index, shot.Owner);
        Rules(game).Respawn(game.Records[0]);
        var second = Character(harness, game, 0);
        Assert.NotSame(first, second);
        Assert.Equal(second.Index, shot.Owner);

        var bob = Character(harness, game, 1); var health = bob.State.Health;
        harness.World.Send(bob.Index, new ObjectMessage(GameMessages.Damage, Sender: shot.Owner, Data: new DamageInfo(10, DamageType.None)));
        Assert.Equal(health, bob.State.Health);
        harness.World.Send(game.Records[2].Object, new ObjectMessage(GameMessages.Damage, Sender: shot.Owner, Data: new DamageInfo(3000, DamageType.None)));
        Assert.Equal(1, game.Records[0].Frags);
        Assert.Equal((1, 0), (game.Records[2].Deaths, game.Records[2].Frags));
    }

    // ReviewV10 H-3: the new body of the summoner had no companions, and his golem turned on him.
    [Fact]
    public void ACompanionKnowsItsSummonersNewBody()
    {
        var (harness, game) = Start(Mode("DM", ("NORESPAWN", "0")), [("Ann", "Light"), ("Bob", "Light")]);
        using var _ = harness;
        var golem = Golem(harness, Character(harness, game, 0));
        for (var life = 0; life < 2; life++)
        {
            Rules(game).Respawn(game.Records[0]);
            var ann = Character(harness, game, 0);
            Assert.Same(ann, golem.Camp);
            Assert.False(golem.Brain.Knowledge.Enemy(ann));
            Assert.True(golem.Brain.Knowledge.Enemy(Character(harness, game, 1)));
            var health = ann.State.Health;
            harness.World.Send(ann.Index, new ObjectMessage(GameMessages.Damage, Sender: golem.Index, Data: new DamageInfo(10, DamageType.None)));
            Assert.Equal(health, ann.State.Health);
        }
    }

    private static CharacterObject Golem(Harness harness, CharacterObject summoner)
    {
        var index = harness.World.Create("Player_Paladin", Matrix4x4.CreateTranslation(-60, 0, 0), summoner.Index);
        summoner.Enlist(index, new Reclave.Game.Server.Rpg.RpgWeapon("staff", "staffsummon"));
        harness.World.Simulate();
        return Assert.IsType<CharacterObject>(harness.World[index]);
    }

    [Fact]
    public void TeamKillCostsTheOwnTeamsGold()
    {
        // Р15: with two fixed teams the original paid the killer the other team's TEAMKILLGOLD.
        var (harness, game) = Start(Mode("TeamDM", ("TEAM_LIGHT_TEAMKILLGOLD", "-500"), ("TEAM_DARK_TEAMKILLGOLD", "700")),
            [("Ann", "Light"), ("Bob", "Light"), ("Cid", "Dark")]);
        using var _ = harness;
        Kill(harness, game, 1, 0);
        Assert.Equal(-1, game.Records[0].Frags);
        Assert.Equal(5000 - 500, game.Records[0].Gold);
    }

    [Fact]
    public void ChangingTheTeamRespawnsAndKeepsTheFixedNames()
    {
        var (harness, game) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Bob", "Light")]);
        using var _ = harness;
        var rules = Assert.IsType<TeamDeathmatchRules>(game.Match);
        var before = game.Records[1].Object;
        harness.Clients[1].SendVariables([new("TEAM", "dark")]);
        harness.Frame();
        Assert.Equal(("Dark", 1), (game.Records[1].Team, game.Records[1].TeamIndex));
        Assert.NotEqual(before, game.Records[1].Object);
        Assert.Equal([1, 1], rules.Teams.Select(t => t.Members));

        // Р15: TEAM "dark" stays the same request; another variable does not change the team again.
        var after = game.Records[1].Object;
        harness.Clients[1].SendVariables([new("NAME", "Bobby")]);
        harness.Frame();
        Assert.Equal(after, game.Records[1].Object);
        Assert.Equal("Bobby", game.Records[1].Name);

        // A fixed team takes names by the first letter; Red and Blue are none of them — the first team.
        harness.Clients[1].SendVariables([new("TEAM", "blue")]);
        harness.Frame();
        Assert.Equal(("Light", 0), (game.Records[1].Team, game.Records[1].TeamIndex));
    }

    [Fact]
    public void TeamChatReachesTheTeamByClient()
    {
        var (harness, _) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Bob", "Dark"), ("Cid", "Light")]);
        using var __ = harness;
        var heard = harness.Clients.Select(_ => new List<string>()).ToList();
        for (var i = 0; i < heard.Count; i++) { var lines = heard[i]; harness.Clients[i].ConsoleOutput = lines.Add; }
        harness.Clients[0].Say("go", team: true);
        harness.Clients[1].Say("alone", team: true);
        harness.Frame(2);
        // Р15: the original addressed a listener by its place in the records, not by its client.
        Assert.Contains("(Light) Ann: go", heard[0]);
        Assert.Contains("(Light) Ann: go", heard[2]);
        Assert.DoesNotContain(heard[1], line => line.Contains("go", StringComparison.Ordinal));
        Assert.Contains("Nobody can hear you.", heard[1]);
        Assert.DoesNotContain(heard[0], line => line.Contains("alone", StringComparison.Ordinal));
    }

    [Fact]
    public void TheLivingAndTheEliminatedDoNotHearEachOther()
    {
        // ReviewV9 G9-5: of the rule "the living hear the living and the dead the dead" (slot 54) only
        // the team half had a test.
        var (harness, game) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Bob", "Dark"), ("Cid", "Light")]);
        using var __ = harness;
        var heard = harness.Clients.Select(_ => new List<string>()).ToList();
        for (var i = 0; i < heard.Count; i++) { var lines = heard[i]; harness.Clients[i].ConsoleOutput = lines.Add; }
        game.Records[1].Flags |= MatchFlags.Eliminated;
        harness.Clients[0].Say("from the living");
        harness.Clients[1].Say("from the dead");
        harness.Frame(2);
        Assert.Contains("Ann: from the living", heard[2]);
        Assert.DoesNotContain(heard[1], line => line.Contains("from the living", StringComparison.Ordinal));
        Assert.All(new[] { heard[0], heard[2] }, lines => Assert.DoesNotContain(lines, line => line.Contains("from the dead", StringComparison.Ordinal)));
        Assert.Contains("Nobody can hear you.", heard[1]);
        Assert.DoesNotContain("Nobody can hear you.", heard[0]);
    }

    [Fact]
    public void TheClientShowsTheTimersTheVerdictAndTheScoreboard()
    {
        // A round limit given by the host: DM has none by default, the HUD still draws the second timer.
        var (harness, game) = Start(Mode("DM", ("TIMELIMIT", "125"), ("SCORELIMIT", "1"), ("ROUNDTIMELIMIT", "3000")), [("Ann", "Light"), ("Bob", "Light")]);
        using var _ = harness;
        harness.Frame(8);
        var sink = new TextSink();
        MatchPresentation.Render(harness.Clients[0].World, sink);
        Assert.Contains(sink.Lines, line => line.Text == "2:04" && line.At == new Vector2(590, 15));
        Assert.Contains(sink.Lines, line => line.Text == "49:59" && line.At == new Vector2(590, 35));
        // DM: own frags and the limit on the clocks' line, left of them: the HUD's item slots lie under the clocks.
        var score = Assert.Single(sink.Lines, line => line.Text == "SCORE_SCORE 0/1");
        Assert.Equal(15, score.At.Y);
        Assert.Equal(590 - 12 - 20 * 0.6f * score.Text.Length, score.At.X, 3);
        // ReviewV9 C9-6: the HUD of a match draws its frame without allocating.
        var quiet = new TextSink { Recording = false };
        var (silent, report) = FrameAllocationTests.Measure(() => MatchPresentation.Render(harness.Clients[0].World, quiet));
        Assert.True(silent, report);

        Kill(harness, game, 1, 0);
        harness.Frame(8);
        sink.Lines.Clear();
        MatchPresentation.Render(harness.Clients[1].World, sink);
        Assert.Equal(["Ann", "Bob"], sink.Lines.Where(l => l.At.X == 280 && l.At.Y >= 150).Select(l => l.Text));
        Assert.Equal(["1", "0"], sink.Lines.Where(l => l.At.X == 100 && l.At.Y >= 150).Select(l => l.Text));

        var (teams, teamGame) = Start(Mode("TeamDM"), [("Ann", "Light"), ("Bob", "Dark")]);
        using var __ = teams;
        Kill(teams, teamGame, 1, 0);
        teams.Frame(8);
        sink.Lines.Clear();
        MatchPresentation.Render(teams.Clients[1].World, sink);
        // No string table without an install: the keys stand as they are.
        Assert.Contains(sink.Lines, line => line.At == new Vector2(320, 120) && line.Text.Contains("DEFEAT", StringComparison.Ordinal));
        Assert.Contains(sink.Lines, line => line.At == new Vector2(320, 190) && line.Text.Contains("WIPEOUT1", StringComparison.Ordinal));
    }

    private sealed class TextSink : IOverlaySink
    {
        public List<(string Text, Vector2 At)> Lines { get; } = [];
        public bool Recording { get; init; } = true;
        public float HudScale => 1;
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true)
        {
            if (Recording) { Lines.Add((text, position)); }
        }
    }

    [Fact]
    public void TheRemakeStartsNoCaptureTheFlag()
    {
        // The owner kept DM and TeamDM only (2026-11-12): the original's CTF is an empty stub.
        Assert.Equal(["DM", "TeamDM"], GameModes.Games.ToArray());
        Assert.Null(GameModes.MatchClass("P3CTF"));
        Assert.Throws<InvalidDataException>(() => GameModes.Make(TemplateLibrary.FromNodes(RegistryText.Parse(
            "*TP3CTF { *classname P3CTF }").Children), "CTF", RegistryText.Parse(Sv), RegistryText.Parse("*gameclass TP3CTF")));
    }

    // X-7: the record stayed «in the game» across a change of the map, so a match begun anew gave a guest
    // still loading it a body nobody held.
    [Theory]
    [InlineData("DM")]
    [InlineData("TeamDM")]
    public void AGuestStillLoadingTheNextMapGetsHisBodyWhenHeEnters(string mode)
    {
        var now = TimeSpan.FromSeconds(1);
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "modes-no-install"), Templates());
        foreach (var world in new[] { "Arena", "Second" })
        { files.AddWorld(world, TestBsp.RoomWorld([[("CLASSNAME", "WorldSpawn")], .. Starts])); }
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => now }, files: files, level: [], world: "Initial", serverOptions: Mode(mode).Options());
        harness.World.ChangeWorld("Arena");
        foreach (var (name, team) in new[] { ("Ann", "Light"), ("Bob", "Dark") })
        { harness.Connect(name, new ClientSessionOptions { Variables = [new("NAME", name), new("TEAM", team)], Build = "tests" }); }
        harness.Load(); harness.Frame(2);
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        Assert.All(game.Records.Values, record => Assert.True(record.Entered));

        var bob = harness.Clients[1];
        harness.Clients.Remove(bob);
        harness.World.ChangeWorld("Second");
        harness.Frame(0); harness.Load();
        now += TimeSpan.FromSeconds(31);
        harness.Frame(0);
        Assert.False(harness.World.PausedForLoading);
        foreach (var record in game.Records.Values) { record.RespawnRequested = true; }
        harness.Frame(4);
        Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        Assert.Equal(0, game.Records[1].Object);

        harness.Clients.Add(bob); harness.Load(); harness.Frame(4);
        Assert.All(game.Records.Values, record => Assert.False(Character(harness, game, record.Client).IsSpectator));
    }
}
