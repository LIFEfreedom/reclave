using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// Ремейк: подсветка союзников-игроков за стенами — сторона персонажа с сервера, выбор союзника
/// клиентом, цвет вокруг моделей союзника, обход портального отсечения и настройка страницы «Remake».
/// </summary>
public sealed class AllyHighlightTests
{
    [Fact]
    public void AllySideSharesTheWeaponModelsPositionWithoutTouchingItsFields()
    {
        var state = new CharacterState { WeaponModel = 0x1234, LoadedArrowModel = 0x5678, LoadedArrowCount = 9 };
        state.AllySide = 0x81;
        Assert.Equal((0x1234, 0x5678, 9), (state.WeaponModel, state.LoadedArrowModel, state.LoadedArrowCount));
        Assert.Equal(0x81, state.AllySide);
        state.WeaponModel = 0xFFFF; state.LoadedArrowModel = 0xFFFF; state.LoadedArrowCount = 0xFF;
        Assert.Equal(0x81, state.AllySide);
        state.AllySide = 0;
        Assert.Equal((0xFFFF, 0xFFFF, 0xFF), (state.WeaponModel, state.LoadedArrowModel, state.LoadedArrowCount));
        Assert.Equal(0xFF_FFFF_FFFFUL, state.WeaponModels);
    }

    [Fact]
    public void OnlyAnotherPlayerOfTheSameTeamIsAnAlly()
    {
        using var play = Play();
        var (hero, guest, friend, enemy, monster) = Characters(play);
        Assert.Equal(1, Side(hero));
        Assert.Equal(1, Side(guest));
        Assert.Equal(1, Side(friend));
        Assert.Equal(2, Side(enemy));
        Assert.Equal(0, Side(monster));
        // Сервер ставит сторону только в копию для клиентов.
        Assert.Equal(0, Assert.IsType<CharacterObject>(play.Server[guest.Index]).State.AllySide);

        Assert.True(CharacterClient.IsAlly(guest, play.Client));
        // NPC своей команды — не игрок: в одиночной игре подсвечивать некого.
        Assert.False(CharacterClient.IsAlly(friend, play.Client));
        Assert.False(CharacterClient.IsAlly(enemy, play.Client));
        Assert.False(CharacterClient.IsAlly(monster, play.Client));
        Assert.False(CharacterClient.IsAlly(hero, play.Client));
    }

    [Fact]
    public void AnAllyIsDrawnInsideTheHighlightAndOthersOutsideIt()
    {
        using var play = Play();
        var (_, guest, friend, _, _) = Characters(play);
        var sink = new RecordingSink { On = true };
        guest.Class.OnRender(guest, play.Client, sink);
        Assert.Equal("highlight", sink.Events[0]);
        Assert.Contains(sink.Events, e => e is "skinned" or "model");
        Assert.Equal("clear", sink.Events[^1]);
        Assert.Equal(CharacterClient.AllyHighlight, sink.Colors[0]);
        Assert.Equal(Vector4.Zero, sink.Colors[^1]);
        Assert.True(sink.Colors[0].Y > sink.Colors[0].X && sink.Colors[0].Y > sink.Colors[0].Z, "подсветка зелёная");

        sink = new RecordingSink { On = true };
        friend.Class.OnRender(friend, play.Client, sink);
        Assert.DoesNotContain("highlight", sink.Events);

        sink = new RecordingSink { On = false };
        guest.Class.OnRender(guest, play.Client, sink);
        Assert.DoesNotContain("highlight", sink.Events);
    }

    [Fact]
    public void AnAllyOutsideThePortalViewIsStillDrawnWhileTheHighlightIsOn()
    {
        using var play = Play();
        var (_, guest, friend, _, _) = Characters(play);
        var sink = new RecordingSink { On = true, Hidden = true };
        play.Client.Render(sink);
        Assert.Contains(guest.Index, sink.Rendered);
        Assert.DoesNotContain(friend.Index, sink.Rendered);

        sink = new RecordingSink { On = false, Hidden = true };
        play.Client.Render(sink);
        Assert.DoesNotContain(guest.Index, sink.Rendered);
    }

    [Fact]
    public void RemakeOptionStartsOnAndRoundTripsLocally()
    {
        Assert.True(new PlayerPreferences().AllyHighlight);
        Assert.Equal(1, new PlayerPreferences().OptionValue(31));
        Assert.True(new SceneSettings().AllyHighlight);
        var root = Path.Combine(Path.GetTempPath(), "reclave-ally-highlight-" + Guid.NewGuid());
        try
        {
            var original = Path.Combine(root, "Sbz1"); Directory.CreateDirectory(original);
            var local = Path.Combine(root, "local.cfg");
            var preferences = PlayerPreferences.Load(local, original);
            Assert.True(preferences.AllyHighlight);
            preferences.SetOption(31, 0); Assert.False(preferences.AllyHighlight);
            preferences.Save(local); Assert.Contains("REMAKE_ALLYHIGHLIGHT=0", File.ReadAllLines(local));
            Assert.False(PlayerPreferences.Load(local, original).AllyHighlight);
            File.WriteAllText(local, "REMAKE_ALLYHIGHLIGHT=1\n"); Assert.True(PlayerPreferences.Load(local, original).AllyHighlight);
            var settings = new SceneSettings();
            settings.ApplyRemakeOptions(preferences); Assert.False(settings.AllyHighlight);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RemakeSectionSwitchesAllyHighlightOnAndOff()
    {
        var preferences = new PlayerPreferences(); var window = OptionsWindowTests.Window(preferences);
        window.Select("OPTION_GROUP_6"); window.Select("OPTION_31");
        Assert.Null(window.AdjustOption(1));
        Assert.Equal(new FrontendAction("option", "31"), window.AdjustOption(-1)); Assert.False(preferences.AllyHighlight);
        Assert.Null(window.AdjustOption(-1));
        Assert.Equal(new FrontendAction("option", "31"), window.AdjustOption(1)); Assert.True(preferences.AllyHighlight);
    }

    private static GamePlay Play()
    {
        var play = GamePlay.With([("MODEL", "allybox"), ("TEAM", "0")],
            files => files.AddXmd("XMD:allybox", CombatTests.Model([], [Vector3.Zero])),
            [Npc("friend", "40,40,1", "0"), Npc("enemy", "40,-40,1", "1"), Npc("monster", "-40,40,1", "-1")]);
        // Второй игрок кооператива с тем же шаблоном героя — команда 0, как у хозяина.
        play.Harness.Connect("guest", new ClientSessionOptions
        {
            Variables = [new("NAME", "guest"), new("MODEL", "PLAYER_HERO")],
            Build = "tests",
        });
        for (var frame = 0; frame < 40 && Guest(play) is null; frame++) { play.Frame(); }
        for (var frame = 0; frame < 4; frame++) { play.Frame(); }
        return play;
    }

    private static CharacterObject? Guest(GamePlay play) => play.Server.Objects.OfType<CharacterObject>()
        .FirstOrDefault(c => c.State.PlayerNumber >= 0 && c.Index != play.Client.PlayerObject && play.Client[c.Index] is not null);

    private static RegistryNode Npc(string name, string origin, string team) => TestWorld.Node(name,
        ("CLASSNAME", "Character"), ("TARGETNAME", name), ("ORIGIN", origin), ("MODEL", "allybox"), ("TEAM", team),
        ("PHYS_NOGRAVITY", "1"), ("AI_ONSTART_PAUSE", "1"));

    private static (ClientObject Hero, ClientObject Guest, ClientObject Friend, ClientObject Enemy, ClientObject Monster) Characters(GamePlay play)
    {
        ClientObject Named(string name) => play.Client[Assert.IsType<CharacterObject>(Assert.Single(play.Server.FindAll(name))).Index]!;
        var guest = Assert.IsType<CharacterObject>(Guest(play));
        return (play.Client[play.Client.PlayerObject]!, play.Client[guest.Index]!, Named("friend"), Named("enemy"), Named("monster"));
    }

    private static int Side(ClientObject obj) => MemoryMarshal.AsRef<CharacterState>(obj.State.AsSpan()).AllySide;

    private sealed class RecordingSink : IRenderSink
    {
        public bool On;
        public bool Hidden;
        public List<string> Events { get; } = [];
        public List<Vector4> Colors { get; } = [];
        public List<int> Rendered { get; } = [];
        public bool HighlightsOccluded => On;
        public bool IsVisible(ClientObject obj) => !Hidden;
        public void SetOccludedHighlight(Vector4 color) { Events.Add(color == Vector4.Zero ? "clear" : "highlight"); Colors.Add(color); }
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Events.Add("model");
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) => Events.Add("skinned");
        // Тень есть у каждого нарисованного тела (с позой и без): по ней видно, кого рисовали.
        public void AddCharacterShadow(in CharacterShadow shadow) => Rendered.Add(shadow.Instance / 4);
    }
}
