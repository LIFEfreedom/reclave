using System.Numerics;
using Microsoft.Xna.Framework.Input;
using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;

namespace Reclave.Engine.Tests;

/// <summary>Раскладка, настройки, BINDINGS и подсказки геймпада ремейка (decisions.md 70).</summary>
public sealed class GamePadSupportTests
{
    private static GamePadState Pad(Buttons buttons, XnaVector2 left = default, XnaVector2 right = default, float leftTrigger = 0, float rightTrigger = 0)
        => new(left, right, leftTrigger, rightTrigger, buttons);

    [Fact]
    public void PadLayoutDefaultsToTheFormerFixedOneAndMovesAButtonOffItsPreviousAction()
    {
        var settings = new PlayerPreferences();
        Assert.Equal("PAD_A", settings.PadBinding("KB_JUMP")); Assert.Equal("PAD_RT", settings.PadBinding("KB_WEAPON_USE"));
        Assert.Equal("", settings.PadBinding("KB_MOVE_FWD")); Assert.False(PlayerPreferences.PadBindable("KB_MOVE_FWD"));
        settings.SetPadBinding("KB_DRINK_POTION", "pad_a");
        Assert.Equal("PAD_A", settings.PadBinding("KB_DRINK_POTION")); Assert.Equal("", settings.PadBinding("KB_JUMP"));
        Assert.Throws<ArgumentException>(() => settings.SetPadBinding("KB_MOVE_FWD", "PAD_B"));
        Assert.Throws<ArgumentException>(() => settings.SetPadBinding("KB_JUMP", "PAD_START"));
        settings.ResetBindings();
        Assert.Equal("PAD_A", settings.PadBinding("KB_JUMP")); Assert.Equal("PAD_X", settings.PadBinding("KB_DRINK_POTION"));
    }

    [Fact]
    public void PadSettingsSurviveTheFileAndKeepTheirLimits()
    {
        var directory = Path.Combine(Path.GetTempPath(), "reclave-pad-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "User.cfg");
        try
        {
            var settings = new PlayerPreferences();
            settings.SetPadBinding("KB_JUMP", "PAD_LS"); settings.SetPadBinding("KB_CROUCH", "");
            settings.SetOption(33, 25); settings.SetOption(34, 1); settings.SetOption(35, 2);
            Assert.Equal(20, settings.OptionValue(33)); Assert.Equal(0.1f, settings.PadDeadZoneFraction, 5);
            settings.Save(path);
            var text = File.ReadAllText(path);
            Assert.Contains("REMAKE_PAD_KB_JUMP=PAD_LS", text, StringComparison.Ordinal);
            Assert.Contains("REMAKE_PADLOOKSPEED=20", text, StringComparison.Ordinal);
            var loaded = PlayerPreferences.Load(path);
            Assert.Equal("PAD_LS", loaded.PadBinding("KB_JUMP")); Assert.Equal("", loaded.PadBinding("KB_CROUCH"));
            Assert.Equal(20, loaded.PadLookSpeed); Assert.True(loaded.PadInvertY); Assert.Equal(2, loaded.PadDeadZone);
            Assert.False(loaded.Changed);
            File.WriteAllLines(path, ["REMAKE_PAD_KB_JUMP=PAD_START", "REMAKE_PAD_KB_MOVE_FWD=PAD_A", "REMAKE_PADLOOKSPEED=0", "REMAKE_PADDEADZONE=x"]);
            var odd = PlayerPreferences.Load(path);
            Assert.Equal("PAD_A", odd.PadBinding("KB_JUMP")); Assert.Equal(1, odd.PadLookSpeed); Assert.Equal(PlayerPreferences.DefaultPadDeadZone, odd.PadDeadZone);
        }
        finally { if (Directory.Exists(directory)) { Directory.Delete(directory, recursive: true); } }
    }

    [Fact]
    public void GameplayFollowsThePadLayout()
    {
        var settings = new PlayerPreferences(); settings.SetPadBinding("KB_JUMP", "PAD_RB");
        var queue = new ControlQueue(); var input = new ControlInput(queue);
        DesktopBindings.Update(settings, input, default, default, default, default, 1, Pad(Buttons.A | Buttons.RightShoulder));
        input.Update(1);
        Assert.Equal(ControlButtons.Jump, input.Buttons);
        Assert.DoesNotContain(Enumerable.Range(0, queue.Count).Select(i => queue[i]), r => r.Type == ControlType.Command && r[0] == ControlCommands.NextWeapon);
    }

    [Fact]
    public void MenusGetDeleteFromXAndSpaceFromYButAFieldWaitingForAButtonOnlyHearsStartAndBack()
    {
        Assert.Equal(230, Assert.Single(DesktopGamePad.GuiPresses(Pad(Buttons.X), default)));
        Assert.Equal(231, Assert.Single(DesktopGamePad.GuiPresses(Pad(Buttons.Y), default)));
        Assert.Equal(Keys.Delete, DesktopGamePad.GuiKey(230, true)); Assert.Equal(Keys.Space, DesktopGamePad.GuiKey(231, true));
        Assert.Null(DesktopGamePad.GuiKey(230, false)); Assert.Null(DesktopGamePad.GuiKey(231, false));
        Assert.Null(DesktopGamePad.GuiKey(228, true, capture: true)); Assert.Null(DesktopGamePad.GuiKey(229, true, capture: true));
        Assert.Equal(Keys.Escape, DesktopGamePad.GuiKey(233, true, capture: true));
        Assert.Equal("PAD_B", DesktopGamePad.Capture(Pad(Buttons.B), default));
        Assert.Equal("PAD_LT", DesktopGamePad.Capture(Pad(0, leftTrigger: 1), default));
        Assert.Null(DesktopGamePad.Capture(Pad(Buttons.B), Pad(Buttons.B)));
        Assert.Null(DesktopGamePad.Capture(Pad(Buttons.Start), default));
    }

    [Fact]
    public void DeadZoneZeroesSmallTiltAndStretchesTheRest()
    {
        var state = DesktopGamePad.ApplyDeadZone(Pad(0, new XnaVector2(0.2f, 0.625f)), 0.25f);
        Assert.Equal(0, state.ThumbSticks.Left.X); Assert.Equal(0.5f, state.ThumbSticks.Left.Y, 4);
        Assert.Equal(1, DesktopGamePad.ApplyDeadZone(Pad(0, new XnaVector2(1, 0)), 0.25f).ThumbSticks.Left.X, 4);
    }

    [Fact]
    public void PadLookHasItsOwnSpeedAndInversionWhateverTheMouseSettings()
    {
        var pad = Pad(0, right: new XnaVector2(1, 1));
        Assert.Equal(new Vector2(150, -150), DesktopGamePad.Look(pad, 0.1, 10, invertY: false, 0.0005f, 0.0005f));
        var mouse = new PresentationSettings(MouseSensitivity: 20, InvertMouseY: true);
        var look = DesktopGamePad.Look(pad, 0.1, 10, invertY: false, mouse.MouseSpeedX, mouse.MouseSpeedY);
        Assert.Equal(150, look.X * mouse.MouseSpeedX / 0.0005f, 3); Assert.Equal(-150, look.Y * mouse.MouseSpeedY / 0.0005f, 3);
        Assert.Equal(-300, DesktopGamePad.Look(pad, 0.1, 20, invertY: true, 0.0005f, 0.0005f).Y * -1, 3);
    }

    [Fact]
    public void TheLastDeviceUsedDecidesWhetherThePadIsActive()
    {
        Assert.True(DesktopGamePad.ActiveDevice(false, Pad(Buttons.A), default, default, default, default, default, pointerFree: true));
        Assert.True(DesktopGamePad.ActiveDevice(true, default, default, default, default, default, default, pointerFree: true));
        Assert.False(DesktopGamePad.ActiveDevice(true, default, default, new KeyboardState(Keys.W), default, default, default, pointerFree: false));
        var moved = new MouseState(5, 0, 0, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        Assert.False(DesktopGamePad.ActiveDevice(true, default, default, default, default, moved, default, pointerFree: true));
        Assert.True(DesktopGamePad.ActiveDevice(true, default, default, default, default, moved, default, pointerFree: false));
    }

    private static FrontendWindow Bindings(PlayerPreferences settings)
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW OPTIONS { *CLASSNAME P3MenuOptions }
            *WINDOW BINDINGS { *CLASSNAME P3MenuBindings
                *WINDOW { *CLASSNAME P3BindingEdit *RGN 374,60,113,20 *ID KB_MOVE_FWD }
                *WINDOW { *CLASSNAME P3BindingEdit *RGN 374,88,113,20 *ID KB_JUMP }
            }
            """), new TextLocalization([]));
        window.SetPreferences(settings); window.Open("OPTIONS"); window.CompleteMenuVideo(window.OptionsAnimation!.Background, 0);
        window.Select("OPTION_GROUP_0"); window.Select("OPTION_BINDINGS"); window.CompleteMenuVideo(window.OptionsAnimation.Background, 0);
        return window;
    }

    [Fact]
    public void BindingsShowAndEditThePadLayoutWhileThePadIsActive()
    {
        var settings = new PlayerPreferences(); var window = Bindings(settings);
        Assert.Contains(Texts(window), text => text == "§Z20SPACE");
        window.GamePadActive = true;
        Assert.Contains(Texts(window), text => text == "§Z20A"); Assert.Contains(Texts(window), text => text == "§Z20STICK");
        window.Select("KB_JUMP"); var padStatus = window.Status;
        window.GamePadActive = false; Assert.NotEqual(padStatus, window.Status); window.GamePadActive = true;
        Assert.Equal(padStatus, window.Status);
        Assert.Equal(new FrontendAction("binding", "KB_JUMP"), window.CaptureBinding("PAD_DPADUP"));
        Assert.Equal("PAD_DPADUP", settings.PadBinding("KB_JUMP")); Assert.Equal("SPACE", settings.Binding("KB_JUMP"));
        Assert.Contains(Texts(window), text => text == "§Z20D-UP");
        window.Select("KB_MOVE_FWD"); Assert.Null(window.CaptureBinding("PAD_B"));
        Assert.Equal("", window.BindingCapture); Assert.Equal("W", settings.Binding("KB_MOVE_FWD"));
        window.Select("KB_JUMP"); Assert.NotNull(window.CaptureBinding("J"));
        Assert.Equal("J", settings.Binding("KB_JUMP")); Assert.Equal("PAD_DPADUP", settings.PadBinding("KB_JUMP"));
    }

    private static List<string> Texts(FrontendWindow window)
    {
        var sink = new Overlay(); window.Render(sink, 10); return sink.Labels.Select(label => label.Text).ToList();
    }

    private static FrontendWindow Pause() => new(RegistryText.Parse("""
        *WINDOW GAMEMENU_CAMPAIGN { *CLASSNAME P3GameMenu
            *WINDOW { *CLASSNAME P3Button *ID Resume *RGN 210,240,220,20 *P3COMMAND 26 *ABUTTONHELP "§LMENU_RESUME" *BBUTTONHELP "§LMENU_BACK" *NO_PAINT_BACKGROUND }
            *WINDOW { *CLASSNAME P3Button *ID Map *RGN 210,315,220,20 *P3COMMAND 2 *ABUTTONHELP "§LMENU_RESUME" *BBUTTONHELP "§LMENU_BACK" *NO_PAINT_BACKGROUND }
        }
        *PAD_BUTTON_DESCRIPTOR
        {
            *BICONSURFACE "GUI_Button_B_32"
            *AICONSURFACE "GUI_Button_A_32"
            *BICONPOSITION 15, 433
            *AICONPOSITION 592, 433
            *BTEXTCONFIG "§Z20"
            *ATEXTCONFIG "§Z20"
            *BTEXTPOSITION 48, 423
            *ATEXTPOSITION 592, 423
        }
        """), new TextLocalization(new Dictionary<string, string> { ["MENU_RESUME"] = "Продолжить", ["MENU_BACK"] = "Назад" }));

    [Fact]
    public void PauseMenuShowsTheFocusedButtonsPadHintsOnlyWhileThePadIsActive()
    {
        var window = Pause(); window.OpenPause(true, 2, worldReady: true); window.Update(1);
        var sink = new Overlay(); window.Render(sink, 1);
        Assert.DoesNotContain(sink.Images, image => image.Name == "GUI_Button_A_32");
        window.GamePadActive = true; sink = new Overlay(); window.Render(sink, 1);
        Assert.Contains(sink.Images, image => image.Name == "GUI_Button_A_32" && image.Bounds == new Vector4(592, 433, 32, 32));
        Assert.Contains(sink.Images, image => image.Name == "GUI_Button_B_32" && image.Bounds == new Vector4(15, 433, 32, 32));
        var back = Assert.Single(sink.Labels, label => label.Text == "§Z20Назад");
        Assert.Equal(new Vector2(48, 423), back.Position);
        var resume = Assert.Single(sink.Labels, label => label.Text == "§Z20Продолжить");
        Assert.Equal(592, resume.Position.X + 20 * 0.6f * resume.Text.Length, 3); Assert.Equal(423, resume.Position.Y);
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Name, Vector4 Bounds)> Images { get; } = [];
        public List<(string Text, Vector2 Position)> Labels { get; } = [];
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle));
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) => Labels.Add((text, position));
    }
}
