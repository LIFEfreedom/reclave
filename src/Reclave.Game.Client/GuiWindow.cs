using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Formats.Fonts;

namespace Reclave.Game.Client;

public readonly record struct GuiAction(string Id, string Script, string P3Command = "");

/// <summary>Дерево CMWnd из XRG: размещение, клип, фокус и отпускание кнопки внутри захваченного окна.</summary>
public sealed class GuiWindow
{
    private static readonly Vector4 Screen = new(0, 0, 640, 480);
    private readonly Node _root;
    private readonly List<Node> _tabOrder;
    private Node? _focus;
    private Node? _pressed;

    public GuiWindow(RegistryNode window)
    {
        _root = new Node(window, null, 0);
        _tabOrder = Nodes(_root).Where(n => n.Focusable).ToList();
    }
    public string Focus => _focus?.Id ?? "";
    public RegistryNode? FocusedWindow => _focus?.Data;
    public Vector4 FocusedBounds => _focus?.Bounds ?? Vector4.Zero;
    public void Hover(Vector2 point, bool keepFocus = false)
    {
        if (Hit(_root, point, Screen) is { } node) { FocusNode(node); }
        else if (!keepFocus) { _focus = null; }
    }

    public bool SetFocus(string id)
    {
        var node = _tabOrder.FirstOrDefault(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (node is null) { return false; }
        FocusNode(node);
        return true;
    }

    public void MoveFocus(int direction)
    {
        var nodes = _tabOrder;
        if (nodes.Count == 0) { return; }
        var index = nodes.IndexOf(_focus!);
        if (index < 0) { index = direction < 0 ? 0 : -1; }
        FocusNode(nodes[(index + direction % nodes.Count + nodes.Count) % nodes.Count]);
    }

    public GuiAction? Activate() => _focus is { Focusable: true } node ? Action(node) : null;
    public void CancelPointer() => _pressed = null;

    internal static void RenderModalPanel(IOverlaySink sink)
    {
        // Плотная тёмная полоса общая для подтверждений и служебных сообщений ремейка.
        const uint border = 0xFF101010;
        sink.Rectangle(new Vector4(0, 180, 640, 1), border);
        sink.Rectangle(new Vector4(0, 299, 640, 1), border);
        sink.Rectangle(new Vector4(0, 181, 1, 118), border);
        sink.Rectangle(new Vector4(639, 181, 1, 118), border);
        sink.Rectangle(new Vector4(1, 181, 638, 118), 0xFA000000);
    }

    internal static void RenderInfoScreen(IOverlaySink sink, TextLocalization text, string message, float time)
    {
        sink.Clip(new Vector4(0, 180, 640, 120));
        RenderModalPanel(sink);
        var label = "§Z22" + text.Format(message);
        var height = sink.TextHeight("Clairvaux", label, 22, 640);
        sink.Text("Clairvaux", label, new Vector2(320, 215 - height / 2), 22, BindingTextColor(time, 1, 2), 640);
        sink.Clip(null);
    }

    public GuiAction? Pointer(Vector2 point, bool down)
    {
        if (down)
        {
            _pressed = Hit(_root, point, Screen);
            if (_pressed is not null) { FocusNode(_pressed); }
            return null;
        }
        var pressed = _pressed;
        _pressed = null;
        return pressed is not null && ReferenceEquals(Hit(_root, point, Screen), pressed) ? Action(pressed) : null;
    }

    public GuiAction? Accelerator(string key)
    {
        foreach (var node in Nodes(_root))
        {
            foreach (var (scan, focus, script) in node.Accelerators)
            {
                if (!scan.Equals(key, StringComparison.OrdinalIgnoreCase)) { continue; }
                if (focus.Length > 0) { SetFocus(focus); }
                return new GuiAction(focus, script);
            }
        }
        return null;
    }

    public void Render(IOverlaySink sink, TextLocalization text, float time)
    {
        try { Paint(_root, Screen); }
        finally { sink.Clip(null); }

        void Paint(Node node, Vector4 parentClip)
        {
            if (node.Disabled) { return; }
            var clip = node.NoClipping ? Screen : node.DialogButton ? parentClip : Intersect(parentClip, node.Bounds);
            if (clip.Z <= 0 || clip.W <= 0)
            {
                for (var i = node.Children.Count - 1; i >= 0; i--) { Paint(node.Children[i], clip); }
                return;
            }
            sink.Clip(clip);
            var focused = ReferenceEquals(node, _focus);
            if (node.Background != 0) { sink.Rectangle(node.Bounds, focused ? node.Highlight : node.Background); }
            if (node.Surface.Length > 0) { sink.Surface(node.Surface, node.Bounds, node.IconColor, time); }
            if (node.DialogButton)
            {
                var icon = node.Id.Equals("Yes", StringComparison.OrdinalIgnoreCase) ? "GUI_Button_A_32" : "GUI_Button_B_32";
                var b = node.Bounds;
                sink.Image(icon, new Vector4(b.X - 32, b.Y - 7, 32, 32), focused ? 0xA0A0A080 : 0x70707000,
                    new Vector4(0, 0, 32, 32));
            }
            if (node.Text.Length > 0)
            {
                var label = text.Format(node.Text);
                var centered = node.Center;
                var at = new Vector2(node.Bounds.X + node.TextOffset.X + (centered ? node.Bounds.Z / 2 : 0),
                    node.Bounds.Y + node.TextOffset.Y + (node.CenterY ? Math.Max(0, (node.Bounds.W - FontLayout.FormattedHeight(label, Node.TextSize)) / 2) : 0));
                var color = node.GameMenuButton ? BindingTextColor(time, focused ? 1 : 2, 0)
                    : node.DialogButton ? focused ? 0x80FFFFFFu : 0x30FFFFFFu
                    : node.BindingColor is { } palette ? BindingTextColor(time, node.Button ? 1 : 2, palette)
                    : focused ? node.TextHighlight : node.TextColor;
                sink.Text(node.Font, label, at, Node.TextSize, color,
                    node.Bounds.Z, centered, outline: node.Shadow && !node.DialogButton && !node.GameMenuButton);
            }
            if (focused && !node.HiddenFocus && !node.GameMenuButton && !node.DialogButton)
            {
                var b = node.Bounds;
                sink.Rectangle(new Vector4(b.X, b.Y, b.Z, 1), 0xFFFFCC66);
                sink.Rectangle(new Vector4(b.X, b.Y + b.W - 1, b.Z, 1), 0xFFFFCC66);
                sink.Rectangle(new Vector4(b.X, b.Y, 1, b.W), 0xFFFFCC66);
                sink.Rectangle(new Vector4(b.X + b.Z - 1, b.Y, 1, b.W), 0xFFFFCC66);
            }
            // Начало списка — верхний слой; фокус поднимает окно вместе с родителями.
            for (var i = node.Children.Count - 1; i >= 0; i--) { Paint(node.Children[i], clip); }
        }
    }

    // GW10049A50: ARGB, общая фаза для строк и отдельная для значений.
    internal static uint BindingTextColor(float time, int phase, int palette)
    {
        var alpha = (uint)((Math.Sin(time * 2.5 + phase * 15) + 1) * 128 * 0.14285715 + 105);
        return (alpha << 24) | (palette == 2 ? 0xB4C8FAu : palette == 1 ? 0xF5D7BEu : 0xDCDCDCu);
    }

    private void FocusNode(Node node)
    {
        _focus = node;
        for (var child = node; child.Parent is { } parent; child = parent)
        { parent.Children.Remove(child); parent.Children.Insert(0, child); }
    }

    private static GuiAction Action(Node node) => new(node.Id, node.Script, node.Data.GetValue("P3COMMAND") ?? "");

    private static Node? Hit(Node node, Vector2 point, Vector4 parentClip)
    {
        if (node.Disabled || node.Inactive) { return null; }
        var clip = node.NoClipping ? Screen : node.DialogButton ? parentClip : Intersect(parentClip, node.Bounds);
        // Дочернее NOCLIPPING может находиться за границей родителя.
        foreach (var child in node.Children)
        { if (Hit(child, point, clip) is { } hit) { return hit; } }
        var hitBounds = node.DialogButton
            ? new Vector4(node.Bounds.X - 32, node.Bounds.Y - 7, node.Bounds.Z + 32, Math.Max(node.Bounds.W + 7, 32))
            : node.Bounds;
        return node.Focusable && Contains(clip, point) && Contains(hitBounds, point) ? node : null;
    }

    private static IEnumerable<Node> Nodes(Node root)
    {
        if (root.Disabled || root.Inactive) { yield break; }
        yield return root;
        foreach (var child in root.Children)
        { foreach (var node in Nodes(child)) { yield return node; } }
    }

    private static bool Contains(Vector4 b, Vector2 p) => p.X >= b.X && p.Y >= b.Y && p.X < b.X + b.Z && p.Y < b.Y + b.W;
    private static Vector4 Intersect(Vector4 a, Vector4 b)
    {
        var x = Math.Max(a.X, b.X); var y = Math.Max(a.Y, b.Y);
        return new Vector4(x, y, Math.Max(0, Math.Min(a.X + a.Z, b.X + b.Z) - x), Math.Max(0, Math.Min(a.Y + a.W, b.Y + b.W) - y));
    }

    private sealed class Node
    {
        public Node(RegistryNode data, Node? parent, int depth)
        {
            Data = data;
            if (depth >= 64) { throw new InvalidDataException("Слишком глубокое дерево GUI."); }
            Parent = parent;
            var name = data.GetValue("CLASSNAME") ?? throw new InvalidDataException("У окна GUI нет CLASSNAME.");
            GameMenuContext = name.Equals("P3GameMenu", StringComparison.OrdinalIgnoreCase) || parent?.GameMenuContext == true;
            GameMenuButton = name.Equals("P3Button", StringComparison.OrdinalIgnoreCase) && GameMenuContext;
            DialogButton = name.Equals("DialogButton", StringComparison.OrdinalIgnoreCase);
            Button = name.EndsWith("Button", StringComparison.OrdinalIgnoreCase) || name.Equals("P3BindingEdit", StringComparison.OrdinalIgnoreCase);
            Center = CenterY = Shadow = Button;
            Background = name.Equals("P3Button", StringComparison.OrdinalIgnoreCase) ? 0xC0302418u : 0;
            BindingColor = name is "P3BindingEdit" or "P3BindingText" ? 0 : null;
            HiddenFocus = name == "P3BindingEdit" && data.GetValue("VIDEO_FOCUS") is { Length: > 0 };
            var local = parent is null ? Screen : Vector4.Zero;
            foreach (var key in data.Children)
            {
                switch (key.Key.ToUpperInvariant())
                {
                    case "ID": Id = key.Value; break;
                    case "RGN": local = Numbers(key.Value, 4); break;
                    case "POS": var p = Numbers(key.Value, 2); local.X = p.X; local.Y = p.Y; break;
                    case "SIZE": var s = Numbers(key.Value, 2); local.Z = s.X; local.W = s.Y; break;
                    case "STYLE":
                        foreach (var flag in Flags(key.Value))
                        {
                            TabStop |= flag == "TABSTOP"; NoClipping |= flag == "NOCLIPPING";
                            HiddenFocus |= flag == "HIDDENFOCUS";
                            Center |= flag == "TEXT_CENTER"; CenterY |= flag == "TEXT_CENTERY"; Shadow |= flag == "TEXT_SHADOW";
                        }
                        break;
                    case "STATUS": Disabled |= Flags(key.Value).Contains("DISABLED"); Inactive |= Flags(key.Value).Contains("INACTIVE"); break;
                    case "TEXTSTYLE":
                        var flags = Flags(key.Value); Center = flags.Contains("TEXT_CENTER"); CenterY = flags.Contains("TEXT_CENTERY"); Shadow = flags.Contains("TEXT_SHADOW"); break;
                    case "TEXT": Text = key.Value; break;
                    case "DESCRIPTION": Text = key.Value; break;
                    case "TEXTPOS": var offset = Numbers(key.Value, 2); TextOffset = new Vector2(offset.X, offset.Y); break;
                    case "FONT": Font = key.Value is "SYSTEM" or "MINIFONT2" ? "Minifont2" : "Clairvaux"; break;
                    case "ICONSURFACE": case "ICON_SURFACE": Surface = key.Value; break;
                    case "ICONCOLOR": IconColor = Color(key.Value); break;
                    case "COLOR_BG": Background = Color(key.Value); break;
                    case "COLOR_HL": Highlight = Color(key.Value); break;
                    case "TEXTCOLOR_BG": TextColor = Color(key.Value); break;
                    case "TEXTCOLOR_HL": TextHighlight = Color(key.Value); break;
                    case "COLOR" when BindingColor is not null: BindingColor = key.Value switch { "BLUE" => 2, "YELLOW" => 1, _ => 0 }; break;
                    case "SCRIPT_PRESSED": Script = key.Value; break;
                    case "NO_PAINT_BACKGROUND": Background = 0; break;
                    default:
                        if (key.Key.StartsWith("ACCELLERATOR_", StringComparison.OrdinalIgnoreCase))
                        {
                            var a = key.Value.Split(',', 3, StringSplitOptions.TrimEntries);
                            if (a.Length == 3) { Accelerators.Add((a[0], a[1], a[2])); }
                        }
                        break;
                }
            }
            Bounds = local + new Vector4(parent?.Bounds.X ?? 0, parent?.Bounds.Y ?? 0, 0, 0);
            foreach (var child in data.FindAll("WINDOW").Where(w => w.Children.Count > 0)) { Children.Add(new Node(child, this, depth + 1)); }
        }

        public Node? Parent { get; }
        public Vector4 Bounds { get; }
        public List<Node> Children { get; } = [];
        public List<(string Key, string Focus, string Script)> Accelerators { get; } = [];
        public string Id { get; } = "";
        public string Script { get; } = "";
        public string Text { get; } = "";
        public string Font { get; } = "Clairvaux";
        public RegistryNode Data { get; }
        public string Surface { get; } = "";
        public uint IconColor { get; } = 0xFFFFFFFF;
        public Vector2 TextOffset { get; }
        public const float TextSize = 18;
        public uint Background { get; }
        public uint Highlight { get; } = 0xE0705130;
        public uint TextColor { get; } = 0xFFFFFFFF;
        public uint TextHighlight { get; } = 0xFFFFCC66;
        public int? BindingColor { get; }
        public bool Button { get; }
        public bool GameMenuContext { get; }
        public bool GameMenuButton { get; }
        public bool DialogButton { get; }
        public bool TabStop { get; }
        public bool Disabled { get; }
        public bool Inactive { get; }
        public bool NoClipping { get; }
        public bool HiddenFocus { get; }
        public bool Center { get; }
        public bool CenterY { get; }
        public bool Shadow { get; }
        public bool Focusable => (Button || TabStop) && !Disabled && !Inactive && Bounds.Z > 0 && Bounds.W > 0;

        private static string[] Flags(string value) => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        private static uint Color(string value) => uint.Parse(value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value,
            value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture);
        private static Vector4 Numbers(string value, int count)
        {
            var words = value.Split(',', StringSplitOptions.TrimEntries);
            if (words.Length != count) { throw new InvalidDataException("Неверные координаты окна GUI."); }
            Span<float> numbers = stackalloc float[4];
            numbers.Clear();
            for (var i = 0; i < words.Length; i++)
            {
                if (!float.TryParse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) || !float.IsFinite(numbers[i]))
                { throw new InvalidDataException("Неверные координаты окна GUI."); }
            }
            return new Vector4(numbers[0], numbers[1], numbers[2], numbers[3]);
        }
    }
}
