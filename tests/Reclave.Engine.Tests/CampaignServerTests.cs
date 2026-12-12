using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Engine.Physics;
using Reclave.Game.Characters;
using Reclave.Protocol;
using System.Numerics;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class CampaignServerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BriefingLoadsMissionWithoutEnterAndWaitsForReadyWorldBeforeContinuing(bool udp)
    {
        using var harness = Create(udp: udp); harness.Load();
        var definition = CampaignTests.Definition();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "Light", 1); harness.Frame(0); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "l_m1")); harness.Frame(0); harness.Load();
        Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8));
        harness.Frame(4);
        var registry = harness.Clients[0].World.Registry;
        Assert.True(harness.WaitFor(() => registry.GetInt(0, "CAMPAIGNPHASE") == 12));
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW briefing { *CLASSNAME P3Menu }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        Assert.Null(view.ConfirmCommand());
        var automatic = Assert.IsType<string>(view.Update(0, registry));
        Assert.Equal("cmd loadinginforeceived", automatic);
        harness.Clients[0].GameCommand(automatic);
        Assert.True(harness.WaitFor(() => game.CampaignPhase == 9));
        Assert.False(game.AdvanceCampaign(0, 9));
        harness.Load();
        harness.Frame(4);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading && registry.GetInt(0, "CAMPAIGNPHASE") == 9));
        Assert.Equal("Dungeon", harness.World.WorldName);
        view.Synchronize(registry, 0, worldReady: false); Assert.Null(view.ConfirmCommand());
        view.Synchronize(registry, 0, worldReady: true);
        Assert.Equal("gui_next 9", view.ConfirmCommand());
        Assert.Null(view.Update(1, registry)); Assert.Equal(9, game.CampaignPhase);
        harness.Clients[0].GameCommand(view.ConfirmCommand()!);
        Assert.True(harness.WaitFor(() => game.CampaignPhase == 2));
    }

    [Theory]
    [InlineData(-1, null, "§LGAME_CAMP_DIED")]
    [InlineData(0, "§Lgame_camp_marcusdead", "§Lgame_camp_marcusdead")]
    [InlineData(3, "ignored", "§LGAME_CAMP_FLED")]
    public void DefeatKeepsOriginalReasonAndClearsItForNextMission(int result, string? reason, string expected)
    {
        using var harness = Create(); var game = StartMission(harness, 1);
        harness.World.Send(game.Index, new ObjectMessage(0x128, result, Data: reason)); harness.Frame(22);
        var page = harness.World.PlayerOf(0)!.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")!.Find("PAGE")!;
        Assert.Equal(expected, page.GetValue("TEXT0"));
        Assert.Equal(1, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: "gui_prev 10 1 1")));
        Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load(); harness.Frame(4); Assert.True(game.AdvanceCampaign(0, 9));
        Assert.Equal("", game.LevelResultReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplayImprovesOnlyBestGoldAndKeepsIndependentItemsAcrossEveryWorld(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        var items = game.Campaign!.PlayerItems(0).ToArray(); var roster = game.Records.Values.ToArray();
        var gold = game.Campaign.Gold;
        foreach (var collected in new[] { 20, 50, 50, 10 })
        {
            var actor = (CharacterObject)harness.World[game.Records[0].Object]!;
            game.State.CoinLimit = 100;
            harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, collected));
            harness.World.Send(game.Index, new ObjectMessage(0x128, 1)); harness.Frame(22);
            var expected = gold + 75 + (collected == 20 ? 20 : 50);
            Assert.Equal(expected, game.Campaign.Gold);
            var board = harness.World.PlayerOf(0)!.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")!;
            // The coop statistics (type 4, decisions.md 50) end the scoreboard of the two players.
            string[] expectedPages = collected == 20 ? ["0", "1", "3", "2", "4"] : ["0", "4"];
            Assert.Equal(expectedPages, board.FindAll("PAGE").Select(p => p.GetValue("TYPE")));
            Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(0x128, 1)));
            var sequence = board.GetValue("SEQUENCE");
            Assert.Equal(1, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: $"gui_prev 10 {sequence} 1")));
            Assert.Equal(12, game.CampaignPhase); Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load(); harness.Frame(4);
            Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
            Assert.True(game.AdvanceCampaign(0, 9)); harness.Frame(4);
            Assert.Equal(roster, game.Records.Values); Assert.Equal(items, game.Campaign.PlayerItems(0));
            Assert.Equal(items, game.Campaign.PlayerItems(1)); Assert.Same(game, harness.World[ServerWorld.GameObjectIndex]);
        }
        Assert.Equal((3, 50, 100), game.Campaign.Result("l_m1"));
    }

    [Theory]
    [InlineData(false, "Light")]
    [InlineData(true, "Light")]
    [InlineData(false, "Dark")]
    [InlineData(true, "Dark")]
    public void FinalVictoryReturnsMenuOnlyAfterScenesAndRepeatsWithoutReward(bool udp, string campaign)
    {
        using var harness = Create(udp: udp); harness.Load();
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *Light {} *Dark {} }
            *challenges {
                *final { *TYPE mission *CUTSCENE_WIN ending *CHARACTER paladin { *MAP Dungeon *AWARD gold:10,special:quittomenu } }
                *ending { *TYPE cutscene *CUTSCENE_STORYBOOKID book }
            }
            *newgame_light { *CAMPAIGN Light { *final } *GOLD 0 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            *newgame_dark { *CAMPAIGN Dark { *final } *GOLD 0 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """));
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, campaign, 1); harness.Frame(0); harness.Load(); harness.Frame(4);
        for (var pass = 0; pass < 2; pass++)
        {
            Assert.True(game.SelectCampaignChallenge(0, "final")); harness.Frame(0); harness.Load(); harness.Frame(4);
            Assert.False(game.Campaign!.QuitToMenu);
            Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8)); Assert.True(game.AdvanceCampaign(0, 12));
            harness.Frame(0); harness.Load(); harness.Frame(4);
            Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); Assert.True(game.AdvanceCampaign(0, 9)); harness.Frame(4);
            harness.World.Send(game.Index, new ObjectMessage(0x128, 1)); harness.Frame(22);
            Assert.Equal(10, game.Campaign.Gold); Assert.True(game.Campaign.QuitToMenu);
            Assert.True(game.AdvanceCampaign(0, 10));
            if (pass == 0)
            {
                Assert.Equal(6, game.CampaignPhase); Assert.Equal(0, harness.World.PlayerOf(0)!.Registry.GetInt(0, "CAMPAIGNMENU"));
                harness.Frame(24); Assert.True(game.AdvanceCampaign(0, 6));
            }
            harness.Frame(0); harness.Load(); harness.Frame(4);
            Assert.Equal(5, game.CampaignPhase);
            Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.Registry.GetInt(0, "CAMPAIGNMENU") == pass + 1)));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EquipmentSaveRefusalKeepsBothHeroesAndAllowsReadyRetry(bool udp)
    {
        using var harness = Create(udp: udp); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignTests.Definition(), "Light", 1); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.True(game.SelectCampaignChallenge(0, "l_m1")); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.True(harness.WaitFor(() => game.Records.Values.All(r => harness.World[r.Object] is CharacterObject)));
        var bodies = game.Records.Values.Select(r => harness.World.Reference(r.Object)).ToArray();
        var directory = Path.Combine(Path.GetTempPath(), "stage63-ready-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            game.CampaignSavePath = directory;
            Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8));
            harness.Frame(4);
            Assert.Equal(8, game.CampaignPhase);
            Assert.Equal(bodies, game.Records.Values.Select(r => harness.World.Reference(r.Object)));
            Assert.All(game.Records.Values, r => Assert.False(r.EquipmentReady));
            Assert.True(harness.WaitFor(() => harness.Clients.All(c => !string.IsNullOrEmpty(c.World.Registry.Get(0, "CAMPAIGNSAVEERROR")))));
            game.CampaignSavePath = Path.Combine(directory, "retry.save");
            Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8)); harness.Frame(4);
            Assert.Equal(12, game.CampaignPhase);
            Assert.Equal(game.Campaign!.Gold, new CampaignProgress(CampaignTests.Definition(), CampaignSave.Load(game.CampaignSavePath)).Gold);
            Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.Registry.Get(0, "CAMPAIGNSAVEERROR") is { Length: 0 })));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MapExitSaveRefusalRestoresMissionBeforeCleanupAndAllowsRetry(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        var bodies = game.Records.Values.Select(r => harness.World.Reference(r.Object)).ToArray();
        var missionObject = harness.World.Create("Null", Matrix4x4.Identity);
        Assert.True(missionObject > 0);
        var directory = Path.Combine(Path.GetTempPath(), "stage63-map-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            game.CampaignSavePath = directory;
            harness.World.Send(game.Index, new ObjectMessage(0x128, 4)); harness.Frame(22);
            Assert.Equal(2, game.CampaignPhase); Assert.Null(game.LevelResult);
            Assert.NotNull(harness.World[missionObject]);
            Assert.Equal(bodies, game.Records.Values.Select(r => harness.World.Reference(r.Object)));
            Assert.All(game.Records.Values, r => Assert.False(((CharacterObject)harness.World[r.Object]!).Core.Flags.HasFlag(CharacterFlags.Immobile)));
            harness.Frame(4);
            Assert.True(harness.WaitFor(() => harness.Clients.All(c => !string.IsNullOrEmpty(c.World.Registry.Get(0, "CAMPAIGNSAVEERROR")))));
            game.CampaignSavePath = Path.Combine(directory, "retry.save");
            harness.World.Send(game.Index, new ObjectMessage(0x128, 4)); harness.Frame(22); harness.Load(); harness.Frame(4);
            Assert.Equal(5, game.CampaignPhase); Assert.Equal("Campaign", harness.World.WorldName);
            Assert.All(bodies, r => Assert.True(harness.World.Resolve(r) < 0));
            Assert.False(new CampaignProgress(CampaignTests.Definition(), CampaignSave.Load(game.CampaignSavePath)).IsCompleted("l_m1"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompletedSceneRemainsLiveUntilNextNormalSaveAndReloadReplaysUnsavedScene(bool udp)
    {
        using var harness = Create(cameras: true, udp: udp); harness.Load();
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges {
                *l_m1 { *TYPE mission *CUTSCENE_SELECT scene *CHARACTER paladin { *MAP Dungeon } }
                *scene { *TYPE cutscene *MAP Intro *CUTSCENE_LENGTH 1 *CUTSCENE_CAMERATARGET scene_camera }
            }
            *newgame_light { *CAMPAIGN Light { *l_m1 } *GOLD 123 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """));
        var directory = Path.Combine(Path.GetTempPath(), "Reclave-scene-save-" + Guid.NewGuid().ToString("N"));
        try
        {
            var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
            game.CampaignSavePath = Path.Combine(directory, "gamestate.xrg");
            game.StartCampaign(definition, "Light", 1); harness.Load(); harness.Frame(4); game.SaveCampaign();
            var before = File.ReadAllBytes(game.CampaignSavePath);
            Assert.True(game.SelectCampaignChallenge(0, "l_m1")); harness.Frame(0); harness.Load();
            Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(24); harness.Load(); harness.Frame(4);
            Assert.Equal(8, game.CampaignPhase);
            Assert.True(game.Campaign!.IsCompleted("scene")); Assert.Equal(before, File.ReadAllBytes(game.CampaignSavePath));
            game.LoadCampaign(new CampaignProgress(definition, CampaignSave.Load(game.CampaignSavePath)));
            harness.Frame(0); harness.Load(); harness.Frame(4);
            Assert.False(game.Campaign!.IsCompleted("scene"));
            Assert.True(game.SelectCampaignChallenge(0, "l_m1")); Assert.Equal(6, game.CampaignPhase);
            harness.Frame(0); harness.Load(); Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(24);
            harness.Load(); harness.Frame(4);
            Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8));
            Assert.Equal(12, game.CampaignPhase);
            Assert.True(new CampaignProgress(definition, CampaignSave.Load(game.CampaignSavePath)).IsCompleted("scene"));
            Assert.Equal(123, game.Campaign.Gold);
        }
        finally { if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "0")]
    [InlineData(false, "1")]
    [InlineData(true, null)]
    [InlineData(true, "0")]
    [InlineData(true, "1")]
    public void CampaignSceneWaitsForReloadedBodiesThenRunsItsRealActivatorAndFullTimer(bool udp, string? spawnCharacter)
    {
        using var harness = Create(cameras: true, udp: udp, scriptedCamera: true); harness.Load();
        var messages = new List<string>(); harness.World.Log = messages.Add;
        var definition = new CampaignDefinition(RegistryText.Parse($$"""
            *campaigns { *Light {} }
            *challenges {
                *l_m1 { *TYPE mission *CUTSCENE_SELECT scene *CHARACTER paladin { *MAP Dungeon } }
                *scene { *TYPE cutscene *MAP Intro *CUTSCENE_LENGTH 4 *CUTSCENE_CAMERATARGET scene_camera {{(spawnCharacter is null ? "" : "*CUTSCENE_SPAWNCHARACTER " + spawnCharacter)}} }
            }
            *newgame_light { *CAMPAIGN Light { *l_m1 } *GOLD 123 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """));
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "Light", 1); harness.Load(); harness.Frame(4);
        var roster = game.Records.Values.ToArray();
        Assert.True(game.SelectCampaignChallenge(0, "l_m1"));
        Assert.All(game.Records.Values, record => Assert.Equal(0, record.Object));
        Assert.False(Reclave.Game.Server.AI.AiWorld.Of(harness.World).ScriptOnly);
        Assert.DoesNotContain(messages, m => m.Contains("Activator not known", StringComparison.Ordinal));
        harness.Frame(0); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading
            && game.Records.Values.All(r => harness.World[r.Object] is CharacterObject)));
        harness.Frame();
        var camera = Assert.Single(harness.World.FindAll("scene_camera"));
        Assert.All(game.Records.Values, record => Assert.Equal(spawnCharacter is not null ? record.Character : "Spectator",
            harness.World[record.Object]!.TemplateName));
        Assert.All(game.Records.Values, record => Assert.Equal(camera.Index,
            Assert.IsType<CharacterObject>(harness.World[record.Object]).State.CutsceneTarget));
        Assert.True(Reclave.Game.Server.AI.AiWorld.Of(harness.World).ScriptOnly);
        Assert.Single(messages, m => m.StartsWith("Ролик кампании: начало=scene", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, m => m.Contains("Activator not known", StringComparison.Ordinal));
        harness.Frame(79); Assert.Equal(6, game.CampaignPhase); Assert.False(game.Campaign!.IsCompleted("scene"));
        harness.Frame(); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase); Assert.True(game.Campaign.IsCompleted("scene"));
        Assert.False(game.Campaign.IsCompleted("l_m1")); Assert.Equal(123, game.Campaign.Gold);
        Assert.Equal(roster, game.Records.Values.ToArray()); Assert.Null(game.LevelResult);
        Assert.False(game.State.TimeLeap); Assert.False(Reclave.Game.Server.AI.AiWorld.Of(harness.World).ScriptOnly);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScriptedSceneStartsBothPlayersThroughSenderThenGuestSkipRunsEndMessage(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.State == Reclave.Protocol.SessionState.InGame)));
        harness.Frame(40); Assert.True((game.State.Color(harness.World.Tick) >> 24) < 200);
        var camera = harness.World.Create(TestWorld.Node("camera", ("CLASSNAME", "engine_path"), ("TARGETNAME", "camera"), ("ORIGIN", "80,0,50")));
        var script = harness.World.Create(TestWorld.Node("scene_end", ("CLASSNAME", "Trigger_Ext"), ("TARGETNAME", "scene_end"),
            ("DELAY", "2"), ("MESSAGE_DELAYED", "0x1009;$allplayers")));
        SimpleMessage.Parse("0x1008;$allplayers;999").Send(harness.World, camera, camera);
        harness.World.Send(script, new ObjectMessage(ObjectMessages.Impulse, 1));
        harness.Frame(7); Assert.All(game.Records.Values, r => Assert.Equal(0, Assert.IsType<CharacterObject>(harness.World[r.Object]).State.CutsceneTarget));
        harness.Frame(); Assert.All(game.Records.Values, r => Assert.Equal(camera, Assert.IsType<CharacterObject>(harness.World[r.Object]).State.CutsceneTarget));
        harness.Frame(); // Реестр окна отправляется следующим сетевым тактом после назначения камеры.
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.Registry.Get(0, "WINDOW") == "ingame_cutscene")));
        var gold = game.Campaign!.Gold;
        var guest = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
        Assert.True(harness.Clients[1].World.Controls.Add(ControlRecord.Command(ControlCommands.SkipInGameCutscene), out _));
        var keepAlive = ControlRecord.Move(Vector3.Zero); keepAlive.Time = 100;
        Assert.True(harness.Clients[1].World.Controls.Add(keepAlive, out _)); harness.Clients[1].SendControls();
        Assert.True(harness.WaitFor(() => harness.World.PlayerOf(1)!.Queue.Count > 0));
        for (var frame = 0; frame < 4 && guest.CutsceneSkipTick < 0; frame++) { harness.Frame(); }
        Assert.Equal(harness.World.Tick + 8, guest.CutsceneSkipTick);
        harness.Frame(8); Assert.True(game.State.TimeLeap);
        harness.Frame(30);
        Assert.False(game.State.TimeLeap); Assert.False(Reclave.Game.Server.AI.AiWorld.Of(harness.World).ScriptOnly);
        Assert.Null(game.LevelResult); Assert.Equal(gold, game.Campaign.Gold);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => !CutscenePresentation.Cinematic(c.World)
            && !c.World.TimeLeap && string.IsNullOrEmpty(c.World.Registry.Get(0, "WINDOW")))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CampaignCameraSkipWaitsThenCompletesSceneThroughItsTimerAndKeepsRoster(bool udp)
    {
        using var harness = Create(cameras: true, udp: udp); harness.Load();
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges {
                *l_m1 { *TYPE mission *CUTSCENE_SELECT scene *CHARACTER paladin { *MAP Dungeon } }
                *scene { *TYPE cutscene *MAP Intro *CUTSCENE_LENGTH 4 *CUTSCENE_CAMERATARGET scene_camera }
            }
            *newgame_light { *CAMPAIGN Light { *l_m1 } *GOLD 123 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """));
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "Light", 1); harness.Load(); harness.Frame(4);
        var roster = game.Records.Values.ToArray();
        Assert.True(game.SelectCampaignChallenge(0, "l_m1")); harness.Frame(0); harness.Load();
        harness.Frame(); // Первый общий такт после ClientEntered запускает камеру с новым телом.
        Assert.Equal(6, game.CampaignPhase); Assert.False(game.AdvanceCampaign(0, 6));
        harness.Frame(20);
        Assert.False(game.AdvanceCampaign(1, 6)); Assert.True(game.AdvanceCampaign(0, 6));
        Assert.False(game.Campaign!.IsCompleted("scene")); Assert.False(game.State.TimeLeap);
        harness.Frame(7); Assert.False(game.State.TimeLeap);
        harness.Frame(); Assert.True(game.State.TimeLeap); Assert.Equal(6, game.CampaignPhase);
        harness.Frame(52); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.True(game.Campaign.IsCompleted("scene")); Assert.False(game.Campaign.IsCompleted("l_m1"));
        Assert.Equal(8, game.CampaignPhase); Assert.False(game.State.TimeLeap);
        Assert.Equal(123, game.Campaign.Gold); Assert.Equal(roster, game.Records.Values.ToArray()); Assert.Null(game.LevelResult);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => !c.World.TimeLeap && !CutscenePresentation.Cinematic(c.World))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrbitAngleReachesLateObserverAndGuestSkipEndsBothPlayersWithoutTimeLeap(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.State == Reclave.Protocol.SessionState.InGame)));
        var host = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var guest = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
        foreach (var actor in new[] { host, guest })
        { harness.World.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, -3)); }
        harness.Frame(100);
        var late = harness.Connect("late orbit observer"); harness.Load();
        Assert.True(harness.WaitFor(() => late.World[host.Index] is { } copy
            && System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(copy.State).CutsceneTiming == host.State.CutsceneTiming));
        Assert.True(host.State.CutsceneAngle > 0.49f); Assert.True(host.State.CutsceneAngle < 0.51f);
        Assert.True(harness.Clients[1].World.Controls.Add(ControlRecord.Command(ControlCommands.SkipInGameCutscene), out _));
        var keepAlive = ControlRecord.Move(Vector3.Zero); keepAlive.Time = 100;
        Assert.True(harness.Clients[1].World.Controls.Add(keepAlive, out _)); harness.Clients[1].SendControls();
        Assert.True(harness.WaitFor(() => harness.World.PlayerOf(1)!.Queue.Count > 0));
        for (var frame = 0; frame < 4 && guest.CutsceneSkipTick < 0; frame++) { harness.Frame(); }
        Assert.Equal(harness.World.Tick + 8, guest.CutsceneSkipTick);
        harness.Frame(7); Assert.False(game.State.TimeLeap);
        Assert.True((host.Core.Flags & CharacterFlags.CutsceneCamera) != 0);
        harness.Frame();
        Assert.True(harness.WaitFor(() => !CutscenePresentation.Cinematic(harness.Clients[0].World)
            && !CutscenePresentation.Cinematic(harness.Clients[1].World)));
        Assert.All(harness.Clients, c => Assert.False(c.World.TimeLeap));
        Assert.Equal(ObjectFlags.None, host.Core.Flags & (CharacterFlags.CutsceneCamera | CharacterFlags.Hidden | CharacterFlags.Immobile));
        Assert.Equal(ObjectFlags.None, guest.Core.Flags & (CharacterFlags.CutsceneCamera | CharacterFlags.Hidden | CharacterFlags.Immobile));
        Assert.Null(game.LevelResult);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GuestSkipIsSharedWithLateClientAndStopsWhenRequesterLeaves(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.State == Reclave.Protocol.SessionState.InGame)));
        harness.World.Create(TestWorld.Node("camera", ("CLASSNAME", "engine_path"), ("TARGETNAME", "camera"), ("ORIGIN", "80,0,50")));
        Assert.True(game.StartCutscene("camera", 20));
        var guest = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
        Assert.True(harness.Clients[1].World.Controls.Add(ControlRecord.Command(ControlCommands.SkipInGameCutscene), out _));
        var keepAlive = ControlRecord.Move(Vector3.Zero); keepAlive.Time = 100;
        Assert.True(harness.Clients[1].World.Controls.Add(keepAlive, out _));
        harness.Clients[1].SendControls();
        Assert.True(harness.WaitFor(() => harness.World.PlayerOf(1)!.Queue.Count > 0));
        for (var frame = 0; frame < 4 && guest.CutsceneSkipTick < 0; frame++) { harness.Frame(); }
        Assert.True(guest.CutsceneSkipTick == harness.World.Tick + 8, $"tick={harness.World.Tick};skip={guest.CutsceneSkipTick};player={guest.PlayerNumber};wait={guest.IsWaitingForPlace};dead={guest.IsDead};flags={guest.Core.Flags};queue={harness.World.PlayerOf(1)!.Queue.Count};clock={guest.State.Clock}");
        harness.Frame(8); Assert.True(game.State.TimeLeap);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.TimeLeap)));
        var late = harness.Connect("late"); harness.Load();
        Assert.True(harness.WaitFor(() => late.World.TimeLeap));
        Assert.True(CutscenePresentation.Cinematic(late.World));
        var gold = game.Campaign!.Gold;
        harness.Clients[1].Disconnect("leave during skip");
        Assert.True(harness.WaitFor(() => !game.Records.ContainsKey(1)));
        Assert.False(game.State.TimeLeap); Assert.Equal(gold, game.Campaign.Gold); Assert.Null(game.LevelResult);
        Assert.Equal(0u, game.State.FadeTo); harness.Frame();
        Assert.True(harness.WaitFor(() => !harness.Clients[0].World.TimeLeap && !late.World.TimeLeap));
    }

    [Theory]
    [InlineData(3, false, false)]  // The screen is still going dark: the camera has not begun.
    [InlineData(20, false, false)]
    [InlineData(20, true, false)]
    [InlineData(20, false, true)]
    public void ASceneEndsWithTheGuestItPlaysFor(int ticks, bool udp, bool hostToo)
    {
        // ReviewV11 W11-2: the record that ends the scene is for $activator. With his body gone it reached
        // nobody, and the NPCs stood still for the rest of the level.
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.State == Reclave.Protocol.SessionState.InGame)));
        harness.Frame(40); Assert.True((game.State.Color(harness.World.Tick) >> 24) < 200);
        var ai = Reclave.Game.Server.AI.AiWorld.Of(harness.World);
        var host = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var scene = harness.World.Create(TestWorld.Node("scene", ("CLASSNAME", "engine_path"), ("TARGETNAME", "scene"), ("ORIGIN", "80,0,50"),
            ("TIMEDMESSAGE0", "0;0x1008;$activator;0"), ("TIMEDMESSAGE1", "3;0x1009;$activator")));
        harness.World.Send(scene, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: game.Records[1].Object));
        if (hostToo) { SimpleMessage.Parse("0x1008;$activator;999").Send(harness.World, scene, host.Index); }
        harness.Frame(ticks); Assert.True(ai.ScriptOnly);

        harness.Clients[1].Disconnect("bye");
        Assert.True(harness.WaitFor(() => !game.Records.ContainsKey(1)));
        Assert.Equal(hostToo, ai.ScriptOnly);
        Assert.Equal(hostToo, (host.Core.Flags & CharacterFlags.CutsceneCamera) != 0);
        harness.Frame(80);
        Assert.Equal(0u, game.State.Color(harness.World.Tick) >> 24);
        Assert.Null(game.LevelResult);
        if (!hostToo) { return; }
        // The host's own scene went on, and its own record ends it.
        Assert.True(ai.ScriptOnly);
        SimpleMessage.Parse("0x1009;$activator").Send(harness.World, scene, host.Index);
        Assert.False(ai.ScriptOnly);
    }

    [Fact]
    public void NetworkClockRestartsAfterTimeLeapInsteadOfWaitingForSkippedSeconds()
    {
        using var harness = Create(); var game = StartMission(harness, 1);
        harness.Load();
        harness.World.Create(TestWorld.Node("camera", ("CLASSNAME", "engine_path"), ("TARGETNAME", "camera"), ("ORIGIN", "80,0,50")));
        Assert.True(game.StartCutscene("camera", 5, fadeSeconds: 0));
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        // ReviewV9 C9-5: the test shared one clock between both clients, started it only in the leap and
        // let a quarter of a second pass after it, so it passed with no restart at all. Each client has
        // its own clock now, running a tick a step before the leap; the whole leap takes one moment of
        // the host's time, as DesktopGame runs it.
        var clocks = harness.Clients.Select(_ => new Reclave.Engine.Client.NetworkClock { Now = 10 }).ToArray();
        for (var i = 0; i < 4; i++) { Step(TickTime.Seconds); }
        Assert.True(game.RequestCutsceneSkip(actor));
        for (var i = 0; i < 8; i++) { Step(TickTime.Seconds); }
        Assert.True(game.State.TimeLeap);
        var frames = 0;
        do
        {
            Step(0);
            Assert.True(++frames < 1000, "the leap does not end");
        }
        while (game.State.TimeLeap || harness.Clients.Any(client => client.World.TimeLeap));

        // Still no time has passed: only a clock started again lets the first update after the leap go.
        Step(0);
        Assert.All(harness.Clients, client =>
        {
            Assert.False(client.World.TimeLeap); Assert.Equal(0, client.QueuedUpdates);
            Assert.Equal(harness.World.Tick, client.World.ServerTick);
        });

        void Step(double seconds)
        {
            foreach (var clock in clocks) { clock.Now += seconds; }
            harness.Network.ReceiveAll();
            harness.World.Simulate();
            harness.Network.SendUpdates();
            for (var i = 0; i < clocks.Length; i++) { harness.Clients[i].ReceiveAll(clocks[i]); }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScoreboardSaveAndReplayKeepRosterAndRewardsAndRejectStaleOrGuestRequests(bool udp)
    {
        var directory = Path.Combine(Path.GetTempPath(), "enclave-result-save-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(directory);
            using var harness = Create(udp: udp); var game = StartMission(harness, 1);
            Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
            var path = game.CampaignSavePath = Path.Combine(directory, "result.save");
            var roster = game.Records.Values.ToArray();
            harness.World.Send(game.Index, new ObjectMessage(0x128, 1)); harness.Frame(26);
            Assert.Equal(10, game.CampaignPhase); var gold = game.Campaign!.Gold;
            Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 1, Data: "campaign_savegame 1 1")));
            Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: "campaign_savegame 2 1")));
            Assert.False(File.Exists(path));
            harness.Clients[0].GameCommand("campaign_savegame 1 1");
            Assert.True(harness.WaitFor(() => harness.World.PlayerOf(0)!.Registry.Get(0, "CAMPAIGNACTIONREPLY") == "save 1 1 1")); harness.Frame(4);
            Assert.True(harness.WaitFor(() => harness.Clients[0].World.Registry.Get(0, "CAMPAIGNACTIONREPLY") == "save 1 1 1"));
            var saved = new CampaignProgress(CampaignTests.Definition(), CampaignSave.Load(path));
            Assert.Equal(gold, saved.Gold); Assert.True(saved.IsCompleted("l_m1"));
            File.Delete(path);
            Assert.Equal(1, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: "campaign_savegame 1 1")));
            Assert.False(File.Exists(path)); // Дубликат подтверждается без второй записи.
            Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: "gui_prev 10 1 1")));
            Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 1, Data: "gui_prev 10 1 2")));
            harness.Clients[0].GameCommand("gui_prev 10 1 2");
            Assert.True(harness.WaitFor(() => game.CampaignPhase == 12)); harness.Frame(4);
            Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.Registry.GetInt(0, "CAMPAIGNPHASE") == 12)));
            Assert.Equal(roster, game.Records.Values); Assert.Equal("l_m1", game.Campaign.LastChallenge);
            Assert.Equal(gold, new CampaignProgress(CampaignTests.Definition(), CampaignSave.Load(path)).Gold);
            Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load();
            Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); Assert.True(game.AdvanceCampaign(0, 9));
            Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
            Assert.All(roster, r => Assert.Equal("Character", harness.World[r.Object]!.ClassName));
            harness.World.Send(game.Index, new ObjectMessage(0x128, 1)); harness.Frame(26);
            Assert.Equal(gold, game.Campaign.Gold); Assert.Equal(10, game.CampaignPhase);
            Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: "gui_next 10 1 3")));
            Assert.Equal(10, game.CampaignPhase); // Пакет предыдущего результата не закрывает новый.
        }
        finally { if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedScoreboardWriteKeepsWindowAndCanRetryWhileNextDoesNotAutosaveAgain(bool udp)
    {
        var directory = Path.Combine(Path.GetTempPath(), "enclave-result-failure-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(directory);
            using var harness = Create(udp: udp); var game = StartMission(harness, 1);
            Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
            game.CampaignSavePath = directory; // Существующий каталог не может стать файлом сохранения.
            harness.World.Send(game.Index, new ObjectMessage(0x128, 1)); harness.Frame(26);
            harness.Clients[0].GameCommand("campaign_savegame 1 1");
            Assert.True(harness.WaitFor(() => harness.World.PlayerOf(0)!.Registry.Get(0, "CAMPAIGNACTIONREPLY") == "save 1 1 0")); harness.Frame(4);
            Assert.True(harness.WaitFor(() => harness.Clients[0].World.Registry.Get(0, "CAMPAIGNACTIONREPLY") == "save 1 1 0"));
            Assert.Equal(10, game.CampaignPhase); Assert.True(Directory.Exists(directory));
            Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: "campaign_savegame 1 -1")));
            game.CampaignSavePath = Path.Combine(directory, "retry.save");
            harness.Clients[0].GameCommand("campaign_savegame 1 2");
            Assert.True(harness.WaitFor(() => harness.World.PlayerOf(0)!.Registry.Get(0, "CAMPAIGNACTIONREPLY") == "save 1 2 1")); harness.Frame(4);
            Assert.True(harness.WaitFor(() => harness.Clients[0].World.Registry.Get(0, "CAMPAIGNACTIONREPLY") == "save 1 2 1"));
            Assert.Equal(game.Campaign!.Gold, new CampaignProgress(CampaignTests.Definition(), CampaignSave.Load(game.CampaignSavePath)).Gold);
            Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(ObjectMessages.ClientGameCommand, 0, Data: "campaign_savegame 01 1")));
            game.CampaignSavePath = directory;
            harness.Clients[0].GameCommand("gui_next 10 1 3");
            Assert.True(harness.WaitFor(() => game.CampaignPhase == 5)); harness.Frame(4); harness.Load();
            Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.Registry.GetInt(0, "CAMPAIGNPHASE") == 5)));
            Assert.Equal(5, game.CampaignPhase); Assert.True(Directory.Exists(directory));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(directory)!, Path.GetFileName(directory) + ".*.tmp"));
        }
        finally { if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckpointPlacesBothHeroesNearThePointWithoutLeavingSecondAtDeathLocation(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var references = actors.Select(actor => harness.World.Reference(actor.Index)).ToArray();
        var inventories = actors.Select(actor => actor.Rpg).ToArray();
        var oldSecond = actors[1].Core.Position;
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 10;
        foreach (var actor in actors) { harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 10)); }
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actors[0].Index));
        Assert.True(checkpoint.IsActive);
        actors[0].Die(-1, DamageType.None);
        Assert.Equal(new Vector3(40, 0, 1), actors[0].Core.Position);
        Assert.False(harness.World.Physics.Place(actors[1].Index, harness.World.WorldMatrix(actors[0].Index)));
        actors[1].Die(-1, DamageType.None);
        Assert.NotEqual(oldSecond, actors[1].Core.Position);
        Assert.NotEqual(actors[0].Core.Position, actors[1].Core.Position);
        for (var slot = 0; slot < actors.Length; slot++)
        {
            Assert.Equal(references[slot], harness.World.Reference(actors[slot].Index));
            Assert.Same(inventories[slot], actors[slot].Rpg);
            Assert.False(actors[slot].IsDead); Assert.False(actors[slot].IsWaitingForPlace);
            Assert.Equal(-10, actors[slot].Coins); Assert.True(actors[slot].IsImmune);
            Assert.InRange(Vector3.Distance(actors[slot].Core.Position, new Vector3(40, 0, 1)), 0, 128);
            Assert.True(harness.World.Physics.Place(actors[slot].Index, harness.World.WorldMatrix(actors[slot].Index)));
            Assert.Equal(ObjectReference.None, game.Records[slot].Checkpoint);
        }
        harness.Frame(4); Assert.Equal(2, game.CampaignPhase);
        Assert.True(harness.WaitFor(() => actors.Select((actor, slot) =>
            harness.Clients[slot].World[actor.Index] is { } copy
            && System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(copy.State).PlacementRevision == actor.State.PlacementRevision
            && Vector3.Distance(copy.WorldMatrix.Translation, actor.Core.Position) < 0.05f).All(v => v)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockedCheckpointWaitsWithoutDoubleChargeAndProtectsTheActualAppearance(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var body = harness.World.Reference(actor.Index); var rpg = actor.Rpg;
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 10; harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.True(checkpoint.IsActive);
        foreach (var record in game.Records.Values)
        {
            var above = harness.World.WorldMatrix(record.Object); above.Translation += new Vector3(0, 0, 80);
            Assert.True(harness.World.Physics.Place(record.Object, above));
        }
        var blocker = harness.World.Create("Model", Matrix4x4.CreateTranslation(0, 0, 1));
        var solid = PhysicsState.Default;
        solid.SetPrimitive(PrimitiveType.Box, new Vector3(99, 99, 32), new Vector3(0, 0, 32));
        solid.Flags = PhysicsFlags.Offset; solid.Collision = CollisionFlags.PhysModel | CollisionFlags.PhysObject;
        solid.Intersection = CollisionFlags.World;
        Assert.True(harness.World.Physics.SetPhysics(blocker, solid));
        var revision = actor.State.PlacementRevision;
        actor.Die(-1, DamageType.None);
        Assert.True(actor.IsWaitingForPlace); Assert.False(actor.IsDead); Assert.True(actor.IsImmune);
        Assert.Equal(0, actor.Coins); Assert.Equal(ObjectReference.None, game.Records[0].Checkpoint);
        Assert.NotEqual(revision, actor.State.PlacementRevision);
        harness.Frame(8);
        Assert.True(actor.IsWaitingForPlace); Assert.True(actor.IsImmune); Assert.Equal(0, actor.Coins);
        Assert.Equal(body, harness.World.Reference(actor.Index)); Assert.Same(rpg, actor.Rpg);
        harness.World.Destroy(blocker); harness.Frame();
        Assert.False(actor.IsWaitingForPlace); Assert.True(actor.IsImmune); Assert.False(actor.IsDead);
        Assert.InRange(Vector3.Distance(actor.Core.Position, new Vector3(40, 0, 1)), 0, 1);
        Assert.True(harness.World.Physics.Place(actor.Index, harness.World.WorldMatrix(actor.Index)));
        Assert.Equal(body, harness.World.Reference(actor.Index)); Assert.Same(rpg, actor.Rpg); Assert.Equal(0, actor.Coins);
        harness.Frame(2); Assert.True(actor.IsImmune);
        harness.Frame(); Assert.False(actor.IsImmune); Assert.Equal(2, game.CampaignPhase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SenderlessImpulseUsesTheLivingPartyPurse(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var probe = Assert.IsType<ProbeObject>(harness.World[harness.World.Create(TestWorld.Node("effect",
            ("CLASSNAME", "Probe"), ("TARGETNAME", "effect")))]);
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0"),
            ("MSG_NOGOLD0", "0x35;effect;0;refused"), ("MSG_ACTIVATE0", "0x35;effect;0;active")))]);
        game.State.CoinLimit = 100;
        Assert.Equal(0, actors[0].Coins); Assert.Equal(0, actors[1].Coins);
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        // A broke party blocks the gate with a single refusal to the first living hero.
        Assert.False(checkpoint.IsActive);
        Assert.All(game.Records.Values, r => Assert.Equal(ObjectReference.None, r.Checkpoint));
        Assert.Single(probe.Messages, message => message.Code == 0x35);
        // Slot order does not matter: coins on the second hero alone open the gate for everyone.
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Assert.True(checkpoint.IsActive);
        // ReviewV6 #285 (#235 rest): Assert.All over an empty Records would pass
        // without checking anything.
        Assert.Equal(2, game.Records.Count);
        Assert.All(game.Records.Values, r => Assert.NotEqual(ObjectReference.None, r.Checkpoint));
        Assert.Equal(2, probe.Messages.Count(message => message.Code == 0x35));
        Assert.Equal(10, actors[0].Coins); Assert.Equal(10, actors[1].Coins);
        // Split purse: 4 + 10 opens a gate of 12 that neither hero could open alone.
        var split = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("split",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "12"), ("ORIGIN", "80,0,0"),
            ("MSG_ACTIVATE0", "0x35;effect;0;active")))]);
        harness.World.Send(actors[0].Index, new ObjectMessage(GameMessages.AddCoins, 4));
        harness.World.Send(split.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Assert.True(split.IsActive);
        // ReviewV6 #285 (#235 rest): Assert.All over an empty Records would pass
        // without checking anything.
        Assert.Equal(2, game.Records.Count);
        Assert.All(game.Records.Values, r => Assert.NotEqual(ObjectReference.None, r.Checkpoint));
        // One activation message per checkpoint for the party, not one per hero; coins are paid at revival.
        Assert.Equal(3, probe.Messages.Count(message => message.Code == 0x35));
        Assert.Equal(14, actors[0].Coins); Assert.Equal(14, actors[1].Coins);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RespawnMidDrinkFinishesWithShieldInHand(bool udp)
    {
        // ReviewV5 #255: a checkpoint cuts the drink short - the ending still runs:
        // the last worn potion gives way to the shield instead of leaving the bottle
        // in hand with no block.
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("item_shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"), ("MODEL", @"weapons\shield")),
            TestWorld.Node("item_potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"), ("FLAGS", "forceselected"),
                ("MODEL", @"world\potion"), ("NUMITEMS", "1"), ("POTION_HEALTH", "20")),
        ]));
        var shield = Assert.IsType<RpgShield>(factory.Create("item_shield_test"));
        var potion = Assert.IsType<RpgPotion>(factory.Create("item_potion_test"));
        actor.Rpg.GiveItem(shield);
        actor.Rpg.GiveItem(potion);
        actor.Rpg.Attribute("maxhealth").Current = 100;
        actor.Rpg.Attribute("health").Current = 50;
        Assert.True(actor.Rpg.Select(1, potion.ItemType, forced: true));
        harness.Frame(8);
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.True(checkpoint.IsActive);
        actor.State.Buttons = ControlButtons.Attack2;
        harness.Frame();
        var bottle = harness.World.Resources.Model(@"world\potion");
        Assert.Equal(bottle, actor.State.ShieldModel);
        actor.Die(-1, DamageType.None);
        Assert.False(actor.IsDead);
        Assert.Equal(harness.World.Resources.Model(@"weapons\shield"), actor.State.ShieldModel);
        Assert.Same(shield, actor.Rpg.Inventories[1].Equipped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RespawnMidDrinkWithPotionsLeftKeepsTheRest(bool udp)
    {
        // ReviewV6 #285 (G6-5): with potions remaining, the respawn ending still
        // swaps the bottle for the shield - and the rest of the stack stays.
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("item_shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"), ("MODEL", @"weapons\shield")),
            TestWorld.Node("item_potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"), ("FLAGS", "forceselected"),
                ("MODEL", @"world\potion"), ("NUMITEMS", "2"), ("POTION_HEALTH", "20")),
        ]));
        var shield = Assert.IsType<RpgShield>(factory.Create("item_shield_test"));
        var potion = Assert.IsType<RpgPotion>(factory.Create("item_potion_test"));
        actor.Rpg.GiveItem(shield);
        actor.Rpg.GiveItem(potion);
        actor.Rpg.Attribute("maxhealth").Current = 100;
        actor.Rpg.Attribute("health").Current = 50;
        Assert.True(actor.Rpg.Select(1, potion.ItemType, forced: true));
        harness.Frame(8);
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.True(checkpoint.IsActive);
        actor.State.Buttons = ControlButtons.Attack2;
        harness.Frame();
        Assert.Equal(harness.World.Resources.Model(@"world\potion"), actor.State.ShieldModel);
        actor.Die(-1, DamageType.None);
        Assert.False(actor.IsDead);
        Assert.Same(shield, actor.Rpg.Inventories[1].Equipped);
        Assert.Equal(1, potion.NumItems);
        Assert.Contains(potion, actor.Rpg.Inventories[1].Items);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RespawnDuringHotkeyRestoreClearsTheDrink(bool udp)
    {
        // ReviewV6 #285 (G6-5): a hotkey drink (potion never equipped) reaches the
        // restore stage with the shield coming back; a respawn there must end the
        // drink instead of letting it run on after revival.
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("item_shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"), ("MODEL", @"weapons\shield")),
            TestWorld.Node("item_potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"), ("FLAGS", "forceselected"),
                ("MODEL", @"world\potion"), ("NUMITEMS", "1"), ("POTION_HEALTH", "20")),
        ]));
        var shield = Assert.IsType<RpgShield>(factory.Create("item_shield_test"));
        var potion = Assert.IsType<RpgPotion>(factory.Create("item_potion_test"));
        actor.Rpg.GiveItem(shield);
        actor.Rpg.GiveItem(potion);
        actor.Rpg.Attribute("maxhealth").Current = 100;
        actor.Rpg.Attribute("health").Current = 50;
        Assert.True(actor.Rpg.Select(1, shield.ItemType, forced: true));
        harness.Frame(8);
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.True(checkpoint.IsActive);
        Assert.True(actor.ProcessControl(new ControlRecord(ControlType.ActivateItem, "0x106"u8.ToArray())));
        var stage = typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.PotionStage,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        for (var i = 0; i < 60 && (int)stage.GetValue(actor)! != 3; i++) { harness.Frame(); }
        Assert.Equal(3, (int)stage.GetValue(actor)!);
        actor.Die(-1, DamageType.None);
        Assert.False(actor.IsDead);
        var use = typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.PotionUse,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Null(use.GetValue(actor));
        Assert.Same(shield, actor.Rpg.Inventories[1].Equipped);
        // ReviewV7 G7-3: without the Equip in FinishPotionUse the model stays the
        // potion's (11), not the shield's (8).
        Assert.Equal(harness.World.Resources.Model(@"weapons\shield"), actor.State.ShieldModel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SenderlessDeactivationKeepsTheActivatorKnown(bool udp)
    {
        // ReviewV5 #262 (W5-5): 1006E760 turns a 0 sender into player 0, so the
        // $activator record in MSG_DEACTIVATE is delivered instead of dropped as
        // "Activator not known".
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var log = new List<string>(); harness.World.Log = log.Add;
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0"),
            ("MSG_DEACTIVATE0", "0x35;$activator;0;bye")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Assert.True(checkpoint.IsActive);
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 0, Sender: 0));
        Assert.False(checkpoint.IsActive);
        Assert.DoesNotContain(log, line => line.Contains("Activator not known"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeroPaysTheCheckpointFromTheSharedPurse(bool udp)
    {
        // ReviewV4 #235 (W5-3) + decision 27: the revival charges the party's
        // shared gold, whoever earned it - no hero has a purse of his own.
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Assert.True(checkpoint.IsActive);
        actors[0].Die(-1, DamageType.None);
        Assert.False(actors[0].IsDead);
        Assert.Equal(0, actors[0].Coins);
        Assert.Equal(0, actors[1].Coins);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptySharedPurseBlocksTheScriptedGate(bool udp)
    {
        // Decision 27 (was ReviewV6 #276's per-hero debt): the gate reads the one
        // shared purse - once a revival has emptied it, nobody opens the next gate
        // until the party earns again.
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var first = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(first.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Assert.True(first.IsActive);
        actors[0].Die(-1, DamageType.None);
        Assert.Equal(0, actors[0].Coins);
        var second = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("second",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "80,0,0")))]);
        harness.World.Send(second.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Assert.False(second.IsActive);
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(second.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Assert.True(second.IsActive);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedPurseIsTheMissionTotal(bool udp)
    {
        // Decision 27 (supersedes ReviewV7 W7-4): one shared purse during play is
        // also the mission total - counted once, not summed over heroes.
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 100;
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Assert.True(checkpoint.IsActive);
        actors[0].Die(-1, DamageType.None);
        Assert.Equal(0, actors[0].Coins);
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 40));
        Assert.Equal(40, actors[0].Coins);
        Assert.Equal(40, actors[1].Coins);
        harness.World.Send(game.Index, new ObjectMessage(0x128, 1)); harness.Frame(22);
        Assert.Equal(40, game.Campaign!.Result("l_m1").Best);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedGoldShowsOnEveryHero(bool udp)
    {
        // Decision 27: a pickup by one hero is every hero's gold - server purse,
        // both HUD values, and both clients' copies agree.
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        game.State.CoinLimit = 100;
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        Assert.All(actors, actor => Assert.Equal(10, actor.Coins));
        Assert.All(actors, actor => Assert.Equal(10, actor.State.HudCoins));
        harness.Frame(30);
        Assert.True(harness.WaitFor(() => actors.All(actor => harness.Clients[Array.IndexOf(actors, actor)].World[actor.Index] is { } copy
            && System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(copy.State).HudCoins == 10)));
        harness.World.Send(actors[0].Index, new ObjectMessage(GameMessages.AddCoins, -4));
        Assert.All(actors, actor => Assert.Equal(6, actor.Coins));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnresolvedSenderImpulseIsIgnored(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var probe = Assert.IsType<ProbeObject>(harness.World[harness.World.Create(TestWorld.Node("effect",
            ("CLASSNAME", "Probe"), ("TARGETNAME", "effect")))]);
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0"),
            ("MSG_NOGOLD0", "0x35;effect;0;refused"), ("MSG_ACTIVATE0", "0x35;effect;0;active")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actors[1].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        // The unresolved sender (default -1) is a no-op like the original, even with a rich party.
        // A scripted sender arrives as 0, not -1 (ReviewV5 #252): see the Scripted* tests below.
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        Assert.False(checkpoint.IsActive);
        Assert.All(game.Records.Values, r => Assert.Equal(ObjectReference.None, r.Checkpoint));
        Assert.Empty(probe.Messages);
        Assert.Equal(10, actors[0].Coins); Assert.Equal(10, actors[1].Coins);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public void ScriptedPathImpulseActivatesCheckpoint(bool udp, int clients)
    {
        // ReviewV5 #252 (W5-1): an ENGINE_PATH on AutoStart never takes an impulse, so the
        // original leaves its activator 0 (100181A0) and 1006E760 turns 0 into player 0.
        // The timeline's 0x110 must open the checkpoint for the party, solo and coop alike.
        using var harness = Create(udp: udp, clients: clients);
        var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        Assert.Equal(clients, actors.Length);
        var probe = Assert.IsType<ProbeObject>(harness.World[harness.World.Create(TestWorld.Node("effect",
            ("CLASSNAME", "Probe"), ("TARGETNAME", "effect")))]);
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("cptrg",
            ("CLASSNAME", "Trigger_Checkpoint"), ("TARGETNAME", "cptrg"), ("COST", "10"), ("ORIGIN", "40,0,0"),
            ("MSG_ACTIVATE0", "0x35;effect;0;active")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actors[0].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Create(TestWorld.Node("path",
            ("CLASSNAME", "Attach"), ("TARGETNAME", "path"), ("ORIGIN", "0,0,50"), ("FLAGS", "autostart"),
            ("TIMEDMESSAGE", "0.2;0x110;cptrg;1")));
        harness.Frame(30);
        Assert.True(checkpoint.IsActive);
        // ReviewV6 #285 (#235 rest): Assert.All over an empty Records would pass
        // without checking anything.
        Assert.Equal(clients, game.Records.Count);
        Assert.All(game.Records.Values, r => Assert.NotEqual(ObjectReference.None, r.Checkpoint));
        Assert.Contains(probe.Messages, message => message.Code == 0x35);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChainedScriptedImpulseActivatesCheckpoint(bool udp)
    {
        // ReviewV5 #252 (W5-1): a path started by another scripted path (the ch_cam case:
        // no player anywhere in the chain) still carries the original 0, so its own
        // TIMEDMESSAGE 0x110 opens the checkpoint.
        using var harness = Create(udp: udp);
        var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("cptrg",
            ("CLASSNAME", "Trigger_Checkpoint"), ("TARGETNAME", "cptrg"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actors[0].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Create(TestWorld.Node("cam",
            ("CLASSNAME", "Attach"), ("TARGETNAME", "cam"), ("ORIGIN", "0,0,50"),
            ("TIMEDMESSAGE", "0.2;0x110;cptrg;1")));
        harness.World.Create(TestWorld.Node("path",
            ("CLASSNAME", "Attach"), ("TARGETNAME", "path"), ("ORIGIN", "0,0,50"), ("FLAGS", "autostart"),
            ("TIMEDMESSAGE", "0.2;0x110;cam;1")));
        harness.Frame(30);
        Assert.True(checkpoint.IsActive);
        // ReviewV6 #285 (#235 rest): Assert.All over an empty Records would pass
        // without checking anything.
        Assert.Equal(2, game.Records.Count);
        Assert.All(game.Records.Values, r => Assert.NotEqual(ObjectReference.None, r.Checkpoint));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RelayedScriptedImpulseActivatesCheckpoint(bool udp)
    {
        // ReviewV5 #252 (W5-1): a trigger_ext fired by a scripted path stores the original 0
        // and its delayed 0x110 opens the checkpoint once the delay runs out.
        using var harness = Create(udp: udp);
        var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("cptrg",
            ("CLASSNAME", "Trigger_Checkpoint"), ("TARGETNAME", "cptrg"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 10;
        harness.World.Send(actors[0].Index, new ObjectMessage(GameMessages.AddCoins, 10));
        harness.World.Create(TestWorld.Node("relay",
            ("CLASSNAME", "Trigger_Ext"), ("TARGETNAME", "relay"), ("DELAY", "0.1"),
            ("MESSAGE_DELAYED", "0x110;cptrg;1")));
        harness.World.Create(TestWorld.Node("path",
            ("CLASSNAME", "Attach"), ("TARGETNAME", "path"), ("ORIGIN", "0,0,50"), ("FLAGS", "autostart"),
            ("TIMEDMESSAGE", "0.2;0x110;relay;1")));
        harness.Frame(30);
        Assert.True(checkpoint.IsActive);
        // ReviewV6 #285 (#235 rest): Assert.All over an empty Records would pass
        // without checking anything.
        Assert.Equal(2, game.Records.Count);
        Assert.All(game.Records.Values, r => Assert.NotEqual(ObjectReference.None, r.Checkpoint));
    }


    [Theory]
    [InlineData(false, 1, 10)]
    [InlineData(true, 1, 10)]
    [InlineData(false, 2, 12)]
    [InlineData(true, 2, 12)]
    public void ResultCleanupKeepsPlayerPhysicsBodiesAndClientsButDeletesMissionObjects(bool udp, int result, int phase)
    {
        using var harness = Create(cameras: true, udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading && game.Records.Values.All(r => harness.World[r.Object] is CharacterObject)));
        var actors = game.Records.Values.Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var bodies = actors.Select(a => harness.World.Reference(a.Index)).ToArray();
        var camera = harness.World.FindRandom("intermission")!;
        var cameraReference = harness.World.Reference(camera.Index);
        var cameraMatrix = harness.World.WorldMatrix(camera.Index);
        var carrier = harness.World.Create("Null", Matrix4x4.CreateTranslation(10, 20, 30));
        var attachment = harness.World.Create("Null", Matrix4x4.Identity);
        harness.World.SetParent(actors[0].Index, carrier);
        var position = harness.World.WorldMatrix(actors[0].Index);
        harness.World.SetParent(attachment, actors[0].Index);
        var retained = harness.World.Create("Null", Matrix4x4.Identity);
        harness.World[retained]!.Core.Collision |= CollisionFlags.Player;
        var retainedReference = harness.World.Reference(retained);
        var checkpoint = harness.World.Create(TestWorld.Node("checkpoint", ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "0")));
        harness.World.Send(checkpoint, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actors[0].Index));
        Assert.NotEqual(ObjectReference.None, game.Records[0].Checkpoint);
        Assert.Equal(1, harness.World.Send(game.Index, new ObjectMessage(0x128, result)));
        harness.Frame(26);
        Assert.Equal(phase, game.CampaignPhase);
        Assert.Same(game, harness.World[ServerWorld.GameObjectIndex]);
        Assert.Equal(bodies, game.Records.Values.Select(r => harness.World.Reference(r.Object)));
        Assert.All(actors, a => Assert.NotEqual(ObjectFlags.None, a.Core.Flags & CharacterFlags.Immobile));
        Assert.Equal(0, actors[0].Core.Parent); Assert.Equal(position, harness.World.WorldMatrix(actors[0].Index));
        Assert.Equal(retainedReference.Index, harness.World.Resolve(retainedReference));
        Assert.Equal(-1, harness.World.Resolve(cameraReference));
        Assert.All(game.Records.Values, r => Assert.Equal(ObjectReference.None, r.Checkpoint));
        Assert.DoesNotContain(harness.World.Objects, o => !o.IsDestroyed && o.Index != game.Index
            && !o.ClassName.Equals("WorldSpawn", StringComparison.OrdinalIgnoreCase) && (o.Core.Collision & CollisionFlags.Player) == 0);
        AssertWindowCamera(harness, phase, null, phase == 10 ? cameraMatrix : null);
    }

    [Fact]
    public void SpectatorClassesUseOriginalPhysicsAndIntermissionFlagsWithoutHeroEquipment()
    {
        using var harness = Create(); harness.Load();
        foreach (var name in new[] { "Spectator", "SpectatorIntermission" })
        {
            var index = harness.World.Create(name, Matrix4x4.Identity, parameters: [0]);
            var spectator = Assert.IsType<CharacterObject>(harness.World[index]);
            Assert.Equal(CollisionFlags.WorldTeleport, spectator.Core.Collision);
            Assert.Equal(CollisionFlags.World, spectator.Core.Intersection);
            Assert.Equal(CharacterFlags.Noclip | CharacterFlags.Spectator, spectator.Core.Flags & CharacterFlags.TypeBits);
            Assert.Equal(name == "SpectatorIntermission" ? CharacterFlags.Hidden | CharacterFlags.Immobile : ObjectFlags.None,
                spectator.Core.Flags & (CharacterFlags.Hidden | CharacterFlags.Immobile));
            Assert.False(spectator.IsWaitingForPlace);
            Assert.All(spectator.Rpg.Inventories, inventory => Assert.Empty(inventory.Items));
            harness.World.Destroy(index);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClientEnteringDuringResultFadeGetsNewSpectatorAfterCleanup(bool udp)
    {
        using var harness = Create(cameras: true, udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        var camera = harness.World.WorldMatrix(harness.World.FindRandom("intermission")!.Index);
        harness.World.Send(game.Index, new ObjectMessage(0x128, 1));
        var late = harness.Connect("during-fade"); harness.Load();
        Assert.True(harness.WaitFor(() => harness.World[game.Records.GetValueOrDefault(2)?.Object ?? 0] is CharacterObject));
        var before = harness.World.Reference(game.Records[2].Object);
        Assert.Equal("Spectator", harness.World[before.Index]!.ClassName);
        harness.Frame(26);
        Assert.Equal(-1, harness.World.Resolve(before));
        Assert.Equal("Spectator", harness.World[game.Records[2].Object]!.ClassName);
        Assert.Equal(3, game.Records.Count);
        AssertWindowCamera(harness, 10, null, camera);
        Assert.True(late.World.TryGetCamera(out var end)); Assert.Equal(camera, end.Matrix);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuitResultReturnsSameGameAndClientRosterToMapWithIntermissionSpectators(bool udp)
    {
        using var harness = Create(cameras: true, udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        var oldWorld = harness.World.WorldNumber;
        var roster = game.Records.Values.ToArray();
        var gold = game.Campaign!.Gold;
        Assert.Equal(1, harness.World.Send(game.Index, new ObjectMessage(0x128, 4)));
        harness.Frame(26); harness.Load();
        AssertWindowCamera(harness, 5, "map");
        Assert.NotEqual(oldWorld, harness.World.WorldNumber); Assert.Equal("Campaign", harness.World.WorldName);
        Assert.Same(game, harness.World[ServerWorld.GameObjectIndex]);
        Assert.Equal(roster, game.Records.Values); Assert.Equal(gold, game.Campaign.Gold);
        Assert.All(roster, r => Assert.Equal("SpectatorIntermission", harness.World[r.Object]!.ClassName));
        Assert.All(harness.Clients, c => Assert.Null(c.World.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResultPagesReplicateAwardsToBothClientsAndLateJoinerWithoutReawarding(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading && harness.World[game.Records[0].Object] is CharacterObject));
        game.State.CoinLimit = 100;
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 50));
        harness.World.Send(game.Index, new ObjectMessage(0x129, 0));
        Assert.Equal(1, harness.World.Send(game.Index, new ObjectMessage(0x128, 1)));
        harness.Frame(26);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD") is not null)));
        foreach (var client in harness.Clients)
        {
            var board = client.World.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")!;
            Assert.Equal("1", board.GetValue("SCOREBOARDMODE")); Assert.Equal("1", board.GetValue("SAVE"));
            var pages = board.FindAll("PAGE").ToArray();
            Assert.Equal<string>(["0", "1", "3", "2", "1", "4"], pages.Select(p => p.GetValue("TYPE")!));
            Assert.Equal("§LGAME_CAMP_AWARDPOOLGOLD§p050§pq", pages[0].GetValue("TEXT1"));
            Assert.Equal("§LGAME_CAMP_MISSIONNAME§p0§LCHALLENGE_l_m2§pq", pages[1].GetValue("TEXT1"));
            Assert.Equal("§LCHAR_archer", pages[2].GetValue("TEXT1"));
            Assert.Equal("§LITEMNAME_SWORD", pages[3].GetValue("TEXT1"));
            foreach (var page in pages.Where(p => p.GetValue("TYPE") is "2" or "3"))
            {
                Assert.Equal(@"Main\Default", page.GetValue("ANIM"));
                Assert.Equal("0", page.GetValue("ANIM_SEQ"));
                var resource = int.Parse(page.GetValue("RES_ANIM")!, System.Globalization.CultureInfo.InvariantCulture);
                Assert.Equal(@"ANM:Main\Default", client.World.Resources.NameOf(resource));
            }
        }
        var late = harness.Connect("late"); harness.Load(); harness.Frame(4);
        Assert.True(harness.WaitFor(() => late.World.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")?.FindAll("PAGE").Count() == 6));
        var gold = game.Campaign!.Gold;
        Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(0x128, 1)));
        harness.Frame(24); Assert.Equal(gold, game.Campaign.Gold);
        Assert.True(game.AdvanceCampaign(0, 10)); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD") is null)));
    }

    [Fact]
    public void LevelSettingsForwardToGameReplaceWavesAndDoNotLeakAcrossWorlds()
    {
        using var harness = Create(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        var settings = harness.World.Create(TestWorld.Node("settings", ("CLASSNAME", "Game_Settings"),
            ("SURVIVAL_ENEMIES", "enemy_a+enemy_b; enemy_c,enemy_d+enemy_e"), ("GAME_DAMAGEINDICATION", "0")));
        Assert.IsType<GameSettingsObject>(harness.World[settings]);
        Assert.False(game.DamageIndication);
        Assert.Equal<string>(["enemy_a+enemy_b", "enemy_c", "enemy_d+enemy_e"], game.SurvivalWaves);
        Assert.True(ServerWorld.EvalKey(harness.World[settings]!, new RegistryNode("SURVIVAL_ENEMIES", "enemy_f")));
        Assert.Equal<string>(["enemy_f"], game.SurvivalWaves);
        harness.World.ChangeWorld("Dungeon", []);
        Assert.Same(game, harness.World[ServerWorld.GameObjectIndex]);
        Assert.Empty(game.SurvivalWaves);
    }

    [Fact]
    public void IntermissionPointsKeepTeamDefaultsAndClassSelectionIncludesEveryLivePoint()
    {
        using var harness = Create(); harness.Load();
        Assert.Null(harness.World.FindRandomByClass("Info_Intermission"));
        var first = harness.World.Create(TestWorld.Node("first", ("CLASSNAME", "Info_Intermission"), ("CLIENTFLAGS", "4")));
        var second = harness.World.Create(TestWorld.Node("second", ("CLASSNAME", "Info_Intermission"), ("TEAM", "7")));
        Assert.Equal(-1, harness.World[first]!.Core.Data0);
        Assert.Equal(7, harness.World[second]!.Core.Data0);
        Assert.Equal(ObjectFlags.None, harness.World[first]!.Core.Flags & (ObjectFlags.NoRefresh | ObjectFlags.NoUpdate));
        Assert.Equal(ObjectFlags.NoRefresh, harness.World[second]!.Core.Flags & (ObjectFlags.NoRefresh | ObjectFlags.NoUpdate));
        var chosen = Enumerable.Range(0, 100).Select(_ => harness.World.FindRandomByClass("info_intermission")!.Index).ToHashSet();
        Assert.Equal(2, chosen.Count); Assert.Contains(first, chosen); Assert.Contains(second, chosen);
        harness.World.Destroy(first);
        Assert.Equal(second, harness.World.FindRandomByClass("INFO_INTERMISSION")!.Index);
        harness.World.Destroy(second);
        Assert.Null(harness.World.FindRandomByClass("Info_Intermission"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WindowCamerasFollowCampaignPhasesAndReachLateClientWithoutCinematicBorders(bool udp)
    {
        using var harness = Create(cameras: true, udp: udp); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignTests.Definition(), "light", 1); harness.Frame(0); harness.Load();
        AssertWindowCamera(harness, 5, "map");
        Assert.True(game.StartCutscene("player1", 1, 0)); harness.Frame(4);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.TryGetCamera(out var camera)
            && camera.Matrix.Translation == harness.World.WorldMatrix(harness.World.FindRandom("player1")!.Index).Translation
            && CutscenePresentation.Cinematic(c.World))));
        harness.Frame(20); AssertWindowCamera(harness, 5, "map");
        Assert.True(game.SelectCampaignChallenge(0, "l_m1")); harness.Frame(0); harness.Load();
        AssertWindowCamera(harness, 8, "player1");
        Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(1, 8));
        AssertWindowCamera(harness, 12, null);
        Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load();
        AssertWindowCamera(harness, 9, null);
        Assert.All(game.Records.Values, r => Assert.Equal("Spectator", harness.World[r.Object]!.ClassName));
        Assert.True(game.AdvanceCampaign(0, 9)); AssertWindowCamera(harness, 2, null);
        Assert.All(game.Records.Values, r => Assert.Equal("Character", harness.World[r.Object]!.ClassName));
        var point = Assert.IsType<IntermissionObject>(harness.World.FindRandom("intermission"));
        var resultCamera = harness.World.WorldMatrix(point.Index);
        var pointReference = harness.World.Reference(point.Index);
        Assert.Equal(1, harness.World.Send(game.Index, new ObjectMessage(0x128, 1)));
        harness.Frame(22); AssertWindowCamera(harness, 10, null, resultCamera);
        Assert.Equal(-1, harness.World.Resolve(pointReference));
        var late = harness.Connect("late"); harness.Load(); AssertWindowCamera(harness, 10, null, resultCamera);
        Assert.Equal("Spectator", harness.World[game.Records[2].Object]!.ClassName);
        Assert.False(Assert.IsType<CharacterObject>(harness.World[game.Records[2].Object]).IsWaitingForPlace);
        Assert.True(late.World.TryGetCamera(out var end));
        Assert.Equal(resultCamera, end.Matrix);
        Assert.True(game.AdvanceCampaign(0, 10)); harness.Frame(0); harness.Load();
        AssertWindowCamera(harness, 5, "map");
    }

    [Fact]
    public void SpectatorDoesNotPreventFailureWhenLastHeroDies()
    {
        using var harness = Create(); var game = StartMission(harness, 1);
        var hero = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var other = game.Records[1]; harness.World.Destroy(other.Object);
        var spectator = harness.World.Create("Spectator", Matrix4x4.Identity, parameters: [1]);
        other.Object = spectator; harness.World.SetPlayerObject(1, spectator);
        hero.Die(-1, DamageType.None); harness.Frame();
        Assert.Equal(-1, game.LevelResult); Assert.Equal(3, game.CampaignPhase);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void EitherHeroDeathReplicatesFailureAndDoesNotAwardVictory(bool udp, int deadPlayer)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var gold = game.Campaign!.Gold; game.State.CoinLimit = 50;
        harness.World.Send(actors[0].Index, new ObjectMessage(GameMessages.AddCoins, 7));
        actors[deadPlayer].Die(-1, DamageType.None); harness.Frame();
        Assert.True(actors[deadPlayer].IsDead); Assert.False(actors[1 - deadPlayer].IsDead);
        Assert.Equal(-1, game.LevelResult); Assert.Equal(3, game.CampaignPhase);
        Assert.True((actors[1 - deadPlayer].Core.Flags & CharacterFlags.Immobile) != 0);
        harness.Frame(22); Assert.Equal(10, game.CampaignPhase);
        harness.Frame(4);
        Assert.True(harness.WaitFor(() => harness.Clients.All(client => client.World.Registry.GetInt(0, "CAMPAIGNPHASE") == 10
            && client.World.Registry.GetInt(0, "CAMPAIGNRESULT") == -1)));
        Assert.All(harness.Clients, client =>
        {
            var board = client.World.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")!;
            Assert.Equal("0", board.GetValue("SCOREBOARDMODE"));
            Assert.Equal("§LGAME_CAMP_DIED", board.Find("PAGE")!.GetValue("TEXT0"));
        });
        Assert.Equal(gold, game.Campaign.Gold); Assert.False(game.Campaign.IsCompleted("l_m1"));
        Assert.Equal(0, game.Campaign.Result("l_m1").Best); Assert.Equal(50, game.Campaign.Result("l_m1").Maximum);
        Assert.True(game.AdvanceCampaign(0, 10)); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(5, game.CampaignPhase); Assert.Equal(gold, game.Campaign.Gold);
        Assert.Equal(2, game.Records.Count); Assert.False(game.Campaign.IsOpen("l_m2"));
    }

    [Fact]
    public void SavedWindowCameraRejectsMalformedAndNonFiniteMatrices()
    {
        var registry = new ClientRegistry(); var matrix = Matrix4x4.CreateRotationZ(0.3f) * Matrix4x4.CreateTranslation(1, 2, 3);
        registry.SetWindowCamera(matrix); Assert.True(registry.TryGetWindowCamera(out var restored)); Assert.Equal(matrix, restored);
        foreach (var value in new[] { "", "1 2 3", "NaN 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1", "1 0 0 0 0 1 0 0 0 0 1 0 Infinity 0 0 1" })
        { registry.Set(0, ClientRegistry.WindowCameraMatrix, value); Assert.False(registry.TryGetWindowCamera(out _)); }
        registry.SetWindowCamera(null); Assert.False(registry.TryGetWindowCamera(out _));
    }

    [Fact]
    public void WindowCameraFallsBackAfterTargetSlotIsReused()
    {
        using var harness = Create(cameras: true); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignTests.Definition(), "light", 1); harness.Frame(0); harness.Load();
        AssertWindowCamera(harness, 5, "map");
        var target = harness.World.FindRandom("map")!;
        var old = harness.World.Reference(target.Index); harness.World.Destroy(target.Index);
        var replacement = harness.World.Create(TestWorld.Node("replacement", ("CLASSNAME", "Info_Intermission"), ("ORIGIN", "700,800,900")));
        Assert.Equal(old.Index, replacement); Assert.NotEqual(old.Generation, harness.World[replacement]!.Generation);
        harness.Frame(4);
        Assert.All(harness.Clients, c =>
        {
            Assert.Equal(old.Generation, c.World.Registry.GetInt(0, ClientRegistry.WindowCameraGeneration));
            Assert.True(c.World.TryGetCamera(out var camera));
            Assert.NotEqual(harness.World.WorldMatrix(replacement), camera.Matrix);
        });
    }

    private static void AssertWindowCamera(Harness harness, int phase, string? name, Matrix4x4? saved = null)
    {
        // UDP может ещё доставлять новый мир, пока клиент сообщает InGame от предыдущего.
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        harness.Frame(4);
        var target = name is null ? null : harness.World.FindRandom(name);
        Assert.True(harness.WaitFor(() => harness.Clients.All(c =>
        {
            c.World.Fraction = 1;
            return c.World.Registry.GetInt(0, "CAMPAIGNPHASE") == phase
                && c.World.Registry.GetInt(0, ClientRegistry.WindowCameraTarget) == (target?.Index ?? 0)
                && c.World.Registry.GetInt(0, ClientRegistry.WindowCameraGeneration) == (target?.Generation ?? 0)
                && c.World.TryGetCamera(out var camera)
                && (target is null || camera.Matrix == harness.World.WorldMatrix(target.Index))
                && (saved is { } matrix ? c.World.Registry.TryGetWindowCamera(out var replicated) && replicated == matrix && camera.Matrix == matrix
                    : !c.World.Registry.TryGetWindowCamera(out _))
                && !CutscenePresentation.Cinematic(c.World);
        })));
    }

    [Fact]
    public void CutsceneCompletionRequiresCurrentSceneAndMinimumWatchTimeAndAcceptsGuest()
    {
        using var harness = Create(); harness.Load();
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges {
                *l_m1 { *TYPE mission *CUTSCENE_SELECT book,scene *CHARACTER paladin { *MAP Dungeon } }
                *book { *TYPE cutscene *CUTSCENE_STORYBOOKID std01 }
                *scene { *TYPE cutscene *MAP Intro *CUTSCENE_LENGTH 10 }
            }
            *newgame_light { *CAMPAIGN Light { *l_m1 } *GOLD 0 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """));
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "Light", 1); harness.Load(); harness.Frame(4);
        Assert.True(game.SelectCampaignChallenge(0, "l_m1")); harness.Frame(4);
        var scene = harness.Clients[0].World.Registry.GetInt(0, "CAMPAIGNSCENE");
        Assert.True(scene > 0);
        harness.Clients[0].GameCommand("cutscene_next " + scene); harness.Frame(0);
        Assert.False(game.Campaign!.IsCompleted("book"));
        harness.Frame(20);
        harness.Clients[0].GameCommand("cutscene_next " + (scene + 1)); harness.Frame(0);
        harness.Clients[0].GameCommand("gui_next 6"); harness.Frame(0);
        Assert.False(game.Campaign.IsCompleted("book"));
        harness.Clients[1].GameCommand("cutscene_next " + scene); harness.Frame(0); harness.Load(); harness.Frame(24);
        Assert.True(game.Campaign.IsCompleted("book")); Assert.Equal(6, game.CampaignPhase);
        Assert.Equal(scene + 1, harness.Clients[1].World.Registry.GetInt(0, "CAMPAIGNSCENE"));
        harness.Clients[0].GameCommand("cutscene_next " + scene); harness.Frame(0);
        Assert.False(game.Campaign.IsCompleted("scene"));
        harness.Clients[0].GameCommand("cutscene_next " + (scene + 1)); harness.Frame(0);
        Assert.False(game.Campaign.IsCompleted("scene"));
        harness.Frame(8); Assert.True(game.State.TimeLeap);
        for (var tick = 0; tick < 300 && game.CampaignPhase == 6; tick++) { harness.Frame(); }
        Assert.True(game.Campaign.IsCompleted("scene")); Assert.Equal(8, game.CampaignPhase);
    }

    [Fact]
    public void OnlyHostCanRestartOrReturnToMapAndNeitherActionAwardsGold()
    {
        using var harness = Create(); var game = StartMission(harness, 1);
        var gold = game.Campaign!.Gold;
        harness.Clients[1].GameCommand("endchallenge 2"); harness.Frame(0); Assert.Equal(2, game.CampaignPhase);
        harness.Clients[0].GameCommand("endchallenge 1"); harness.Frame(0); Assert.Equal(2, game.CampaignPhase);
        harness.Clients[0].GameCommand("endchallenge 2"); harness.Frame(0); Assert.Equal(3, game.CampaignPhase);
        harness.Frame(22); Assert.Equal(12, game.CampaignPhase); Assert.Equal(gold, game.Campaign.Gold);
        harness.Clients[0].GameCommand("gui_next 12"); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(9, game.CampaignPhase);
        harness.Clients[0].GameCommand("gui_next 9"); harness.Frame(0); Assert.Equal(2, game.CampaignPhase);
        Assert.Null(game.LevelResult);
        harness.Clients[0].GameCommand("endchallenge 4"); harness.Frame(0); harness.Frame(22); harness.Load(); harness.Frame(4);
        Assert.Equal(5, game.CampaignPhase); Assert.Equal("Campaign", harness.World.WorldName); Assert.Equal(gold, game.Campaign.Gold);
        Assert.False(game.Campaign.IsCompleted("l_m1"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyHostCanQuitToMenuAndItPreservesProgressWithoutRewards(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        var gold = game.Campaign!.Gold;
        harness.Clients[1].GameCommand("quitcampaign"); harness.Frame(0);
        Assert.Equal(2, game.CampaignPhase); Assert.False(game.Campaign.QuitToMenu);
        harness.Clients[0].GameCommand("quitcampaign");
        Assert.True(harness.WaitFor(() => game.CampaignPhase == 3));
        Assert.Equal(3, game.CampaignPhase);
        harness.Frame(22); harness.Load(); harness.Frame(4);
        Assert.Equal(5, game.CampaignPhase); Assert.Equal("Campaign", harness.World.WorldName);
        Assert.Equal(gold, game.Campaign.Gold); Assert.False(game.Campaign.IsCompleted("l_m1"));
        Assert.True(harness.WaitFor(() => harness.Clients.All(client => client.World.Registry.GetInt(0, "CAMPAIGNMENU") > 0)));
        Assert.Equal(harness.Clients[0].World.Registry.GetInt(0, "CAMPAIGNMENU"), harness.Clients[1].World.Registry.GetInt(0, "CAMPAIGNMENU"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuitCampaignFromStoreSavesPurchasesAndReturnsEveryClientToMenu(bool udp)
    {
        using var harness = Create(udp: udp); harness.Load();
        var definition = QuitStoreDefinition();
        var directory = Path.Combine(Path.GetTempPath(), "campaign-quit-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var savePath = Path.Combine(directory, "progress.save");
        try
        {
            var game = StartQuitStore(harness, definition, savePath);
            Assert.Equal(8, game.CampaignPhase);
            Assert.True(game.BuyCampaignItem(0, "sword"));
            var gold = game.Campaign!.Gold;
            Assert.Contains("sword", game.Campaign.PlayerItems(0));

            harness.Clients[1].GameCommand("quitcampaign"); harness.Frame(0);
            Assert.Equal(8, game.CampaignPhase); Assert.False(game.Campaign.QuitToMenu);
            Assert.All(harness.Clients, client => Assert.Equal(0, client.World.Registry.GetInt(0, "CAMPAIGNMENU")));

            harness.Clients[0].GameCommand("quitcampaign");
            Assert.True(harness.WaitFor(() => game.CampaignPhase == 5));
            harness.Load(); harness.Frame(4);
            Assert.Equal(5, game.CampaignPhase); Assert.True(game.Campaign!.QuitToMenu);
            Assert.Equal(gold, game.Campaign.Gold); Assert.False(game.Campaign.IsCompleted("mission"));
            Assert.Contains("sword", game.Campaign.PlayerItems(0));
            Assert.True(File.Exists(savePath));
            var saved = new CampaignProgress(definition, CampaignSave.Load(savePath));
            Assert.Equal(gold, saved.Gold); Assert.False(saved.IsCompleted("mission"));
            Assert.Contains("sword", saved.PlayerItems(0));
            Assert.True(harness.WaitFor(() =>
            {
                harness.Frame(4);
                return harness.Clients.All(client => client.World.Registry.GetInt(0, "CAMPAIGNMENU") > 0);
            }));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuitCampaignStoreSaveFailureStaysInStoreAndCanRetry(bool udp)
    {
        using var harness = Create(udp: udp); harness.Load();
        var definition = QuitStoreDefinition();
        var directory = Path.Combine(Path.GetTempPath(), "campaign-quit-store-failure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var game = StartQuitStore(harness, definition, directory);
            harness.Clients[0].GameCommand("quitcampaign");
            Assert.True(harness.WaitFor(() =>
            {
                harness.Frame(4);
                return !string.IsNullOrEmpty(harness.World.PlayerOf(0)!.Registry.Get(0, "CAMPAIGNSAVEERROR"));
            }));
            Assert.Equal(8, game.CampaignPhase); Assert.False(game.Campaign!.QuitToMenu);
            Assert.All(harness.Clients, client => Assert.Equal(0, client.World.Registry.GetInt(0, "CAMPAIGNMENU")));
            Assert.True(harness.WaitFor(() =>
            {
                harness.Frame(4);
                return harness.Clients.All(client => !string.IsNullOrEmpty(client.World.Registry.Get(0, "CAMPAIGNSAVEERROR")));
            }));

            game.CampaignSavePath = Path.Combine(directory, "retry.save");
            harness.Clients[0].GameCommand("quitcampaign");
            Assert.True(harness.WaitFor(() => game.CampaignPhase == 5));
            harness.Load(); harness.Frame(4);
            Assert.True(File.Exists(game.CampaignSavePath));
            var saved = new CampaignProgress(definition, CampaignSave.Load(game.CampaignSavePath));
            Assert.Equal(game.Campaign!.Gold, saved.Gold); Assert.False(saved.IsCompleted("mission"));
            Assert.True(harness.WaitFor(() =>
            {
                harness.Frame(4);
                return harness.Clients.All(client => client.World.Registry.GetInt(0, "CAMPAIGNMENU") > 0);
            }));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static CampaignDefinition QuitStoreDefinition() => new(RegistryText.Parse("""
        *campaigns { *Light {} }
        *challenges { *mission { *TYPE mission *CHARACTER paladin { *MAP Dungeon } } }
        *newgame_light { *CAMPAIGN Light { *mission } *GOLD 100
            *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS { *shield "" } *AVAILABLEITEMS { *sword "" } } } }
        """));

    [Fact]
    public void AHostLeavingItsCoopGameSavesTheCampaignFirst()
    {
        // ReviewV10 C-10: the host's exit closes the network with the server in it, without quitcampaign.
        using var harness = Create(); harness.Load();
        var definition = QuitStoreDefinition();
        var directory = Path.Combine(Path.GetTempPath(), "campaign-leave-coop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var game = StartQuitStore(harness, definition, directory);
            Assert.True(game.BuyCampaignItem(0, "sword"));
            Assert.False(game.SaveBeforeLeaving());
            Assert.Equal(8, game.CampaignPhase);
            Assert.False(string.IsNullOrEmpty(harness.World.PlayerOf(0)!.Registry.Get(0, "CAMPAIGNSAVEERROR")));

            game.CampaignSavePath = Path.Combine(directory, "progress.save");
            Assert.True(game.SaveBeforeLeaving());
            var saved = new CampaignProgress(definition, CampaignSave.Load(game.CampaignSavePath));
            Assert.Equal(game.Campaign!.Gold, saved.Gold);
            Assert.Contains("sword", saved.PlayerItems(0));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static GameObject StartQuitStore(Harness harness, CampaignDefinition definition, string savePath)
    {
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.CampaignSavePath = savePath;
        game.StartCampaign(definition, "Light", 1); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        return game;
    }

    [Fact]
    public void CampaignCommandsUseAuthenticatedClientAndSurviveWorldChanges()
    {
        using var harness = Create();
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignTests.Definition(), "light", 1);
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal("selectchallenge", harness.Clients[0].World.Registry.Get(0, "WINDOW"));
        Assert.Equal(5, harness.Clients[1].World.Registry.GetInt(0, "CAMPAIGNPHASE"));

        // Другой клиент не выбирает испытание и не получает доступ к rcon.
        harness.Clients[1].GameCommand("challenge l_m1"); harness.Frame(0);
        Assert.Equal(5, game.CampaignPhase);
        harness.Clients[0].GameCommand("map Dungeon"); harness.Frame(0);
        Assert.Equal("Campaign", harness.World.WorldName);
        harness.Clients[0].GameCommand("challenge l_m2"); harness.Frame(0);
        Assert.Equal(5, game.CampaignPhase);
        harness.Clients[0].GameCommand("challenge l_m1"); harness.Frame(0);
        harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        Assert.Equal("equipcharacter", harness.Clients[0].World.Registry.Get(0, "WINDOW"));
        harness.Clients[0].GameCommand("gui_next 9"); harness.Frame(0);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[0].GameCommand("gui_next 8"); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        Assert.Equal(12, game.CampaignPhase);
        harness.Clients[0].GameCommand("cmd loadinginforeceived"); harness.Frame(0);
        harness.Load(); harness.Frame(4);
        Assert.Same(game, harness.World[ServerWorld.GameObjectIndex]);
        Assert.Equal("Dungeon", harness.World.WorldName);
        Assert.Equal(9, game.CampaignPhase);
        Assert.Equal("light_a;", harness.Clients[1].World.Registry.Get(0, "MUSIC"));
        harness.Clients[0].GameCommand("gui_next 9"); harness.Frame(0);
        Assert.Equal(2, game.CampaignPhase);
        Assert.Equal(2, game.State.GameMode);
        Assert.Equal(2, game.Records.Count);
        Assert.All(game.Records.Values, record => Assert.IsType<CharacterObject>(harness.World[record.Object]));
        Assert.True(harness.World.Send(game.Index, new ObjectMessage(0x128, 1)) != 0);
        Assert.Equal(3, game.CampaignPhase);
        Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(0x128, 0)));
        harness.Frame(21); Assert.Equal(3, game.CampaignPhase);
        harness.Frame(); Assert.Equal(10, game.CampaignPhase);
        Assert.Equal(75, game.Campaign!.Gold);
        Assert.True(game.Campaign.IsOpen("l_m2"));
        harness.Frame(4);
        Assert.Equal("scoreboard", harness.Clients[1].World.Registry.Get(0, "WINDOW"));
        Assert.Equal("75", harness.Clients[1].World.Registry.Channel(2).Find("GAMESTATE")!.GetValue("GOLD"));
    }

    [Theory]
    [InlineData("End_Credits_L", 1, false)]
    [InlineData("End_Credits_D", 2, false)]
    // ReviewV11 C11-3: one who joined a later mission got the credits over it.
    [InlineData("End_Credits_L", 1, true)]
    public void CompletedCreditsStorybookPublishesOneEventToEveryClientAndTheNextStepClearsIt(string video, int kind, bool missionChosen)
    {
        var directory = Path.Combine(Path.GetTempPath(), "reclave-credits-" + Guid.NewGuid().ToString("N"));
        var videos = Path.Combine(directory, "Videos"); Directory.CreateDirectory(videos);
        var path = Path.Combine(videos, "book.xrg"); File.WriteAllText(path, "*STORYBOOK { *VIDEO " + video + " }");
        try
        {
            using var harness = Create(directory); harness.Load();
            Assert.Equal(path, harness.World.Files.FindFile(@"Videos\book.xrg"));
            Assert.Equal(kind, new Reclave.Formats.Videos.StorybookData(RegistryText.Load(path)).CreditsKind);
            var definition = new CampaignDefinition(RegistryText.Parse("""
                *campaigns { *Light {} }
                *challenges { *book { *TYPE cutscene *CUTSCENE_STORYBOOKID book } *l_m1 { *TYPE mission *CHARACTER paladin { *MAP Dungeon } } }
                *newgame_light { *CAMPAIGN Light { *book {} *l_m1 {} } *GOLD 0 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
                """));
            var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
            game.StartCampaign(definition, "Light", 1); harness.Load(); harness.Frame(4);
            Assert.True(game.SelectCampaignChallenge(0, "book")); harness.Frame(24);
            Assert.Equal("book", harness.Clients[0].World.Registry.Get(0, "STORYBOOK"));
            var scene = harness.Clients[0].World.Registry.GetInt(0, "CAMPAIGNSCENE");
            Assert.All(harness.Clients, c => Assert.Equal(0, c.World.Registry.GetInt(0, "MAINMENU_ENDCREDITS")));
            Assert.False(game.AdvanceCampaign(1, 6)); Assert.True(game.AdvanceCampaign(0, 6));
            harness.Frame(0); harness.Load(); harness.Frame(4);
            Assert.Equal(5, game.CampaignPhase); Assert.True(game.Campaign!.IsCompleted("book"));
            Assert.All(harness.World.Players.Where(p => p is not null), p => Assert.Equal(kind, p!.Registry.GetInt(0, "MAINMENU_ENDCREDITS")));
            Assert.All(harness.Clients, c => { Assert.Equal(kind, c.World.Registry.GetInt(0, "MAINMENU_ENDCREDITS")); Assert.Equal(scene, c.World.Registry.GetInt(0, "ENDCREDITSSCENE")); });
            Assert.False(game.AdvanceCampaign(0, 6));
            if (missionChosen) { Assert.True(game.SelectCampaignChallenge(0, "l_m1")); }
            else { game.StartCampaign(definition, "Light", 1); }
            harness.Frame(0); harness.Load(); harness.Frame(4);
            Assert.All(harness.Clients, c => Assert.Equal(0, c.World.Registry.GetInt(0, "MAINMENU_ENDCREDITS")));
        }
        finally { File.Delete(path); Directory.Delete(videos); Directory.Delete(directory); }
    }

    internal static Harness Create(string? root = null, bool cameras = false, bool udp = false, bool scriptedCamera = false, ServerNetworkOptions? options = null, bool localHost = false, int clients = 2)
    {
        var player = TestWorld.Node("Player_Paladin", ("CLASSNAME", "Character"), ("RPGOBJECT", "char"));
        var files = new ResourceManager(root ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reclave-no-install"), TemplateLibrary.FromNodes([player]),
            TemplateLibrary.FromNodes(RegistryText.Parse("*shield { *RPGCLASS shield *ITEMTYPE 0x101 } *sword { *RPGCLASS melee *ITEMTYPE 0 }").Children));
        foreach (var world in new[] { "Campaign", "Dungeon", "Outpost", "Intro" })
        {
            List<(string Key, string Value)[]> objects =
            [
                [("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")],
                [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "0,0,0")],
            ];
            if (cameras && world == "Campaign")
            {
                objects.Add([("CLASSNAME", "Info_Intermission"), ("TARGETNAME", "map"), ("ORIGIN", "120,240,360")]);
                objects.Add([("CLASSNAME", "Info_Intermission"), ("TARGETNAME", "player1"), ("ORIGIN", "-120,-240,60")]);
            }
            if (cameras && world == "Dungeon")
            { objects.Add([("CLASSNAME", "Info_Intermission"), ("TARGETNAME", "intermission"), ("ORIGIN", "40,80,120"), ("CLIENTFLAGS", "4")]); }
            if (cameras && world == "Intro")
            {
                objects.Add([("CLASSNAME", "engine_path"), ("TARGETNAME", "scene_camera"), ("ORIGIN", "80,0,50")]);
                if (scriptedCamera) { objects[^1] = [.. objects[^1], ("TIMEDMESSAGE0", "0;0x1008;$activator;0")]; }
            }
            files.AddWorld(world, TestBsp.RoomWorld([.. objects]));
        }
        var harness = new Harness(localHost ? 0 : clients, options, files: files, level: [], world: "Initial", udp: udp);
        if (localHost) { harness.Connect("host", local: true); harness.Connect("guest"); }
        return harness;
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void TimedSceneWithoutForcedCameraSkipsEveryScriptTickInsteadOfDiscardingItsFuture(bool udp, bool scriptedCamera, bool hostApi)
    {
        using var harness = Create(cameras: true, udp: udp, scriptedCamera: true); harness.Load();
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges {
                *l_m1 { *TYPE mission *CUTSCENE_SELECT scene *CHARACTER paladin { *MAP Dungeon } }
                *scene { *TYPE cutscene *MAP Intro *CUTSCENE_LENGTH 4 *CUTSCENE_SPAWNCHARACTER 0 }
            }
            *newgame_light { *CAMPAIGN Light { *l_m1 } *GOLD 123 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """));
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "Light", 1); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.SelectCampaignChallenge(0, "l_m1")); harness.Frame(0); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame();
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
        if (scriptedCamera)
        {
            var camera = Assert.Single(harness.World.FindAll("scene_camera"));
            harness.World.Send(camera.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        }
        harness.Frame(20);
        var receiver = Assert.IsType<ProbeObject>(harness.World[harness.World.Create(TestWorld.Node("receiver", ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver")))]);
        var timer = harness.World.Create(TestWorld.Node("timer", ("CLASSNAME", "Trigger_Ext"), ("DELAY", "2"),
            ("MESSAGE_DELAYED", "0x4000;receiver;7")));
        harness.World.Send(timer, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        if (hostApi) { Assert.True(game.AdvanceCampaign(0, 6)); }
        else
        {
            harness.Clients[1].GameCommand("cutscene_next " + harness.World.PlayerOf(1)!.Registry.GetInt(0, "CAMPAIGNSCENE"));
            Assert.True(harness.WaitFor(() => actor.CutsceneSkipTick >= 0 || game.CampaignPhase != 6));
        }
        Assert.Equal(6, game.CampaignPhase); Assert.False(game.Campaign!.IsCompleted("scene"));
        harness.Frame(7); Assert.False(game.State.TimeLeap);
        harness.Frame(); Assert.True(game.State.TimeLeap);
        for (var tick = 0; tick < 100 && game.CampaignPhase == 6; tick++) { harness.Frame(); }
        Assert.True(game.Campaign.IsCompleted("scene")); Assert.Equal(8, game.CampaignPhase);
        Assert.Single(receiver.Messages, message => message.Code == 0x4000 && message.Param0 == 7);
        Assert.False(game.State.TimeLeap); Assert.Equal(123, game.Campaign.Gold);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScriptedCampaignCameraReachesExistingAndLatePlayersAndKeepsItsSwitch(bool udp)
    {
        using var harness = Create(cameras: true, udp: udp, scriptedCamera: true); harness.Load();
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges {
                *l_m1 { *TYPE mission *CUTSCENE_SELECT scene *CHARACTER paladin { *MAP Dungeon } }
                *scene { *TYPE cutscene *MAP Intro *CUTSCENE_LENGTH 100 *CUTSCENE_SPAWNCHARACTER 0 }
            }
            *newgame_light { *CAMPAIGN Light { *l_m1 } *GOLD 123 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """));
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "Light", 1); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.SelectCampaignChallenge(0, "l_m1")); harness.Frame(0); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame();
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var camera = Assert.Single(harness.World.FindAll("scene_camera"));
        harness.World.Send(camera.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        harness.Frame(20);
        Assert.All(harness.World.Players, player => Assert.Equal(camera.Index, player!.Registry.GetInt(0, ClientRegistry.ForceCameraTarget)));
        var late = harness.Connect("late-camera"); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading
            && late.World.Registry.GetInt(0, ClientRegistry.ForceCameraTarget) == camera.Index));
        harness.Frame(4);
        Check(camera);
        var replacement = harness.World[harness.World.Create(TestWorld.Node("next", ("CLASSNAME", "engine_path"), ("TARGETNAME", "next"), ("ORIGIN", "160,0,50")))]!;
        harness.World.Send(actor.Index, new ObjectMessage(0x1008, Sender: replacement.Index)); harness.Frame(4);
        Check(replacement);
        var another = harness.Connect("late-after-switch"); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading
            && another.World.Registry.GetInt(0, ClientRegistry.ForceCameraTarget) == replacement.Index));
        harness.Frame(4);
        Check(replacement);

        void Check(ServerObject expected)
        {
            Assert.True(harness.WaitFor(() => harness.Clients.All(client => client.World.Registry.GetInt(0, ClientRegistry.ForceCameraTarget) == expected.Index
                && client.World.Registry.GetInt(0, ClientRegistry.ForceCameraGeneration) == expected.Generation
                && CutscenePresentation.Cinematic(client.World) && client.World.TryGetCamera(out var view)
                && view.Matrix == harness.World.WorldMatrix(expected.Index))), string.Join("; ", harness.Clients.Select(client =>
                    $"{client.ClientId}: tick={client.World.ServerTick}, force={client.World.Registry.GetInt(0, ClientRegistry.ForceCameraTarget)}/{client.World.Registry.GetInt(0, ClientRegistry.ForceCameraGeneration)}, target={client.World[expected.Index]?.ClassName}, cinematic={CutscenePresentation.Cinematic(client.World)}, view={(client.World.TryGetCamera(out var actual) ? actual.Matrix.Translation : new Vector3(-999))}, expected={harness.World.WorldMatrix(expected.Index).Translation}")));
        }
    }

    [Fact]
    public void DepartingLeaderReplicatesNewCommandOwner()
    {
        using var harness = Create(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignTests.Definition(), "light", 1);
        harness.Load(); harness.Frame(4);
        Assert.Equal(0, harness.Clients[1].World.Registry.GetInt(0, "CAMPAIGNHOST"));
        harness.Clients[0].Disconnect("bye"); harness.Frame(4);
        Assert.Equal(1, harness.Clients[1].World.Registry.GetInt(0, "CAMPAIGNHOST"));
        harness.Clients[1].GameCommand("challenge l_m1"); harness.Frame(0); harness.Load();
        Assert.Equal(8, game.CampaignPhase);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void CheckpointRevivalReleasesTheMachineAndRestoresVisibleControllableBody(bool udp, int difficulty)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, difficulty);
        Assert.True(harness.WaitFor(() => !harness.World.Paused));
        var world = harness.World;
        var actor = Assert.IsType<CharacterObject>(world[game.Records[0].Object]);
        var checkpoint = Assert.IsType<CheckpointObject>(world[world.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        var receiver = Assert.IsType<ProbeObject>(world[world.Create(TestWorld.Node("receiver",
            ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver")))]);
        var siege = Assert.IsType<SiegeObject>(world[world.Create(TestWorld.Node("machine",
            ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"), ("MSG_MOUNT", "0x1018;$activator;0;"),
            ("MSG_UNMOUNT", "0x4000;receiver;0;")))]);
        game.State.CoinLimit = 20; world.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 20));
        world.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.True(checkpoint.IsActive);
        Assert.Equal(1, world.Send(actor.Index, new ObjectMessage(GameMessages.Mount, siege.Index)));
        Assert.Equal(actor.Index, siege.Rider); Assert.Equal(0, actor.State.Opacity);
        var reference = world.Reference(actor.Index); var rpg = actor.Rpg;

        actor.Die(-1, DamageType.None);

        Assert.False(actor.IsDead); Assert.Same(rpg, actor.Rpg); Assert.Equal(reference, world.Reference(actor.Index));
        Assert.Equal(20 - checkpoint.Cost, actor.Coins); Assert.True(actor.IsImmune); Assert.False(actor.IsWaitingForPlace);
        Assert.Equal(-1, siege.Rider); Assert.Equal(0, siege.State.SiegeRider);
        Assert.Equal(ObjectFlags.None, actor.Core.Flags & (CharacterFlags.Controlling | CharacterFlags.Hidden | CharacterFlags.Immobile));
        Assert.Equal(255, actor.State.Opacity);
        var unmount = Assert.Single(receiver.Messages, message => message.Code == 0x4000);
        Assert.Equal(actor.Index, unmount.Param1);
        harness.Frame(4);
        Assert.False(actor.IsImmune); Assert.Equal(2, game.CampaignPhase);
        Assert.Equal(1, world.Send(actor.Index, new ObjectMessage(GameMessages.Mount, siege.Index)));
    }

    [Fact]
    public void CheckpointRestoresSameBodyChargesOnceAndReactivatesAfterDelay()
    {
        using var harness = Create(); var game = StartMission(harness, 1);
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0"), ("REACTIVEDELAY", "3")))]);
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.False(checkpoint.IsActive);
        game.State.CoinLimit = 20;
        harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 20));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.True(checkpoint.IsActive);
        Assert.All(game.Records.Values, record => Assert.Equal(checkpoint.Index, record.Checkpoint.Index));
        var rpg = actor.Rpg; var reference = harness.World.Reference(actor.Index);
        // ReviewV9 G9-4: the revival drops what the hero was doing with the controls - the movement, the
        // held buttons and the records still queued; nothing tested it.
        actor.State.Move = System.Numerics.Vector3.UnitX; actor.State.Buttons = ControlButtons.Attack | ControlButtons.Run;
        var queue = harness.World.PlayerOfObject(actor.Index)!.Queue;
        Assert.True(queue.Add(new ControlRecord(ControlType.ActivateItem, "0x106"u8), out _));
        actor.Die(-1, DamageType.None);
        Assert.Equal((System.Numerics.Vector3.Zero, ControlButtons.None, 0), (actor.State.Move, actor.State.Buttons, queue.Count));
        Assert.False(actor.IsDead); Assert.Same(actor, harness.World[reference.Index]); Assert.Same(rpg, actor.Rpg);
        Assert.Equal(10, actor.Coins); Assert.Equal(100, actor.Rpg.Attribute("health").Current);
        Assert.Equal(new System.Numerics.Vector3(40, 0, 1), actor.Core.Position);
        Assert.True(actor.IsImmune); Assert.False(checkpoint.IsActive);
        Assert.Equal(ObjectReference.None, game.Records[0].Checkpoint);
        harness.Frame(4); Assert.False(actor.IsImmune); Assert.Equal(2, game.CampaignPhase);
        harness.Frame(56);
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.False(checkpoint.IsActive); // Ровно REACTIVEDELAY ещё закрыто, оригинал использует >.
        harness.Frame();
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.True(checkpoint.IsActive);
        actor.Die(-1, DamageType.None); Assert.Equal(0, actor.Coins); Assert.False(actor.IsDead);
        actor.Die(-1, DamageType.None); Assert.True(actor.IsDead);
        Assert.Equal(0, harness.World.Send(game.Index, new ObjectMessage(GameMessages.RespawnRequest, actor.PlayerNumber, Sender: actor.Index)));
        harness.Frame(); Assert.Equal(3, game.CampaignPhase); Assert.Equal(-1, game.LevelResult);
    }

    // ReviewV10 W-3: the levels open a spent checkpoint again themselves, by one impulse of a path that the
    // revival starts (ch_cam, 3.1 s). A second death in the meantime moved the delay past that impulse.
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(59)]
    public void TwoDeathsInARowLeaveTheCheckpointToTheLevelsScript(int gap)
    {
        using var harness = Create(clients: 2);
        var (game, actors, checkpoint) = CheckpointWithItsScript(harness);
        actors[0].Die(-1, DamageType.None);
        harness.Frame(gap);
        actors[1].Die(-1, DamageType.None);
        Assert.All(actors, actor => Assert.False(actor.IsDead));
        Assert.All(game.Records.Values, record => Assert.Equal(ObjectReference.None, record.Checkpoint));
        harness.Frame(60);
        Assert.False(checkpoint.IsActive);
        harness.Frame(4);
        Assert.True(checkpoint.IsActive);
        Assert.All(game.Records.Values, record => Assert.Equal(checkpoint.Index, record.Checkpoint.Index));
        Assert.Equal(80, game.PartyCoins);
    }

    // Another checkpoint reached during the delay is the active one: the waiting impulse must not take it over.
    [Fact]
    public void AnotherCheckpointCancelsTheImpulseThatWaitsForTheDelay()
    {
        using var harness = Create(clients: 2);
        var (game, actors, first) = CheckpointWithItsScript(harness);
        var second = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("second",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "80,0,0")))]);
        actors[0].Die(-1, DamageType.None);
        harness.Frame(50);
        actors[1].Die(-1, DamageType.None);
        harness.Frame(20); // The script's impulse has come and waits.
        harness.World.Send(second.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actors[0].Index));
        Assert.True(second.IsActive);
        harness.Frame(80);
        Assert.True(second.IsActive); Assert.False(first.IsActive);
        Assert.All(game.Records.Values, record => Assert.Equal(second.Index, record.Checkpoint.Index));
    }

    private static (GameObject Game, CharacterObject[] Actors, CheckpointObject Checkpoint) CheckpointWithItsScript(Harness harness)
    {
        var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        Assert.Equal(2, actors.Length);
        harness.World.Create(TestWorld.Node("ch_cam", ("CLASSNAME", "Attach"), ("TARGETNAME", "ch_cam"), ("ORIGIN", "0,0,50"),
            ("FLAGS", "AutoReset"), ("TIMEDMESSAGE", "3.1;0x110;cptrg;1;")));
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("cptrg",
            ("CLASSNAME", "Trigger_Checkpoint"), ("TARGETNAME", "cptrg"), ("COST", "10"), ("ORIGIN", "40,0,0"),
            ("MSG_SPAWN0", "0x110;ch_cam;1;")))]);
        game.State.CoinLimit = 100;
        harness.World.Send(actors[0].Index, new ObjectMessage(GameMessages.AddCoins, 100));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actors[0].Index));
        Assert.True(checkpoint.IsActive);
        return (game, actors, checkpoint);
    }

    [Theory]
    [InlineData(false, 1, 10)]
    [InlineData(true, 1, 10)]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 0)]
    public void CheckpointHudNotifiesOwnersForActivationRefusalAndRevival(bool udp, int difficulty, int cost)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, difficulty);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        harness.Frame(4);
        var actors = game.Records.Values.OrderBy(r => r.Client).Select(r => Assert.IsType<CharacterObject>(harness.World[r.Object])).ToArray();
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        Assert.Equal(cost, checkpoint.Cost);
        if (cost > 0)
        {
            harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actors[0].Index));
            Assert.False(checkpoint.IsActive);
            Assert.Equal(3, actors[0].State.PickupLine);
            harness.Frame(4);
            Assert.True(harness.WaitFor(() => Own(0).PickupLine == 3));
            Assert.Equal(cost, Own(0).PickupParameter);
            Assert.Equal("DLG:checkpoint", harness.Clients[0].World.Resources.NameOf(Own(0).PickupDialogue));
            Assert.Equal(0, Own(1).PickupDialogue);
        }
        game.State.CoinLimit = 20;
        harness.World.Send(actors[0].Index, new ObjectMessage(GameMessages.AddCoins, 20));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actors[0].Index));
        Assert.True(checkpoint.IsActive);
        harness.Frame(4);
        Assert.True(harness.WaitFor(() => Own(0).PickupLine == 2 && Own(1).PickupLine == 2));
        Assert.All(actors, actor => Assert.Equal(0, actor.State.ForOthers().PickupDialogue));
        var rpg = actors[0].Rpg; var body = actors[0].Index;
        actors[0].Die(-1, DamageType.None);
        Assert.Same(rpg, actors[0].Rpg); Assert.Equal(body, actors[0].Index); Assert.False(actors[0].IsDead);
        harness.Frame(4);
        Assert.True(harness.WaitFor(() => Own(0).PickupLine == (cost == 0 ? 2 : 1) && Own(0).HudCoins == 20 - cost));
        Assert.Equal(cost, Own(0).PickupParameter); Assert.Equal(2, Own(1).PickupLine);
        Assert.True(Own(0).PickupTick >= 0);

        CharacterState Own(int slot) => harness.Clients[slot].World[actors[slot].Index] is { } obj
            ? System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(obj.State) : default;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckpointPrefabMessagesUseItsPrefixForEveryEvent(bool udp)
    {
        using var harness = Create(udp: udp); var game = StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var outside = harness.World.Create(TestWorld.Node("effect", ("CLASSNAME", "Model"), ("TARGETNAME", "effect")));
        harness.World.Files.AddWorld("CheckpointPrefab", TestBsp.RoomWorld(
            [("CLASSNAME", "WorldSpawn")],
            [("CLASSNAME", "Model"), ("TARGETNAME", "effect")],
            [("CLASSNAME", "Trigger_Checkpoint"), ("TARGETNAME", "checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0"),
             ("MSG_NOGOLD0", "0x35;effect;0;refused"), ("MSG_ACTIVATE0", "0x35;effect;0;active"),
             ("MSG_DEACTIVATE0", "0x35;effect;0;inactive"), ("MSG_SPAWN0", "0x35;effect;0;revived")]
        ));
        harness.World.SpawnWorld("CheckpointPrefab", Matrix4x4.Identity, "999_");
        var effect = Assert.Single(harness.World.FindAll("999_effect"));
        var checkpoint = Assert.IsType<CheckpointObject>(Assert.Single(harness.World.FindAll("999_checkpoint")));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.False(checkpoint.IsActive); AssertModel("refused");
        game.State.CoinLimit = 20;
        harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 20));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.True(checkpoint.IsActive); AssertModel("active");
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 0, Sender: actor.Index));
        Assert.False(checkpoint.IsActive); AssertModel("inactive");
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        AssertModel("active");
        actor.Die(-1, DamageType.None);
        Assert.False(actor.IsDead); Assert.Equal(10, actor.Coins); AssertModel("revived");

        void AssertModel(string name)
        {
            Assert.Equal(harness.World.Resources.Model(name), effect.Core.Model0);
            Assert.Equal(0, harness.World[outside]!.Core.Model0);
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 10)]
    public void CheckpointCostHonorsDifficulty(int difficulty, int cost)
    {
        using var harness = Create(); StartMission(harness, difficulty);
        var index = harness.World.Create(TestWorld.Node("checkpoint", ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10")));
        Assert.Equal(cost, Assert.IsType<CheckpointObject>(harness.World[index]).Cost);
    }

    internal static GameObject StartMission(Harness harness, int difficulty)
    {
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignTests.Definition(), "light", difficulty);
        harness.Frame(0); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "l_m1"));
        harness.Frame(0); harness.Load();
        Assert.True(game.AdvanceCampaign(0, 8)); if (harness.Clients.Count > 1) { Assert.True(game.AdvanceCampaign(1, 8)); } Assert.True(game.AdvanceCampaign(0, 12));
        harness.Frame(0); harness.Load();
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); Assert.True(game.AdvanceCampaign(0, 9));
        return game;
    }
}
