using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Formats.Fonts;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class GuiWindowTests
{
    [Fact]
    public void NoClippingChildCanEscapeAParentCompletelyOutsideTheScreen()
    {
        var gui = Parse("""
            *WINDOW { *CLASSNAME P3Menu
                *WINDOW { *CLASSNAME P3Menu *RGN 700,0,20,20
                    *WINDOW { *CLASSNAME P3Button *ID escaped *RGN -650,0,20,20 *STYLE NOCLIPPING *TEXT escaped }
                }
            }
            """);
        gui.Pointer(new Vector2(55, 5), true); Assert.Equal("escaped", gui.Pointer(new Vector2(55, 5), false)?.Id);
        var sink = new Overlay(); gui.Render(sink, new TextLocalization([]), 0);
        Assert.Contains(sink.Texts, t => t.Text == "escaped");
    }
    [Fact]
    public void PointerCapturesWindowAndRequiresReleaseInsideIt()
    {
        var gui = Parse("""
            *WINDOW { *CLASSNAME P3Menu *RGN 20,30,200,150
                *WINDOW { *CLASSNAME P3Button *ID first *RGN 10,10,50,20 *SCRIPT_PRESSED first_command }
                *WINDOW { *CLASSNAME P3Button *ID second *RGN 80,10,50,20 *SCRIPT_PRESSED second_command }
            }
            """);
        Assert.Null(gui.Pointer(new Vector2(35, 45), true)); Assert.Equal("first", gui.Focus);
        Assert.Null(gui.Pointer(new Vector2(105, 45), false));
        Assert.Null(gui.Pointer(new Vector2(35, 45), false));
        gui.Pointer(new Vector2(35, 45), true);
        Assert.Equal(new GuiAction("first", "first_command"), gui.Pointer(new Vector2(79, 59), false));
        gui.Pointer(new Vector2(35, 45), true);
        Assert.Null(gui.Pointer(new Vector2(80, 60), false));
        gui.Pointer(new Vector2(35, 45), true); gui.CancelPointer();
        Assert.Null(gui.Pointer(new Vector2(35, 45), false));
    }

    [Fact]
    public void KeyboardTabOrderSurvivesFocusMovingWindowsAboveTheirSiblings()
    {
        var gui = Parse("""
            *WINDOW { *CLASSNAME P3Menu
                *WINDOW { *CLASSNAME P3Button *ID a *RGN 0,0,30,30 }
                *WINDOW { *CLASSNAME P3Button *ID b *RGN 0,0,30,30 }
                *WINDOW { *CLASSNAME P3Button *ID c *RGN 0,0,30,30 }
            }
            """);
        gui.MoveFocus(1); Assert.Equal("a", gui.Focus);
        gui.MoveFocus(1); Assert.Equal("b", gui.Focus);
        gui.MoveFocus(1); Assert.Equal("c", gui.Focus);
        gui.MoveFocus(1); Assert.Equal("a", gui.Focus);
        gui.MoveFocus(-1); Assert.Equal("c", gui.Focus);
        gui.Pointer(new Vector2(10, 10), true);
        Assert.Equal("c", gui.Pointer(new Vector2(10, 10), false)?.Id);
    }

    [Fact]
    public void DisabledSubtreeIsHiddenAndInactiveSubtreeIsPaintedWithoutInput()
    {
        var gui = Parse("""
            *WINDOW { *CLASSNAME P3Menu
                *WINDOW { *CLASSNAME P3Menu *RGN 0,0,100,100 *STATUS DISABLED
                    *WINDOW { *CLASSNAME P3Button *ID hidden *RGN 0,0,50,30 *TEXT hidden }
                }
                *WINDOW { *CLASSNAME P3Menu *RGN 100,0,100,100 *STATUS INACTIVE
                    *WINDOW { *CLASSNAME P3Button *ID inactive *RGN 0,0,50,30 *TEXT inactive }
                }
                *WINDOW { *CLASSNAME P3Button *ID active *RGN 200,0,50,30 *TEXT active }
            }
            """);
        Assert.False(gui.SetFocus("hidden")); Assert.False(gui.SetFocus("inactive"));
        gui.MoveFocus(1); Assert.Equal("active", gui.Focus);
        gui.Pointer(new Vector2(110, 10), true); Assert.Null(gui.Pointer(new Vector2(110, 10), false));
        var sink = new Overlay(); gui.Render(sink, new TextLocalization([]), 0);
        Assert.DoesNotContain(sink.Texts, t => t.Text == "hidden");
        Assert.Contains(sink.Texts, t => t.Text == "inactive");
        Assert.Null(sink.Clips[^1]);
    }

    [Fact]
    public void NoClippingEscapesParentForPaintAndMouseButOrdinaryChildDoesNot()
    {
        var gui = Parse("""
            *WINDOW { *CLASSNAME P3Menu *RGN 0,0,10,10
                *WINDOW { *CLASSNAME P3Button *ID normal *RGN 30,0,20,20 *TEXT normal }
                *WINDOW { *CLASSNAME P3Button *ID free *RGN 60,0,20,20 *STYLE NOCLIPPING *TEXT free }
            }
            """);
        gui.Pointer(new Vector2(35, 5), true); Assert.Null(gui.Pointer(new Vector2(35, 5), false));
        gui.Pointer(new Vector2(65, 5), true); Assert.Equal("free", gui.Pointer(new Vector2(65, 5), false)?.Id);
        var sink = new Overlay(); gui.Render(sink, new TextLocalization([]), 0);
        Assert.DoesNotContain(sink.Texts, t => t.Text == "normal");
        Assert.Contains(sink.Texts, t => t.Text == "free");
        Assert.Contains(new Vector4(0, 0, 640, 480), sink.Clips);
    }

    [Fact]
    public void RepeatedGeometryAndEmptyTextstyleReplaceEarlierValues()
    {
        var gui = Parse("""
            *WINDOW { *CLASSNAME P3Menu
                *ACCELLERATOR_1 gui_ok,button,run_command
                *WINDOW { *CLASSNAME P3Button *ID button *RGN 90,90,50,50 *POS 20,30 *SIZE 80,40
                    *TEXT label *TEXTSTYLE TEXT_CENTER,TEXT_CENTERY *TEXTSTYLE
                }
            }
            """);
        Assert.Equal(new GuiAction("button", "run_command"), gui.Accelerator("GUI_OK"));
        Assert.Equal("button", gui.Focus); Assert.Null(gui.Accelerator("unknown"));
        var sink = new Overlay(); gui.Render(sink, new TextLocalization([]), 0);
        var label = Assert.Single(sink.Texts); Assert.Equal(new Vector2(20, 30), label.At); Assert.False(label.Centered);
        gui.Pointer(new Vector2(21, 31), true); Assert.Equal("button", gui.Pointer(new Vector2(99, 69), false)?.Id);
    }

    [Fact]
    public void UntrustedGeometryRejectsNonFiniteCoordinatesAndExcessiveDepth()
    {
        Assert.Throws<InvalidDataException>(() => Parse("*WINDOW { *CLASSNAME P3Menu *RGN NaN,0,1,1 }"));
        var root = RegistryText.Parse("*WINDOW { *CLASSNAME P3Menu }").Find("WINDOW")!;
        var tail = root;
        for (var i = 0; i < 64; i++)
        { var child = new RegistryNode("WINDOW", ""); child.SetValue("CLASSNAME", "P3Menu"); tail.Add(child); tail = child; }
        Assert.Throws<InvalidDataException>(() => new GuiWindow(root));
    }

    private static GuiWindow Parse(string data) => new(RegistryText.Parse(data).Find("WINDOW")!);
    [Fact]
    public void OriginalBindingCaptionAndFieldUseTheirTaggedFontSizes()
    {
        var gui = Parse("""
            *WINDOW { *CLASSNAME P3MenuBindings
                *WINDOW { *CLASSNAME P3BindingText *RGN 170,16,300,30 *TEXT "§Z30Caption" }
                *WINDOW { *CLASSNAME P3BindingEdit *RGN 374,60,113,20 *ID KB_MOVE_FWD *TEXT "§Z20W" }
            }
            """);
        gui.MoveFocus(1); Assert.Equal("KB_MOVE_FWD", gui.Focus);
        var sink = new Overlay(); gui.Render(sink, new TextLocalization([]), 0);
        Assert.Contains(sink.Texts, t => t.Text == "§Z30Caption" && FontLayout.FormattedHeight(t.Text, t.Size) == 30);
        Assert.Contains(sink.Texts, t => t.Text == "§Z20W" && FontLayout.FormattedHeight(t.Text, t.Size) == 20 && t.At.Y == 60);
    }

    [Fact]
    public void OriginalGameMenuButtonsHaveOnlyPulsingNeutralText()
    {
        var gui = Parse("""
            *WINDOW { *CLASSNAME P3GameMenu *RGN 0,0,640,480
                *WINDOW { *CLASSNAME P3Button *ID resume *RGN 100,100,200,24 *TEXT Resume *NO_PAINT_BACKGROUND }
            }
            """);
        var sink = new Overlay();
        gui.Render(sink, new TextLocalization([]), 1.25f);
        Assert.Empty(sink.Rectangles);
        var unfocused = Assert.Single(sink.Texts);
        Assert.Equal("Resume", unfocused.Text);
        Assert.False(unfocused.Outline);
        Assert.Equal(0x00DCDCDCu, unfocused.Color & 0x00FFFFFF);
        var unfocusedAlpha = (byte)(unfocused.Color >> 24);
        Assert.InRange(unfocusedAlpha, (byte)105, (byte)142);

        Assert.True(gui.SetFocus("resume"));
        sink = new Overlay(); gui.Render(sink, new TextLocalization([]), 1.25f);
        var focused = Assert.Single(sink.Texts);
        Assert.False(focused.Outline);
        Assert.Equal(0x00DCDCDCu, focused.Color & 0x00FFFFFF);
        var focusedAlpha = (byte)(focused.Color >> 24);
        Assert.InRange(focusedAlpha, (byte)105, (byte)142);
        Assert.NotEqual(unfocusedAlpha, focusedAlpha);
        Assert.Empty(sink.Rectangles);

        sink = new Overlay(); gui.Render(sink, new TextLocalization([]), 1.75f);
        var laterAlpha = (byte)(Assert.Single(sink.Texts).Color >> 24);
        Assert.InRange(laterAlpha, (byte)105, (byte)142);
        Assert.NotEqual(focusedAlpha, laterAlpha);
    }

    [Fact]
    public void OriginalDialogButtonDrawsAndAcceptsItsOutsideIcon()
    {
        var gui = Parse("""
            *WINDOW { *CLASSNAME P3Menu *RGN 0,0,640,480
                *WINDOW { *CLASSNAME DialogButton *ID Yes *RGN 245,240,50,22 *TEXT Yes *SCRIPT_PRESSED accept }
                *WINDOW { *CLASSNAME DialogButton *ID No *RGN 370,240,50,22 *TEXT No }
            }
            """);
        gui.SetFocus("Yes");
        var sink = new Overlay(); gui.Render(sink, new TextLocalization([]), 0);
        var yesImage = Assert.Single(sink.Images, image => image.Name == "GUI_Button_A_32");
        Assert.Equal(new Vector4(213, 233, 32, 32), yesImage.Bounds);
        Assert.Equal(0xA0A0A080u, yesImage.Color);
        Assert.Equal(new Vector4(0, 0, 32, 32), yesImage.Source);
        var noImage = Assert.Single(sink.Images, image => image.Name == "GUI_Button_B_32");
        Assert.Equal(new Vector4(338, 233, 32, 32), noImage.Bounds);
        Assert.Equal(0x70707000u, noImage.Color);
        Assert.All(sink.Texts, text => Assert.False(text.Outline));
        Assert.DoesNotContain(sink.Rectangles, rectangle => rectangle.Color == 0xFFFFCC66);
        Assert.Contains(sink.Texts, text => text.Text == "Yes" && text.Color == 0x80FFFFFF);
        Assert.Contains(sink.Texts, text => text.Text == "No" && text.Color == 0x30FFFFFF);

        gui.Pointer(new Vector2(220, 264), true);
        Assert.Equal(new GuiAction("Yes", "accept"), gui.Pointer(new Vector2(220, 264), false));
        gui.Pointer(new Vector2(270, 261), true);
        Assert.Equal(new GuiAction("Yes", "accept"), gui.Pointer(new Vector2(270, 261), false));
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<Vector4?> Clips { get; } = [];
        public List<(string Text, Vector2 At, bool Centered, float Size, uint Color, bool Outline)> Texts { get; } = [];
        public List<(Vector4 Bounds, uint Color)> Rectangles { get; } = [];
        public List<(string Name, Vector4 Bounds, uint Color, Vector4? Source)> Images { get; } = [];
        public void Clip(Vector4? rectangle) => Clips.Add(rectangle);
        public void Rectangle(Vector4 rectangle, uint color) => Rectangles.Add((rectangle, color));
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle, color, source));
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) => Texts.Add((text, position, centered, size, color, outline));
    }
}
