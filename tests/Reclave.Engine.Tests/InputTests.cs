using System.Buffers.Binary;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;
using Reclave.Protocol;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// What the server takes from clients (docs/architecture.md §Сервер, «Ввод от клиентов»;
/// the stage 4 network plan, step 5): garbage closes only the session that sent it; control
/// records of the wrong shape close it, repeats and cheats without leave go; variables are cleaned,
/// limited in number and cost credit, and MODEL is a player's character or the default one; chat
/// reaches everyone with only what prints, and a flood is cut; rcon needs the server's password; a
/// world change waits for the clients still loading or still to hear of it, up to its limit; a
/// connection without Hello and a client that takes nothing are let go; RATE widens a client's
/// updates.
/// </summary>
public class InputTests
{
    [Fact]
    public void ARecordIsOfItsTypesShape()
    {
        Assert.Null(ClientRules.Shape(ControlRecord.Command(ControlCommands.Kill)));
        Assert.Null(ClientRules.Shape(ControlRecord.Buttons(ControlButtons.Jump)));
        Assert.Null(ClientRules.Shape(ControlRecord.Look(0, 100, -100)));
        Assert.Null(ClientRules.Shape(ControlRecord.Move(new Vector3(1, -1, 0))));
        Assert.Null(ClientRules.Shape(new ControlRecord(ControlType.ActivateItem, "sword"u8)));
        Assert.Null(ClientRules.Shape(new ControlRecord(ControlType.SetPosition, Floats(1, 2, 3))));
        Assert.NotNull(ClientRules.Shape(new ControlRecord(ControlType.Command, [])));
        Assert.NotNull(ClientRules.Shape(new ControlRecord(ControlType.Buttons, [1, 2])));
        Assert.NotNull(ClientRules.Shape(new ControlRecord(ControlType.Look, [1, 2, 3, 4, 5, 6, 7, 8])));
        Assert.NotNull(ClientRules.Shape(new ControlRecord((ControlType)4, [])));
        Assert.NotNull(ClientRules.Shape(new ControlRecord((ControlType)200, [])));
        Assert.NotNull(ClientRules.Shape(new ControlRecord(ControlType.Move, Shorts(0, 257, 0))));
        Assert.NotNull(ClientRules.Shape(new ControlRecord(ControlType.SetPosition, Floats(1, float.NaN, 3))));
        Assert.NotNull(ClientRules.Shape(new ControlRecord(ControlType.SetPosition, Floats(float.PositiveInfinity, 0, 0))));
    }

    [Fact]
    public void CheatsAreTheCommandsAndTypesTheOriginalGuarded()
    {
        Assert.True(ClientRules.IsCheat(ControlRecord.Command(ControlCommands.Noclip)));
        Assert.True(ClientRules.IsCheat(ControlRecord.Command(ControlCommands.Noclip2)));
        Assert.True(ClientRules.IsCheat(ControlRecord.Command(ControlCommands.GiveAll)));
        Assert.True(ClientRules.IsCheat(ControlRecord.Command(103)));
        Assert.True(ClientRules.IsCheat(new ControlRecord(ControlType.Summon, "boss"u8)));
        Assert.True(ClientRules.IsCheat(new ControlRecord(ControlType.SetPosition, Floats(0, 0, 0))));
        Assert.False(ClientRules.IsCheat(ControlRecord.Command(ControlCommands.Kill)));
        Assert.False(ClientRules.IsCheat(ControlRecord.Command(ControlCommands.NextWeapon)));
        Assert.False(ClientRules.IsCheat(ControlRecord.Move(Vector3.UnitX)));
    }

    [Fact]
    public void NumbersGoForwardAroundTheCircle()
    {
        Assert.True(ClientRules.Follows(0, ControlQueue.NoNumber));
        Assert.True(ClientRules.Follows(5, 4));
        Assert.True(ClientRules.Follows(100, 4));
        Assert.True(ClientRules.Follows(0, ControlQueue.NoNumber - 1));
        Assert.True(ClientRules.Follows(3, ControlQueue.NoNumber - 2));
        Assert.False(ClientRules.Follows(4, 4));
        Assert.False(ClientRules.Follows(3, 4));
        Assert.False(ClientRules.Follows(ControlQueue.NoNumber - 1, 2));
        Assert.False(ClientRules.Follows(ControlQueue.NoNumber, 2));
    }

    [Fact]
    public void VariablesAreCleaned()
    {
        var clean = ClientRules.Clean(
        [
            new("NAME", "  Bob\u0007 the\nBold  "),
            new("MODEL", "Player_Paladin"),
            new("bad key", "x"),
            new("", "x"),
            new(new string('K', 40), "x"),
            new("TEAM", new string('t', 300)),
        ]);
        Assert.Equal(["NAME", "MODEL", "TEAM"], clean.Select(pair => pair.Key));
        Assert.Equal("Bob theBold", clean[0].Value);
        Assert.Equal(ClientRules.MaxValue, clean[2].Value.Length);
        Assert.Equal(ClientRules.MaxName, ClientRules.Clean([new("NAME", new string('n', 100))])[0].Value.Length);
        Assert.Equal(ClientRules.DefaultName, ClientRules.Clean([new("NAME", "\u0001 \u0002")])[0].Value);
        Assert.Equal(ClientRules.MaxRate, ClientRules.Rate("999999999"));
        Assert.Equal(0, ClientRules.Rate("-5"));
        Assert.Equal(0, ClientRules.Rate("fast"));
    }

    [Theory]
    [InlineData("a frame that runs past its message")]
    [InlineData("a frame of four gigabytes")]
    [InlineData("a message type nobody sends")]
    [InlineData("a second Hello")]
    [InlineData("a record of the wrong size")]
    [InlineData("a record of an unknown type")]
    [InlineData("a move longer than a step")]
    [InlineData("three hundred records")]
    [InlineData("a chat line of 300 characters")]
    [InlineData("a message of 70 KB")]
    [InlineData("bytes after the records")]
    public void GarbageClosesOnlyTheSessionThatSentIt(string garbage)
    {
        using var harness = new Harness(0, level: Level());
        var bad = harness.Connect("bad", As("bad"));
        var good = harness.Connect("good", As("good"));
        harness.Load();
        harness.Frame(2);
        Assert.True(bad.Connection.TrySend(Garbage(garbage)));
        for (var frame = 0; frame < 5; frame++)
        {
            harness.Frame();
        }

        var session = Assert.Single(harness.Network.Sessions);
        Assert.Equal("good", session.Name);
        Assert.Equal(SessionState.Closed, bad.State);
        Assert.Equal(SessionState.InGame, good.State);
        Assert.Null(harness.World.PlayerOf(bad.ClientId));
        TestWorld.AssertSame(harness.World, good.World, harness.World.PlayerOf(good.ClientId));
    }

    [Fact]
    public void AHelloOverTheLimitClosesTheSession()
    {
        using var harness = new Harness(0, level: Level());
        var big = harness.Connect("big", new ClientSessionOptions { Variables = [new("NAME", "big"), new("PAD", new string('p', 200))], Build = new string('b', 5000) });
        var good = harness.Connect("good", As("good"));
        for (var frame = 0; frame < 10; frame++)
        {
            harness.Frame(0);
        }

        Assert.Equal(SessionState.Closed, big.State);
        Assert.Equal(SessionState.InGame, good.State);
        Assert.Single(harness.Network.Sessions);
    }

    [Fact]
    public void ARepeatedRecordIsTakenOnce()
    {
        using var harness = new Harness(0, level: Level());
        var client = harness.Connect("a", As("a"));
        harness.Load();
        var player = harness.Network.Sessions[0].Player!;
        var move = ControlRecord.Move(Vector3.UnitX);
        move.Number = 7;
        move.Time = 10;
        Assert.True(client.Connection.TrySend(Controls(move, move)));
        var older = move;
        older.Number = 6;
        Assert.True(client.Connection.TrySend(Controls(older)));
        harness.Network.ReceiveAll();
        Assert.Equal(1, player.Queue.Count);
        Assert.Equal(7, player.LastReceived);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, true)]
    public void CheatsGoOnlyWhereTheHostLetsThem(bool cheats, bool cheatsRemote, bool remote, bool taken)
    {
        // The host's own queue is a trusted listener: --cheats is for it; the others need --cheats-remote.
        using var harness = new Harness(0, new ServerNetworkOptions { Cheats = cheats, CheatsRemote = cheatsRemote }, Level(), trusted: !remote);
        var client = harness.Connect("a", As("a"));
        var lines = new List<string>();
        client.ConsoleOutput = lines.Add;
        harness.Load();
        var player = harness.Network.Sessions[0].Player!;
        var noclip = ControlRecord.Command(ControlCommands.Noclip);
        var kill = ControlRecord.Command(ControlCommands.Kill);
        noclip.Number = 1;
        kill.Number = 2;
        var noclip2 = ControlRecord.Command(ControlCommands.Noclip2);
        noclip2.Number = 3;
        Assert.True(client.Connection.TrySend(Controls(noclip, kill, noclip2)));
        harness.Network.ReceiveAll();
        Assert.Equal(taken ? 3 : 1, player.Queue.Count);
        Assert.Equal(taken, player.Cheats);
        harness.Frame(0);
        Assert.Equal(taken ? 0 : 1, lines.Count(line => line.Contains("Cheats are not allowed", StringComparison.Ordinal)));
    }

    [Fact]
    public void AModelThatIsNoPlayersCharacterGivesTheDefaultOne()
    {
        using var harness = new Harness(0, level: Level());
        harness.Connect("lamp", As("lamp", "TEMPLATE_LAMP"));
        harness.Connect("fake", As("fake", "PLAYER_LAMP"));
        harness.Connect("light", As("light", "light"));
        harness.Connect("test", As("test"));
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        var characters = game.Records.Values.ToDictionary(record => record.Name, record => record.Character);
        Assert.Equal(GameObject.DefaultCharacter, characters["lamp"]);
        Assert.Equal(GameObject.DefaultCharacter, characters["fake"]);
        Assert.Equal(GameObject.DefaultCharacter, characters["light"]);
        Assert.Equal("Player_Test", characters["test"]);

        // The record's name changes with the client's variables (0x14).
        var client = harness.Clients[^1];
        client.SendVariables([new("NAME", "Tester\u0003")]);
        harness.Frame(0);
        Assert.Contains(game.Records.Values, record => record.Name == "Tester");
    }

    [Fact]
    public void AClientHasItsShareOfVariablesAndPaysForThem()
    {
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => TimeSpan.Zero }, Level());
        var client = harness.Connect("a", As("a"));
        harness.Load();
        var session = harness.Network.Sessions[0];
        client.SendVariables([.. Enumerable.Range(0, 100).Select(i => new KeyValuePair<string, string>($"V{i}", "x"))]);
        harness.Frame(0);
        Assert.Equal(ClientRules.MaxVariables, session.Variables.Count);

        // A name it has still changes.
        client.SendVariables([new("NAME", "b")]);
        harness.Frame(0);
        Assert.Equal("b", session.Name);
        Assert.Equal(ClientRules.MaxVariables, session.Variables.Count);

        // A burst of them is cut as chat is: two went, the rest of the credit goes now.
        for (var i = 0; i < 20; i++)
        {
            client.SendVariables([new("NAME", $"n{i}")]);
        }

        harness.Frame(0);
        Assert.Equal($"n{ClientRules.TextBurst - 3}", session.Name);
    }

    [Fact]
    public void ChatCarriesOnlyWhatPrints()
    {
        // No escapes for a terminal, no turned writing; a line of nothing printable goes nowhere.
        using var harness = new Harness(0, level: Level());
        var a = harness.Connect("a", As("a"));
        var heard = new List<string>();
        a.ConsoleOutput = heard.Add;
        harness.Load();
        a.Say("\u001b[2Jred\u202e");
        a.Say("\u0007\u0007");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(["a: [2Jred"], heard);
    }

    [Fact]
    public void ASilentConnectionIsRefusedAfterTheHelloWait()
    {
        // A connection that never says Hello holds a client's place until HelloWait is over.
        var now = TimeSpan.Zero;
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => now, MaxClients = 1 }, Level());
        var listener = new LoopbackListener();
        harness.Network.AddListener(listener);
        var silent = listener.Connect();
        harness.Frame(0);
        Assert.Equal(SessionState.Connecting, Assert.Single(harness.Network.Sessions).State);
        // ReviewV4 No.233 (N4-2): the default HelloWait is 3 s, so 2 s still holds the slot.
        now += TimeSpan.FromSeconds(2);
        harness.Frame(0);
        Assert.Single(harness.Network.Sessions);
        now += TimeSpan.FromSeconds(2);
        harness.Frame(0);
        Assert.Empty(harness.Network.Sessions);
        var reject = new System.Buffers.ArrayBufferWriter<byte>();
        Assert.True(silent.TryReceive(reject));
        Assert.Equal((byte)MessageType.Reject, reject.WrittenSpan[0]);

        // The place is free again.
        var client = harness.Connect("a", As("a"));
        harness.Load();
        Assert.Equal(SessionState.InGame, client.State);
    }

    [Fact]
    public void AClientThatTakesNothingIsLetGo()
    {
        var now = TimeSpan.Zero;
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => now }, Level());
        var quick = harness.Connect("quick", As("quick"));
        harness.Load();
        var listener = new LoopbackListener(new LoopbackLimits(2, 1 << 20));
        harness.Network.AddListener(listener);
        var deaf = new ServerSession(listener.Connect(), new ClientWorld(TestWorld.ClientClasses(), TestWorld.Files()), As("deaf"));
        deaf.Start();
        // ReviewV9 N9-1: it reads once, to answer the server's Challenge, and never again.
        harness.Frame();
        deaf.ReceiveAll(new LocalClock());
        for (var frame = 0; frame < 10; frame++)
        {
            harness.Frame();
        }

        var session = harness.Network.Sessions.Single(session => session.Name == "deaf");
        Assert.True(session.Refused > 0);
        now += TimeSpan.FromSeconds(9);
        harness.Frame();
        Assert.NotEqual(SessionState.Closed, session.State);
        now += TimeSpan.FromSeconds(2);
        harness.Frame();
        Assert.Equal(SessionState.Closed, session.State);
        Assert.Contains("took nothing", session.CloseReason, StringComparison.Ordinal);
        Assert.Equal(SessionState.InGame, quick.State);
        deaf.Dispose();
    }

    [Fact]
    public void ChatReachesEveryoneAndAFloodIsCut()
    {
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => TimeSpan.Zero }, Level());
        var a = harness.Connect("a", As("a"));
        var b = harness.Connect("b", As("b"));
        var heardA = new List<string>();
        var heardB = new List<string>();
        a.ConsoleOutput = heardA.Add;
        b.ConsoleOutput = heardB.Add;
        harness.Load();
        a.Say("hello");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(["a: hello"], heardA);
        Assert.Equal(["a: hello"], heardB);

        // A burst of twenty: the credit lets eight through, the sender hears once that it talks too much.
        for (var i = 0; i < 20; i++)
        {
            b.Say($"spam {i}");
        }

        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(ClientRules.TextBurst, heardA.Count(line => line.StartsWith("b: spam", StringComparison.Ordinal)));
        Assert.Equal(1, heardB.Count(line => line.StartsWith("Too many messages", StringComparison.Ordinal)));
        Assert.DoesNotContain(heardA, line => line.StartsWith("Too many messages", StringComparison.Ordinal));

        // Ten ticks give one line back.
        for (var tick = 0; tick < ClientRules.TextTicks; tick++)
        {
            harness.Frame();
        }

        b.Say("again");
        b.Say("and again");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Contains("b: again", heardA);
        Assert.DoesNotContain("b: and again", heardA);
    }

    // ReviewV12 E12-1: the credit came back by the world's ticks alone, so in a pause it never did.
    [Fact]
    public void TheCreditComesBackWhileTheWorldStands()
    {
        var now = TimeSpan.FromSeconds(1);
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => now }, Level());
        var client = harness.Connect("a", As("a"));
        var heard = new List<string>();
        client.ConsoleOutput = heard.Add;
        harness.Load();
        harness.World.PausedByHost = true;
        for (var i = 0; i < 20; i++) { client.Say($"spam {i}"); }
        harness.Frame(0);
        harness.Frame(0);
        int Said() => heard.Count(line => line.StartsWith("a: ", StringComparison.Ordinal));
        Assert.Equal(ClientRules.TextBurst, Said());

        // A second is twenty ticks of a world that runs: two lines.
        now += TimeSpan.FromSeconds(1);
        for (var i = 0; i < 5; i++) { client.Say($"later {i}"); }
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(ClientRules.TextBurst + 2, Said());
    }

    // X-5: the credit counted its ticks from the server's start, so the first line past the eight came
    // back up to nine ticks early.
    [Fact]
    public void TheCreditCountsFromTheFirstMessageItPaidFor()
    {
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => TimeSpan.Zero }, Level());
        harness.Connect("z", As("z")); harness.Load();
        while (harness.World.Tick % ClientRules.TextTicks != ClientRules.TextTicks - 1) { harness.Frame(1); }
        var client = harness.Connect("a", As("a"));
        var heard = new List<string>();
        client.ConsoleOutput = heard.Add;
        harness.Load();
        int Said() => heard.Count(line => line.StartsWith("a: ", StringComparison.Ordinal));
        void Say() { client.Say("line"); harness.Frame(0); harness.Frame(0); }
        for (var i = 0; i < ClientRules.TextBurst; i++) { Say(); }
        harness.Frame(ClientRules.TextTicks - 1);
        Say();
        Assert.Equal(ClientRules.TextBurst, Said());
        harness.Frame(1);
        Say();
        Assert.Equal(ClientRules.TextBurst + 1, Said());
    }

    // ReviewV11 C11-2: a guest's game commands have a credit of their own, and a flood of them is still cut.
    [Fact]
    public void AGuestsGameCommandsHaveACreditApartFromChat()
    {
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => TimeSpan.Zero }, Level(), trusted: false);
        var client = harness.Connect("a", As("a"));
        var heard = new List<string>();
        client.ConsoleOutput = heard.Add;
        harness.Load();
        int Told() => heard.Count(line => line.StartsWith("Too many messages", StringComparison.Ordinal));
        for (var i = 0; i < ClientRules.GameCommandBurst; i++) { client.GameCommand("cmd nothing"); }
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(0, Told());

        // Past it they are dropped, and the sender hears so once; chat still has its own credit.
        for (var i = 0; i < 20; i++) { client.GameCommand("cmd nothing"); }
        client.Say("hello");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(1, Told());
        Assert.Contains("a: hello", heard);

        // Two ticks give one command back, and no more.
        harness.Frame(ClientRules.GameCommandTicks);
        client.GameCommand("cmd nothing");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(1, Told());
        client.GameCommand("cmd nothing");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(2, Told());
    }

    [Fact]
    public void RconNeedsTheServersPassword()
    {
        using (var off = new Harness(0, level: Level()))
        {
            var client = off.Connect("a", As("a"));
            var lines = new List<string>();
            client.ConsoleOutput = lines.Add;
            off.Load();
            client.Command("", "pause");
            off.Frame(0);
            off.Frame(0);
            Assert.Equal(["rcon is off on this server."], lines);
            Assert.False(off.World.PausedByHost);
        }

        using var harness = new Harness(0, new ServerNetworkOptions { RconPassword = "secret" }, Level());
        var admin = harness.Connect("admin", As("admin"));
        var heard = new List<string>();
        admin.ConsoleOutput = heard.Add;
        harness.Load();
        admin.Command("asdf", "pause");
        admin.Command("secret", "pause");
        admin.Command("secret", "map Nowhere");
        admin.Command("secret", "quit");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal("Wrong rcon password.", heard[0]);
        Assert.Equal("The server is paused.", heard[1]);
        Assert.Equal("No world 'Nowhere'.", heard[2]);
        Assert.StartsWith("Unknown rcon command 'quit'", heard[3], StringComparison.Ordinal);
        Assert.True(harness.World.PausedByHost);
        Assert.True(admin.ServerPaused);
        admin.Command("secret", "pause 0");
        harness.Frame(0);
        harness.Frame(0);
        Assert.False(harness.World.PausedByHost);
        Assert.False(admin.ServerPaused);
    }

    [Fact]
    public void RconPasswordsAreComparedWhole()
    {
        // #103: hashed and compared in fixed time — but still only the very password matches.
        Assert.True(ClientRules.SamePassword("secret", "secret"));
        Assert.True(ClientRules.SamePassword("пароль", "пароль"));
        Assert.False(ClientRules.SamePassword("secreT", "secret"));
        Assert.False(ClientRules.SamePassword("secret ", "secret"));
        Assert.False(ClientRules.SamePassword("secre", "secret"));
        Assert.False(ClientRules.SamePassword("", "secret"));
        Assert.Equal(TimeSpan.Zero, ClientRules.RconWait(ClientRules.RconFreeTries));
        Assert.Equal(ClientRules.RconLock, ClientRules.RconWait(ClientRules.RconFreeTries + 1));
        Assert.Equal(ClientRules.RconLock * 4, ClientRules.RconWait(ClientRules.RconFreeTries + 3));
        Assert.Equal(ClientRules.RconLockMax, ClientRules.RconWait(ClientRules.RconFreeTries + 20));
        Assert.Equal(ClientRules.RconLockMax, ClientRules.RconWait(int.MaxValue));
    }

    [Fact]
    public void WrongRconPasswordsMakeTheirAddressWait()
    {
        // #103: past a few wrong passwords an address waits, longer with each, whatever it says
        // meanwhile and from whichever connection; the right one afterwards forgets its count. The
        // host's own queue never waits.
        var now = TimeSpan.Zero;
        using var harness = new Harness(0, new ServerNetworkOptions { RconPassword = "secret", Clock = () => now }, Level(), trusted: false);
        var guesser = harness.Connect("guesser", As("guesser"));
        var heard = new List<string>();
        guesser.ConsoleOutput = heard.Add;
        harness.Load();
        for (var i = 0; i <= ClientRules.RconFreeTries; i++)
        {
            guesser.Command($"guess{i}", "pause");
        }

        guesser.Command("secret", "pause");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(Enumerable.Repeat("Wrong rcon password.", ClientRules.RconFreeTries + 1), heard.Take(ClientRules.RconFreeTries + 1));
        Assert.Equal("Too many wrong rcon passwords: wait 1 s.", heard[^1]);
        Assert.False(harness.World.PausedByHost);

        // Another connection from the same address waits as well; past the wait the right password works.
        var other = harness.Connect("other", As("other"));
        var otherHeard = new List<string>();
        other.ConsoleOutput = otherHeard.Add;
        harness.Load();
        other.Command("secret", "pause");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(["Too many wrong rcon passwords: wait 1 s."], otherHeard);
        // ReviewV9 N9-3: a refused password, right or wrong, is not looked at and adds no wait; counted,
        // the three below would make the next wait 16 s, not 2.
        for (var i = 0; i < 3; i++)
        {
            guesser.Command("still-guessing", "pause");
        }

        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal("Too many wrong rcon passwords: wait 1 s.", heard[^1]);
        now += TimeSpan.FromSeconds(1.5);
        guesser.Command("guess", "pause");
        guesser.Command("secret", "pause");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal("Too many wrong rcon passwords: wait 2 s.", heard[^1]);
        now += TimeSpan.FromSeconds(2.5);
        guesser.Command("secret", "pause");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal("The server is paused.", heard[^1]);
        Assert.True(harness.World.PausedByHost);

        // The count is forgotten: a wrong password costs the address no wait again.
        other.Command("wrong", "pause 0");
        other.Command("secret", "pause 0");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(["Wrong rcon password.", "The server runs."], otherHeard[^2..]);

        using var host = new Harness(0, new ServerNetworkOptions { RconPassword = "secret", Clock = () => now }, Level());
        var own = host.Connect("host", As("host"));
        var ownHeard = new List<string>();
        own.ConsoleOutput = ownHeard.Add;
        host.Load();
        for (var i = 0; i < 6; i++)
        {
            own.Command("wrong", "pause");
        }

        own.Command("secret", "pause");
        host.Frame(0);
        host.Frame(0);
        Assert.Equal("The server is paused.", ownHeard[^1]);
    }

    [Fact]
    public void TheWrongRconPasswordsOfAtMostSoManyAddressesAreKept()
    {
        // ReviewV9 N9-3: the cap on the addresses remembered had no test. Past it the forgotten ones go
        // first, all of them; then the one wrong longest ago. Every session of the harness has one
        // address, so the other addresses are written into the table.
        var now = TimeSpan.FromHours(1);
        using var harness = new Harness(0, new ServerNetworkOptions { RconPassword = "secret", Clock = () => now }, Level(), trusted: false);
        var guesser = harness.Connect("guesser", As("guesser"));
        harness.Load();
        var type = typeof(ServerNetwork);
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic;
        var limit = (int)type.GetField(PrivateMembers.ServerNetwork.MaxRconAddresses, Hidden | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        var table = (System.Collections.IDictionary)type.GetField(PrivateMembers.ServerNetwork.RconStrikesField, Hidden | System.Reflection.BindingFlags.Instance)!.GetValue(harness.Network)!;
        var strike = type.GetNestedType(PrivateMembers.ServerNetwork.RconStrikes, Hidden)!;
        for (var i = 0; i < limit; i++)
        {
            var last = i < 10 ? now - ClientRules.RconForget : now - TimeSpan.FromMilliseconds(limit - i);
            table[$"10.0.{i / 256}.{i % 256}"] = Activator.CreateInstance(strike, 1, last, last);
        }

        guesser.Command("wrong", "pause");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(limit - 10 + 1, table.Count);
        Assert.False(table.Contains("10.0.0.9"));
        Assert.True(table.Contains("10.0.0.10"));

        for (var i = 0; i < 9; i++)
        {
            table[$"10.9.0.{i}"] = Activator.CreateInstance(strike, 1, now, now);
        }

        guesser.Command("wrong", "pause");
        harness.Frame(0);
        harness.Frame(0);
        Assert.Equal(limit - 1, table.Count);
        Assert.False(table.Contains("10.0.0.10"));
        Assert.True(table.Contains("10.0.0.11"));
    }

    [Fact]
    public void AWorldChangeWaitsForTheClientsStillLoadingUpToItsLimit()
    {
        var now = TimeSpan.Zero;
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => now }, Level());
        var quick = harness.Connect("quick", As("quick"));
        harness.Load();

        // A client that will not read for a while: it said Hello and loads as slowly as it likes.
        var listener = new LoopbackListener();
        harness.Network.AddListener(listener);
        var slow = new ServerSession(listener.Connect(), new ClientWorld(TestWorld.ClientClasses(), TestWorld.Files()), As("slow"));
        slow.Start();
        // ReviewV9 N9-1: it reads once, to answer the server's Challenge.
        harness.Frame(0);
        slow.ReceiveAll(new LocalClock());
        harness.Frame(0);
        harness.World.ChangeWorld("Synthetic", Level());
        for (var frame = 0; frame < 10; frame++)
        {
            harness.Frame();
        }

        // The quick one is in the game, the world waits for the slow one.
        Assert.Equal(SessionState.InGame, quick.State);
        Assert.True(harness.World.PausedForLoading);
        var tick = harness.World.Tick;
        now += TimeSpan.FromSeconds(29);
        harness.Frame();
        Assert.True(harness.World.PausedForLoading);
        Assert.Equal(tick, harness.World.Tick);

        // Thirty seconds on it goes without it.
        now += TimeSpan.FromSeconds(2);
        harness.Frame();
        Assert.False(harness.World.PausedForLoading, string.Join("; ", harness.Network.Sessions.Select(session => $"{session.Name} {session.State}")));
        Assert.Equal(tick + 1, harness.World.Tick);
        Assert.Equal(SessionState.InGame, quick.State);

        // The slow one enters later, as any late client.
        for (var frame = 0; frame < 20 && slow.State != SessionState.InGame; frame++)
        {
            slow.ReceiveAll(new LocalClock());
            harness.Frame();
        }

        Assert.Equal(SessionState.InGame, slow.State);
        slow.Dispose();

        // When everyone loads in time, the wait ends with the last one: a frame tells the client of the
        // new world, then it loads.
        harness.World.ChangeWorld("Synthetic", Level());
        harness.Frame(0);
        harness.Load();
        Assert.False(harness.World.PausedForLoading, "after everyone loaded: " + string.Join("; ", harness.Network.Sessions.Select(session => $"{session.Name} {session.State}")));
    }

    [Fact]
    public void AWorldChangeWaitsForAClientThatDidNotHearOfItYet()
    {
        // A client in the game whose transport is full when the world changes hears of the new world
        // late; the world waits for it as for one loading.
        var now = TimeSpan.Zero;
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => now }, Level());
        var quick = harness.Connect("quick", As("quick"));
        var listener = new LoopbackListener(new LoopbackLimits(2, 1 << 20));
        harness.Network.AddListener(listener);
        var lazy = new ServerSession(listener.Connect(), new ClientWorld(TestWorld.ClientClasses(), TestWorld.Files()), As("lazy"));
        lazy.Start();
        for (var frame = 0; frame < 100 && (lazy.State != SessionState.InGame || quick.State != SessionState.InGame); frame++)
        {
            harness.Frame(0);
            lazy.ReceiveAll(new LocalClock());
        }

        Assert.Equal(SessionState.InGame, lazy.State);
        Assert.Equal(SessionState.InGame, quick.State);

        // It stops reading: its transport fills up before the world changes.
        for (var frame = 0; frame < 5; frame++)
        {
            harness.Frame();
        }

        harness.World.ChangeWorld("Synthetic", Level());
        for (var frame = 0; frame < 10; frame++)
        {
            harness.Frame();
        }

        Assert.Equal(SessionState.InGame, quick.State);
        Assert.True(harness.World.PausedForLoading, string.Join("; ", harness.Network.Sessions.Select(session => $"{session.Name} {session.State}")));

        // Once it reads, it hears of the world, loads it, and the world goes on.
        for (var frame = 0; frame < 100 && harness.World.PausedForLoading; frame++)
        {
            lazy.ReceiveAll(new LocalClock());
            harness.Frame();
        }

        Assert.False(harness.World.PausedForLoading);
        Assert.Equal(SessionState.InGame, harness.Network.Sessions.Single(session => session.Name == "lazy").State);
        lazy.Dispose();
    }

    [Fact]
    public void ALoaderThatLeavesEndsTheWait()
    {
        var now = TimeSpan.Zero;
        using var harness = new Harness(0, new ServerNetworkOptions { Clock = () => now }, Level());
        harness.Connect("quick", As("quick"));
        harness.Load();
        var listener = new LoopbackListener();
        harness.Network.AddListener(listener);
        var slow = new ServerSession(listener.Connect(), new ClientWorld(TestWorld.ClientClasses(), TestWorld.Files()), As("slow"));
        slow.Start();
        // ReviewV9 N9-1: it reads once, to answer the server's Challenge.
        harness.Frame(0);
        slow.ReceiveAll(new LocalClock());
        harness.Frame(0);
        harness.World.ChangeWorld("Synthetic", Level());
        for (var frame = 0; frame < 5; frame++)
        {
            harness.Frame(0);
        }

        Assert.True(harness.World.PausedForLoading);
        slow.Disconnect("bored");
        harness.Frame(0);
        Assert.False(harness.World.PausedForLoading);
    }

    [Fact]
    public void RateWidensAClientsUpdates()
    {
        // A budget of 200 bytes a tick: the client without RATE needs several updates for a new
        // world's worth of changes, one with 40 000 bytes a second (2 000 a tick) one.
        using var harness = new Harness(0, new ServerNetworkOptions { UpdateBudget = 200 }, Level(stopTick: 1));
        harness.Connect("narrow", As("narrow"));
        harness.Connect("wide", new ClientSessionOptions { Variables = [new("NAME", "wide"), new("MODEL", "Player_Test"), new("RATE", "40000")], Build = "tests" });
        harness.Load();
        foreach (var obj in harness.World.Objects.Where(obj => obj.ClassName == "LIGHT" || obj.ClassName == "model").ToList())
        {
            harness.World.Physics.PlaceAt(obj.Index, obj.Core.Position + new Vector3(1, 2, 3));
        }

        harness.Frame();
        var narrow = harness.Network.Sessions.Single(session => session.Name == "narrow");
        var wide = harness.Network.Sessions.Single(session => session.Name == "wide");
        Assert.Equal(40000, wide.Rate);
        Assert.Equal(0, narrow.Rate);
        Assert.True(wide.LastRecords > narrow.LastRecords, $"wide {wide.LastRecords}, narrow {narrow.LastRecords}");
        for (var frame = 0; frame < 40; frame++)
        {
            harness.Frame();
        }

        Assert.All(harness.Clients, client => TestWorld.AssertSame(harness.World, client.World, harness.World.PlayerOf(client.ClientId)));
    }

    // The garbage of a case, as one transport message.
    private static byte[] Garbage(string garbage)
    {
        var writer = new NetWriter(256);
        switch (garbage)
        {
            case "a frame that runs past its message":
                writer.WriteByte((byte)MessageType.Controls);
                writer.WriteUInt32(100);
                writer.WriteBytes([1, 2, 3]);
                break;
            case "a frame of four gigabytes":
                writer.WriteByte((byte)MessageType.Say);
                writer.WriteUInt32(uint.MaxValue);
                break;
            case "a message type nobody sends":
                MessageFrame.WriteEmpty(ref writer, (MessageType)99);
                break;
            case "a second Hello":
                new Hello(0, "again", []).Write(ref writer);
                break;
            case "a record of the wrong size":
                return Controls(new ControlRecord(ControlType.Buttons, [1, 2]));
            case "a record of an unknown type":
                return Controls(new ControlRecord((ControlType)4, [1]));
            case "a move longer than a step":
                return Controls(new ControlRecord(ControlType.Move, Shorts(1000, 0, 0)));
            case "three hundred records":
                return Controls([.. Enumerable.Range(0, 300).Select(i => ControlRecord.Buttons(ControlButtons.None))]);
            case "a chat line of 300 characters":
                new Say(new string('x', 300), false).Write(ref writer);
                break;
            case "a message of 70 KB":
                var at = MessageFrame.Begin(ref writer, MessageType.Say);
                writer.WriteString(new string('x', 70 * 1024));
                writer.WriteBoolean(false);
                MessageFrame.End(ref writer, at);
                break;
            case "bytes after the records":
                var controls = MessageFrame.Begin(ref writer, MessageType.Controls);
                writer.WriteVarUInt32(1);
                ControlRecord.Buttons(ControlButtons.None).Write(ref writer);
                writer.WriteBytes([9, 9]);
                MessageFrame.End(ref writer, controls);
                break;
            default:
                throw new ArgumentException(garbage, nameof(garbage));
        }

        return writer.Written.ToArray();
    }

    private static byte[] Controls(params ControlRecord[] records)
    {
        var writer = new NetWriter(64);
        var at = MessageFrame.Begin(ref writer, MessageType.Controls);
        writer.WriteVarUInt32((uint)records.Length);
        foreach (var record in records)
        {
            record.Write(ref writer);
        }

        MessageFrame.End(ref writer, at);
        return writer.Written.ToArray();
    }

    private static byte[] Shorts(short x, short y, short z)
    {
        var data = new byte[6];
        BinaryPrimitives.WriteInt16LittleEndian(data, x);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(2), y);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(4), z);
        return data;
    }

    private static byte[] Floats(float x, float y, float z)
    {
        var data = new byte[12];
        BinaryPrimitives.WriteSingleLittleEndian(data, x);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(4), y);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(8), z);
        return data;
    }

    private static List<RegistryNode> Level(int stopTick = 0) =>
        [.. TestWorld.Level(stopTick), TestWorld.Node("start", ("CLASSNAME", "info_player_start"), ("ORIGIN", "30,40,50"))];

    private static ClientSessionOptions As(string name, string model = "Player_Test") => new()
    {
        Variables = [new KeyValuePair<string, string>("NAME", name), new KeyValuePair<string, string>("MODEL", model)],
        Build = "tests",
    };
}
