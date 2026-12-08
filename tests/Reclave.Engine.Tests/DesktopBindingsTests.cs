using Microsoft.Xna.Framework.Input;
using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Engine.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class DesktopBindingsTests
{
    [Theory]
    [InlineData("KB_MOVE_FWD", "x", 256)]
    [InlineData("KB_MOVE_BWD", "x", -256)]
    [InlineData("KB_MOVE_LEFT", "y", 256)]
    [InlineData("KB_MOVE_RIGHT", "y", -256)]
    [InlineData("KB_CROUCH", "buttons", (int)ControlButtons.Crouch)]
    [InlineData("KB_JUMP", "jump", (int)ControlButtons.Jump)]
    [InlineData("KB_WEAPON_USE", "buttons", (int)ControlButtons.Attack)]
    [InlineData("KB_ITEM_USE", "buttons", (int)ControlButtons.Attack2)]
    [InlineData("KB_WEAPON_NEXT", "command", 50)]
    [InlineData("KB_WEAPON_PREV", "command", 51)]
    [InlineData("KB_ITEM_NEXT", "command", 53)]
    [InlineData("KB_ITEM_PREV", "command", 54)]
    [InlineData("KB_DRINK_POTION", "potion", 0)]
    [InlineData("KB_CYCLECAMERA", "camera", 0)]
    public void EveryPcActionUsesItsNewBindingAndReleasesOrFiresOnlyOnce(string action, string kind, int expected)
    {
        var settings = new PlayerPreferences(); settings.SetBinding(action, "R");
        var queue = new ControlQueue(); var input = new ControlInput(queue); var keys = new KeyboardState(Keys.R);
        var camera = DesktopBindings.Update(settings, input, keys, default, default, default, 1); input.Update(1);
        var records = Enumerable.Range(0, queue.Count).Select(index => queue[index]).ToArray();
        Assert.Equal(kind == "camera", camera);
        if (kind is "x" or "y") { Assert.Equal(expected, Assert.Single(records, r => r.Type == ControlType.Move).Int16(kind == "x" ? 0 : 2)); }
        if (kind is "buttons" or "jump") { Assert.Equal((uint)expected, Assert.Single(records, r => r.Type == ControlType.Buttons).UInt32(0)); }
        if (kind == "jump") { Assert.Equal(256, Assert.Single(records, r => r.Type == ControlType.Move).Int16(4)); }
        if (kind == "command") { Assert.Equal(expected, Assert.Single(records, r => r.Type == ControlType.Command)[0]); }
        if (kind == "potion") { Assert.Contains(records, r => r.Type == ControlType.ActivateItem); }
        queue.Clear();
        Assert.False(DesktopBindings.Update(settings, input, keys, keys, default, default, 1.1)); input.Update(1.1);
        Assert.DoesNotContain(Enumerable.Range(0, queue.Count).Select(index => queue[index]), r => r.Type is ControlType.Command or ControlType.ActivateItem);
        queue.Clear(); DesktopBindings.Update(settings, input, default, keys, default, default, 1.2); input.Update(1.2);
        Assert.Equal(ControlButtons.None, input.Buttons); Assert.Equal(System.Numerics.Vector3.Zero, input.Move);
        if (kind is "buttons" or "jump") { Assert.Equal(0u, Assert.Single(Enumerable.Range(0, queue.Count).Select(index => queue[index]), r => r.Type == ControlType.Buttons).UInt32(0)); }
    }

    [Fact]
    public void MouseBindingsAndWheelCommandsUseTransitionsAndCanBeReleased()
    {
        var settings = new PlayerPreferences(); settings.SetBinding("KB_WEAPON_USE", "MOUSE3"); settings.SetBinding("KB_WEAPON_NEXT", "MOUSEWHEELUP");
        var queue = new ControlQueue(); var input = new ControlInput(queue);
        var mouse = new MouseState(0, 0, 120, ButtonState.Released, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        DesktopBindings.Update(settings, input, default, default, mouse, default, 1); input.Update(1);
        Assert.Equal(ControlButtons.Attack, input.Buttons);
        Assert.Contains(Enumerable.Range(0, queue.Count).Select(index => queue[index]), r => r.Type == ControlType.Command && r[0] == 50);
        queue.Clear(); DesktopBindings.Update(settings, input, default, default, mouse, mouse, 1.1); input.Update(1.1);
        Assert.DoesNotContain(Enumerable.Range(0, queue.Count).Select(index => queue[index]), r => r.Type == ControlType.Command);
        DesktopBindings.Update(settings, input, default, default, default, mouse, 1.2); Assert.Equal(ControlButtons.None, input.Buttons);
    }

    [Fact]
    public void CaptureIgnoresHeldAndReservedKeysButAcceptsMouseAndKeyboardPresses()
    {
        Assert.Equal("R", DesktopBindings.Capture(new KeyboardState(Keys.R), default, default, default));
        Assert.Null(DesktopBindings.Capture(new KeyboardState(Keys.R), new KeyboardState(Keys.R), default, default));
        Assert.Null(DesktopBindings.Capture(new KeyboardState(Keys.Enter, Keys.Escape), default, default, default));
        Assert.False(DesktopBindings.CanBind("NOT_A_KEY")); Assert.False(DesktopBindings.CanBind("65"));
        var mouse = new MouseState(0, 0, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        Assert.Equal("MOUSE1", DesktopBindings.Capture(default, default, mouse, default));
        Assert.Null(DesktopBindings.Capture(default, default, mouse, mouse));
        var wheel = new MouseState(0, 0, 120, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        Assert.Equal("MOUSEWHEELUP", DesktopBindings.Capture(default, default, wheel, default));
    }
}
