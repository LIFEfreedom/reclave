using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Engine.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class DesktopGamePadTests
{
    [Theory]
    [InlineData(Buttons.DPadUp, 224)]
    [InlineData(Buttons.DPadDown, 225)]
    [InlineData(Buttons.DPadLeft, 226)]
    [InlineData(Buttons.DPadRight, 227)]
    [InlineData(Buttons.A, 228)]
    [InlineData(Buttons.B, 229)]
    [InlineData(Buttons.Start, 232)]
    [InlineData(Buttons.Back, 233)]
    public void GuiUsesOriginalNamedCodesOncePerPress(Buttons button, int code)
    {
        var pad = Pad(button);
        Assert.Equal(code, Assert.Single(DesktopGamePad.GuiPresses(pad, default)));
        Assert.Empty(DesktopGamePad.GuiPresses(pad, pad));
        Assert.Empty(DesktopGamePad.GuiPresses(default, pad));
        Assert.False(DesktopGamePad.Neutral(pad));
    }

    [Fact]
    public void GameplayCombinesKeyboardAndAnalogAndReleasesDisconnectedButtons()
    {
        var preferences = new PlayerPreferences(); var queue = new ControlQueue(); var input = new ControlInput(queue);
        var pad = new GamePadState(new Vector2(0.5f, 0.75f), Vector2.Zero, 0, 1, Buttons.A | Buttons.RightShoulder);
        DesktopBindings.Update(preferences, input, new KeyboardState(Keys.W), default, default, default, 1, pad);
        input.Update(1);
        Assert.Equal(new System.Numerics.Vector3(1, -0.5f, 1), input.Move);
        Assert.Equal(ControlButtons.Jump | ControlButtons.Attack, input.Buttons);
        Assert.Contains(Enumerable.Range(0, queue.Count).Select(i => queue[i]), r => r.Type == ControlType.Command && r[0] == ControlCommands.NextWeapon);
        queue.Clear();
        DesktopBindings.Update(preferences, input, default, default, default, default, 1.1, pad, pad); input.Update(1.1);
        Assert.DoesNotContain(Enumerable.Range(0, queue.Count).Select(i => queue[i]), r => r.Type == ControlType.Command);
        DesktopBindings.Update(preferences, input, default, default, default, default, 1.2, default, pad);
        Assert.Equal(ControlButtons.None, input.Buttons); Assert.Equal(System.Numerics.Vector3.Zero, input.Move);
    }

    [Fact]
    public void FocusRequiresReleaseOfEveryDeviceBeforeAcceptingANewPress()
    {
        var gate = new DesktopInputFocus(); var keys = new KeyboardState(Keys.Enter);
        var mouse = new MouseState(10, 20, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        Assert.True(gate.Allow(true, keys, mouse, Pad(Buttons.A)));
        Assert.False(gate.Allow(false, keys, mouse, Pad(Buttons.A)));
        Assert.False(gate.Allow(true, keys, default, default));
        Assert.False(gate.Allow(true, default, mouse, default));
        Assert.False(gate.Allow(true, default, default, Pad(Buttons.A)));
        Assert.True(gate.Allow(true, default, default, Pad(0)));
        Assert.True(gate.Allow(true, keys, mouse, Pad(Buttons.A)));
    }

    private static GamePadState Pad(Buttons buttons) => new(Vector2.Zero, Vector2.Zero, 0, 0, buttons);

    [Fact]
    public void GameplayFaceButtonsDoNotOpenMenusButStartAndBackDo()
    {
        Assert.Null(DesktopGamePad.GuiKey(228, false)); Assert.Null(DesktopGamePad.GuiKey(229, false));
        Assert.Equal(Keys.Escape, DesktopGamePad.GuiKey(232, false)); Assert.Equal(Keys.Escape, DesktopGamePad.GuiKey(233, false));
        Assert.Equal(Keys.Enter, DesktopGamePad.GuiKey(228, true)); Assert.Equal(Keys.Escape, DesktopGamePad.GuiKey(229, true));
        Assert.Equal(Keys.Enter, DesktopGamePad.GuiKey(232, true));
        Assert.True(DesktopGamePad.Down(Pad(Buttons.B), new PlayerPreferences().PadBinding("KB_CROUCH")));
    }
}
