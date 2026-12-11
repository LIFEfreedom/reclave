using System.Globalization;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using Reclave.Desktop;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Reclave.Protocol;
using Reclave.Transport.LiteNetLib;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// ReviewV11 I11-4: what the window «Multiplayer» makes of the game's network, through the commands the
/// window gives. The game is real — its server, its client, UDP on the loopback address — but for the
/// window, the graphics device and the sound: its constructor would open them, so it never runs, and the
/// fields these commands use are set here.
/// </summary>
[Collection(UdpCollection.Name)]
public sealed class HostNetworkTests : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string _install = Directory.CreateTempSubdirectory("reclave-host-").FullName;
    private readonly List<DesktopGame> _games = [];

    public HostNetworkTests()
    {
        Directory.CreateDirectory(Path.Combine(_install, "registry"));
        File.WriteAllText(Path.Combine(_install, "registry", "Sv.xrg"), "*GAMECLASS SorcAdv\n");
        File.WriteAllText(Path.Combine(_install, "registry", "SvDM.xrg"), "*GAMECLASS P3DM\n");
        File.WriteAllText(Path.Combine(_install, "registry", "SvTeamDM.xrg"), "*GAMECLASS P3TeamDM\n");
    }

    public void Dispose()
    {
        foreach (var game in _games) { Call(game, "StopNetwork"); }
        Directory.Delete(_install, true);
    }

    [Fact]
    public void AnArenaOpensThePortAndChangesTheGameAndTheWorldOfTheSameServer()
    {
        var game = Game();
        var server = Get<ServerWorld>(game, "_server");
        var port = FreePort();

        game.FrontendCommand(new FrontendAction("hostarena", Invariant($"DM|Eam2|{port}")));

        Assert.Equal("", Window(game).Error);
        Assert.Equal("", Window(game).Name);
        Assert.Equal(port, Get<LiteNetLibListener>(game, "_udp").Port);
        Assert.Same(server, Get<ServerWorld>(game, "_server"));
        Assert.Equal("P3DM", server.GameClass);
        Assert.Equal(("DM", "Alice's server"), (Get<ServerNetwork>(game, "_network").GameType, Get<ServerNetwork>(game, "_network").ServerName));
        Assert.True(Until([game], () => server.WorldName == "Eam2" && InGame(game)), server.WorldName);

        // A server open on one port does not move to another, and stays as it was.
        game.FrontendCommand(new FrontendAction("hostarena", Invariant($"TeamDM|Eam2|{(port == 65535 ? port - 1 : port + 1)}")));
        Assert.NotEqual("", Window(game).Error);
        Assert.Equal("P3DM", server.GameClass);
        Assert.Equal(port, Get<LiteNetLibListener>(game, "_udp").Port);
    }

    [Theory]
    [InlineData("CTF|Eam2|28000")] // No such game.
    [InlineData("DM")] // No map.
    [InlineData("DM|Lexe|28000")] // A map of TeamDM.
    [InlineData("DM|Eam3|28000")] // A map the install does not have.
    [InlineData("DM|Eam2|0")] // No port.
    public void AnArenaThatCannotBeOpensNothing(string argument)
    {
        var game = Game();
        var server = Get<ServerWorld>(game, "_server");
        var gameClass = server.GameClass;
        game.FrontendCommand(new FrontendAction("hostarena", argument));
        Assert.NotEqual("", Window(game).Error);
        Assert.Null(Field(game, "_udp").GetValue(game));
        Assert.Equal((gameClass, "First"), (server.GameClass, server.WorldName));
    }

    [Theory]
    [InlineData("new", "SELECTDIFFICULTY")]
    [InlineData("load", "LOADGAME")]
    public void CoopAsksForACampaignAndOpensNoPortBeforeItBegins(string kind, string window)
    {
        var game = Game();
        game.FrontendCommand(new FrontendAction("hostcoop", kind));
        Assert.Equal(("", window, true), (Window(game).Error, Window(game).Name, Window(game).HostingCoop));
        Assert.Equal("Alice's server", Get<ServerNetwork>(game, "_network").ServerName);
        Assert.Null(Field(game, "_udp").GetValue(game));
    }

    [Fact]
    public void AMatchWithoutANetworkOnlyOpensTheMenu()
    {
        var game = Game();
        var server = Get<ServerWorld>(game, "_server");
        game.FrontendCommand(new FrontendAction("quittomenu"));
        Assert.Equal("MENU", Window(game).Name);
        game.ApplyPendingNetwork();
        Assert.Same(server, Get<ServerWorld>(game, "_server"));
    }

    [Fact]
    public void TheHostLeavesAMatchForAClosedGameOfHisOwn()
    {
        var game = Game();
        var port = FreePort();
        game.FrontendCommand(new FrontendAction("hostarena", Invariant($"DM|Eam2|{port}")));
        var match = Get<ServerWorld>(game, "_server");
        Assert.True(Until([game], () => match.WorldName == "Eam2" && InGame(game)));

        game.FrontendCommand(new FrontendAction("quittomenu"));
        // The frame under way still holds the match: the change waits for the next.
        Assert.Same(match, Get<ServerWorld>(game, "_server"));
        game.ApplyPendingNetwork();

        Assert.Equal(("MENU", ""), (Window(game).Name, Window(game).Error));
        var own = Get<ServerWorld>(game, "_server");
        Assert.NotSame(match, own);
        Assert.Equal((new ServerOptions().GameClass, "First"), (own.GameClass, own.WorldName));
        Assert.Null(Field(game, "_udp").GetValue(game));
        using (new LiteNetLibListener(port, IPAddress.Loopback)) { } // The port is free again.
        Assert.True(Until([game], () => InGame(game)));
    }

    [Fact]
    public void AGuestJoinsAnotherHostAndComesBackToAGameOfItsOwn()
    {
        var host = Game();
        var port = FreePort();
        host.FrontendCommand(new FrontendAction("hostarena", Invariant($"DM|Eam2|{port}")));
        Assert.True(Until([host], () => Get<ServerWorld>(host, "_server").WorldName == "Eam2" && InGame(host)));

        var guest = Game("Bob");
        Window(guest).Open(FrontendWindow.MultiplayerWindow);
        guest.FrontendCommand(new FrontendAction("join", Invariant($"127.0.0.1:{port}")));
        Assert.NotNull(Field(guest, "_server").GetValue(guest));
        guest.ApplyPendingNetwork();
        Assert.Null(Field(guest, "_server").GetValue(guest));
        Assert.True(Window(guest).IsGuest);
        Assert.True(Until([host, guest], () => InGame(guest) && Get<ClientWorld>(guest, "_client").WorldName == "Eam2"), Get<ServerSession>(guest, "_session").CloseReason);
        Assert.Equal(["Alice", "Bob"], Get<ServerNetwork>(host, "_network").Sessions.Select(session => session.Name).Order(StringComparer.Ordinal));

        guest.FrontendCommand(new FrontendAction("quittomenu"));
        guest.ApplyPendingNetwork();
        Assert.Equal(("MENU", false), (Window(guest).Name, Window(guest).IsGuest));
        Assert.Equal("First", Get<ServerWorld>(guest, "_server").WorldName);
        Assert.True(Until([host, guest], () => InGame(guest) && Get<ServerNetwork>(host, "_network").Sessions.Count == 1));
    }

    [Fact]
    public void ARefusedOrCancelledConnectionGivesTheOwnGameBack()
    {
        var game = Game();
        Window(game).Open(FrontendWindow.MultiplayerWindow);
        var own = Get<ServerWorld>(game, "_server");

        // An address that is none changes nothing but the message.
        game.FrontendCommand(new FrontendAction("join", "not an address:port"));
        game.ApplyPendingNetwork();
        Assert.NotEqual("", Window(game).Error);
        Assert.Same(own, Get<ServerWorld>(game, "_server"));

        game.FrontendCommand(new FrontendAction("join", Invariant($"127.0.0.1:{FreePort()}")));
        game.ApplyPendingNetwork();
        Assert.Null(Field(game, "_server").GetValue(game));
        game.FrontendCommand(new FrontendAction("canceljoin"));
        game.ApplyPendingNetwork();
        Assert.False(Window(game).IsGuest);
        Assert.Equal("First", Get<ServerWorld>(game, "_server").WorldName);
        Assert.True(Until([game], () => InGame(game)));
    }

    private DesktopGame Game(string name = "Alice")
    {
        var files = new ResourceManager(_install, TestWorld.Templates());
        files.AddWorld("First.xw", TestBsp.RoomWorld());
        files.AddWorld("Eam2.xw", TestBsp.RoomWorld());
        var preferences = new PlayerPreferences();
        preferences.SetPlayerName(name);
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3MainMenu *RGN 0,0,640,480 }
            *WINDOW OPTIONS { *CLASSNAME P3MenuOptions *RGN 0,0,640,480 }
            *WINDOW SELECTDIFFICULTY { *CLASSNAME P3Menu }
            *WINDOW LOADGAME { *CLASSNAME P3Menu }
            """), new TextLocalization([], cp1251: false, language: RemakeStrings.English));
        window.SetPreferences(preferences);

        var game = (DesktopGame)RuntimeHelpers.GetUninitializedObject(typeof(DesktopGame));
        GC.SuppressFinalize(game);
        Set(game, "_options", DesktopOptions.Parse([]));
        Set(game, "_preferences", preferences);
        Set(game, "_files", files);
        Set(game, "_frontend", window);
        Set(game, "_networkClock", new NetworkClock());
        Set(game, "_world", "First");
        Set(game, "_now", 1.0);
        Call(game, "SwitchNetwork", [null]);
        _games.Add(game);
        Assert.True(Until([game], () => InGame(game)), Get<ServerSession>(game, "_session").CloseReason);
        return game;
    }

    // The network's part of a frame, as Update has it.
    private static bool Until(DesktopGame[] games, Func<bool> done)
    {
        var limit = System.Diagnostics.Stopwatch.StartNew();
        while (limit.Elapsed < TimeSpan.FromSeconds(20))
        {
            foreach (var game in games)
            {
                if (Field(game, "_network").GetValue(game) is ServerNetwork network)
                {
                    network.ReceiveAll();
                    Get<ServerWorld>(game, "_server").Simulate();
                    network.SendUpdates();
                }

                (Field(game, "_connector").GetValue(game) as LiteNetLibConnector)?.Poll();
                var session = Get<ServerSession>(game, "_session");
                session.SendControls();
                session.ReceiveAll(new LocalClock());
            }

            if (done()) { return true; }
            Thread.Sleep(1);
        }

        return false;
    }

    private static int FreePort()
    {
        using var listener = new LiteNetLibListener(0, IPAddress.Loopback);
        return listener.Port;
    }

    private static bool InGame(DesktopGame game) => Get<ServerSession>(game, "_session").State == SessionState.InGame;

    private static FrontendWindow Window(DesktopGame game) => Get<FrontendWindow>(game, "_frontend");

    private static FieldInfo Field(DesktopGame game, string name) => game.GetType().GetField(name, Hidden)!;

    private static T Get<T>(DesktopGame game, string name) => (T)Field(game, name).GetValue(game)!;

    private static void Set(DesktopGame game, string name, object value) => Field(game, name).SetValue(game, value);

    private static void Call(DesktopGame game, string name, params object?[] arguments) => game.GetType().GetMethod(name, Hidden)!.Invoke(game, arguments);

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
