using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class CheatMenuTests
{
    private static FrontendWindow Window() => new(RegistryText.Parse("""
        *WINDOW GAMEMENU_CAMPAIGN { *CLASSNAME P3GameMenu *SCRIPT_SECRET1 "cg_menu \"cheatmenu\""
            *WINDOW { *CLASSNAME P3Button *ID Restart *RGN 10,10,100,25 *P3COMMAND 1 }
        }
        *WINDOW GAMEMENU { *CLASSNAME P3GameMenu }
        *WINDOW MENU { *CLASSNAME P3Menu }
        *WINDOW OPTIONS { *CLASSNAME P3Menu }
        *WINDOW DIALOG { *CLASSNAME MemCardDialog
            *WINDOW { *CLASSNAME DialogButton *ID No *RGN 10,10,100,25 }
        }
        *WINDOW CHEATMENU { *CLASSNAME P3GameMenu
            *WINDOW { *CLASSNAME P3Button *ID God *RGN 210,300,220,25 *SCRIPT_PRESSED "cmd_forced giveall; cg_menu \"\"" }
            *WINDOW { *CLASSNAME P3Button *ID Win *RGN 210,330,220,25 *SCRIPT_PRESSED "endchallenge 1; cg_menu \"\"" }
        }
        """), new TextLocalization([]));

    [Theory]
    [InlineData("ihavethepower", true)]
    [InlineData("ihavethepowe", false)]
    [InlineData("ihavethepowex", false)]
    [InlineData("ihavethepowexihavethepower", true)]
    [InlineData("iihavethepower", false)]
    [InlineData("IHAVETHEPOWER", false)]
    [InlineData("ihave thepower", false)]
    public void SecretFollowsOriginalResetOnMismatch(string keys, bool opens)
    {
        var window = Window(); window.OpenPause(campaign: true, phase: 2, worldReady: true);
        foreach (var key in keys) { window.ScanKey(key); }
        Assert.Equal(opens ? "CHEATMENU" : "GAMEMENU_CAMPAIGN", window.Name);
        Assert.True(window.CapturesInput); Assert.False(window.MenuMusic);
    }

    [Fact]
    public void SecretDoesNotCrossFocusMenusModalsOrGameSessions()
    {
        var window = Window(); window.OpenPause(campaign: true, phase: 2, worldReady: true);
        foreach (var key in "ihave") { window.ScanKey(key); }
        window.CancelSecret(); foreach (var key in "thepower") { window.ScanKey(key); }
        Assert.Equal("GAMEMENU_CAMPAIGN", window.Name);
        foreach (var key in "ihave") { window.ScanKey(key); }
        window.Select("Restart"); Assert.True(window.DialogOpen);
        foreach (var key in "thepowerihavethepower") { window.ScanKey(key); }
        Assert.True(window.DialogOpen); window.Cancel();
        foreach (var key in "thepower") { window.ScanKey(key); }
        Assert.Equal("GAMEMENU_CAMPAIGN", window.Name);
        foreach (var name in new[] { "OPTIONS", "MENU", "GAMEMENU" })
        {
            window.Open(name); foreach (var key in "ihavethepower") { window.ScanKey(key); }
            Assert.Equal(name, window.Name);
        }
        window.Close(); window.OpenPause(campaign: true, phase: 2, worldReady: true); foreach (var key in "ihave") { window.ScanKey(key); }
        window.Close(); window.OpenPause(campaign: true, phase: 2, worldReady: true);
        foreach (var key in "thepower") { window.ScanKey(key); }
        Assert.Equal("GAMEMENU_CAMPAIGN", window.Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActiveButtonsReturnClientCommandsAndReleaseInput(bool god)
    {
        var window = Window(); window.OpenPause(campaign: true, phase: 2, worldReady: true);
        foreach (var key in "ihavethepower") { window.ScanKey(key); }
        var point = new Vector2(300, god ? 310 : 340);
        window.Hover(point); window.Pointer(point, true);
        var action = window.Pointer(point, false);
        Assert.Equal(god ? new FrontendAction("giveall") : new FrontendAction("endchallenge", "1"), action);
        Assert.False(window.CapturesInput); Assert.Equal("", window.Name);
        Assert.Null(window.Pointer(point, false));
        window.OpenPause(campaign: true, phase: 2, worldReady: true); foreach (var key in "ihavethepower") { window.ScanKey(key); }
        window.Cancel(); Assert.Equal("GAMEMENU_CAMPAIGN", window.Name); Assert.True(window.CapturesInput);
        window.Cancel(); Assert.False(window.CapturesInput);
    }

    [Fact]
    public void ForcedCommandWorksDuringPauseButRespectsQueueCapacity()
    {
        var queue = new ControlQueue(); var input = new ControlInput(queue) { Paused = true };
        Assert.False(input.Command(1, ControlCommands.GiveAll));
        Assert.True(input.CommandForced(1, ControlCommands.GiveAll));
        Assert.True(input.Paused); Assert.Equal(ControlCommands.GiveAll, queue[0][0]);
        while (queue.Count < ControlQueue.Capacity) { Assert.True(input.CommandForced(2, ControlCommands.GiveAll));
        input.Paused = false; input.Update(2.01); input.Update(2.11); input.Update(2.21); input.Paused = true; }
        Assert.False(input.CommandForced(3, ControlCommands.GiveAll));
        Assert.Equal(ControlQueue.Capacity, queue.Count);
    }

    public static TheoryData<bool, bool, bool, int> Permissions
    {
        get
        {
            var rows = new TheoryData<bool, bool, bool, int>();
            foreach (var udp in new[] { false, true })
            foreach (var host in new[] { false, true })
            foreach (var remote in new[] { false, true })
            foreach (var player in new[] { 0, 1 }) { rows.Add(udp, host, remote, player); }
            return rows;
        }
    }

    [Theory]
    [MemberData(nameof(Permissions))]
    public void MenuUsesNetworkPermissionsAndOnlyAuthorizedHostCanWin(bool udp, bool hostCheats, bool remoteCheats, int client)
    {
        using var harness = CampaignServerTests.Create(udp: udp,
            options: new ServerNetworkOptions { Cheats = hostCheats, CheatsRemote = remoteCheats }, localHost: true);
        var game = CampaignServerTests.StartMission(harness, 1);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading)); harness.Frame(4);
        var session = harness.Clients[client]; var actor = Assert.IsType<CharacterObject>(harness.World[game.Records[client].Object]);
        var allowed = client == 0 || !udp ? hostCheats : remoteCheats;
        Assert.Equal(allowed, harness.World.PlayerOf(client)!.Cheats);
        var preserved = actor.State.Options & ~CharacterOptions.GiveAll;
        var items = actor.Rpg.Inventories.SelectMany(i => i.Items).Select(i => i.Name).ToArray();
        var menu = Window(); menu.OpenPause(campaign: true, phase: 2, worldReady: true);
        foreach (var key in "ihavethepower") { menu.ScanKey(key); }
        Assert.Equal(new FrontendAction("giveall"), menu.Select("God"));
        var input = new ControlInput(session.World.Controls) { Paused = true };
        Assert.True(input.CommandForced(1, ControlCommands.GiveAll));
        input.Paused = false; input.Update(1.01); input.Update(1.11); input.Update(1.21); input.Paused = true;
        var number = session.World.Controls[session.World.Controls.Count - 1].Number;
        session.SendControls(); Assert.True(harness.WaitFor(() => harness.World.PlayerOf(client)!.LastReceived == number));
        harness.Frame(4);
        Assert.True(allowed == ((actor.State.Options & CharacterOptions.GiveAll) != 0), $"allowed={allowed}; options={actor.State.Options}; queue={harness.World.PlayerOf(client)!.Queue.Count}/{harness.World.PlayerOf(client)!.Queue.Milliseconds}; frames={string.Join(',', harness.World.PlayerOf(client)!.FramesPerTick)}; paused={harness.World.Paused}; actor={actor.Index}/{harness.World.PlayerOf(client)!.Object}/{actor.PlayerNumber}; dead={actor.IsDead}; tick={harness.World.Tick}");
        Assert.Equal(preserved, actor.State.Options & ~CharacterOptions.GiveAll);
        Assert.Equal(items, actor.Rpg.Inventories.SelectMany(i => i.Items).Select(i => i.Name));
        if (allowed)
        {
            actor.Rpg.Attribute("health").Current = 1; actor.State.Health = 1;
            harness.World.Send(actor.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(1000, DamageType.None)));
            Assert.False(actor.IsDead); Assert.True(actor.State.Health > 0);
        }
        // Сетевой повтор команды переключает режим обратно, не меняя остальные опции.
        Assert.True(input.CommandForced(2, ControlCommands.GiveAll));
        input.Paused = false; input.Update(2.01); input.Update(2.11); input.Update(2.21); input.Paused = true;
        number = session.World.Controls[session.World.Controls.Count - 1].Number;
        session.SendControls(); Assert.True(harness.WaitFor(() => harness.World.PlayerOf(client)!.LastReceived == number)); harness.Frame(6);
        Assert.Equal(0, (int)(actor.State.Options & CharacterOptions.GiveAll));
        menu.OpenPause(campaign: true, phase: 2, worldReady: true); foreach (var key in "ihavethepower") { menu.ScanKey(key); }
        Assert.Equal(new FrontendAction("endchallenge", "1"), menu.Select("Win"));
        session.GameCommand("endchallenge 1");
        if (client == 0 && allowed)
        { Assert.True(harness.WaitFor(() => game.LevelResult == 1)); Assert.Equal(3, game.CampaignPhase); }
        else
        {
            // Барьер следующего разрешённого пакета подтверждает, что отказ уже обработан.
            Assert.True(input.CommandForced(3, ControlCommands.GiveAll));
        input.Paused = false; input.Update(3.01); input.Update(3.11); input.Update(3.21); input.Paused = true; number = session.World.Controls[session.World.Controls.Count - 1].Number;
            session.SendControls(); Assert.True(harness.WaitFor(() => harness.World.PlayerOf(client)!.LastReceived == number));
            Assert.Equal(2, game.CampaignPhase); Assert.Null(game.LevelResult);
        }
    }
}
