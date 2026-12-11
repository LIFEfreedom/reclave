using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;

namespace Reclave.Game.Client;

public enum ArenaLoadoutScreen { Closed, Intro, Side, Character, OpeningEquipment, Equipment, Ammo, Items, Outro }

/// <summary>
/// The arena's window selectclass (decisions.md 44): a side, then a character, then its items, on the
/// campaign's screen of the character and the equipment (the videos Gui_CharBird_02A/B/C, its rows and
/// colours, CampaignWindow.Equipment). The arena has no gold, so there are no prices. The choice goes
/// to the server as one <c>loadout</c> command when the departure video ends.
/// </summary>
public sealed class ArenaLoadoutWindow(ArenaLoadouts catalog, TextLocalization text)
{
    private const string Font = "Clairvaux";
    private const string Animation = @"Main\Default";
    private static readonly Vector4 PreviewBounds = new(370, 50, 270, 340);
    private static readonly Vector4 ContinueBounds = new(45, 273, 248, 27);

    private readonly Dictionary<string, Dictionary<int, string>> _chosen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ArenaSide, int> _heroes = [];
    private readonly Dictionary<string, string> _models = new(StringComparer.OrdinalIgnoreCase);
    private MenuVideo _characterVideo, _equipmentVideo, _departureVideo;
    private int _videoVersion, _sideRow, _row, _itemRow, _itemFirst, _ammoGroup, _ammoParentRow;
    private ArenaLoadoutScreen _itemsReturn = ArenaLoadoutScreen.Equipment;
    private float _textPhase;
    private bool _equipmentOpened;
    private string _pressed = "";
    private string? _command;

    public ArenaLoadoutScreen Screen { get; private set; }
    public bool Visible => Screen != ArenaLoadoutScreen.Closed;

    /// <summary>Opened by the server on entering: Escape on the first screen leaves it for the pause menu.</summary>
    public bool Entering { get; private set; }

    /// <summary>The side of the hero; where the mode has teams, it is the team.</summary>
    public ArenaSide Side { get; private set; }

    public bool InputReady => Screen is ArenaLoadoutScreen.Side or ArenaLoadoutScreen.Character or ArenaLoadoutScreen.Equipment
        or ArenaLoadoutScreen.Ammo or ArenaLoadoutScreen.Items;

    public string Hero => catalog.Heroes(Side) is { Length: > 0 } heroes ? heroes[Math.Clamp(_heroes.GetValueOrDefault(Side), 0, heroes.Length - 1)] : "";

    /// <summary>What the window would send now.</summary>
    public ArenaChoice Choice => new(Side, Hero, [.. Chosen.Values]);

    public IReadOnlyList<MenuVideo> Videos
    {
        get
        {
            if (!Visible) { return []; }
            var videos = new List<MenuVideo> { _characterVideo };
            if (Screen is ArenaLoadoutScreen.Side or ArenaLoadoutScreen.Character)
            {
                videos.Add(new MenuVideo("*VIDEO_Gui_CharBird_LA", _characterVideo.Version));
                videos.Add(new MenuVideo("*VIDEO_Gui_CharBird_RA", _characterVideo.Version));
            }
            if (_equipmentOpened)
            {
                videos.Add(new MenuVideo("*VIDEO_Gui_CharBird_02LA", _equipmentVideo.Version));
                videos.Add(_equipmentVideo);
            }
            if (Screen == ArenaLoadoutScreen.Outro) { videos.Add(_departureVideo); }
            return videos;
        }
    }

    public void Open(bool entering)
    {
        Entering = entering;
        Screen = ArenaLoadoutScreen.Intro; _equipmentOpened = false; _pressed = "";
        _row = _itemRow = _ammoGroup = _ammoParentRow = 0; _textPhase = 0;
        _characterVideo = new MenuVideo("*VIDEO_Gui_CharBird_02A", ++_videoVersion, Sound: true);
        _equipmentVideo = _departureVideo = default;
        var rows = SideRows;
        var row = rows.FindIndex(r => r.Side == Side);
        _sideRow = Math.Max(0, row);
        if (row < 0 && rows.Count > 0) { Side = rows[0].Side; }
    }

    public void Close() { Screen = ArenaLoadoutScreen.Closed; _equipmentOpened = false; _pressed = ""; }

    /// <summary>The command a finished choice left, once.</summary>
    public string? TakeCommand()
    {
        var command = _command; _command = null; return command;
    }

    public void CompleteVideo(MenuVideo video)
    {
        if (video == _characterVideo && Screen == ArenaLoadoutScreen.Intro) { Screen = ArenaLoadoutScreen.Side; }
        else if (video == _equipmentVideo && Screen == ArenaLoadoutScreen.OpeningEquipment)
        { Screen = ArenaLoadoutScreen.Equipment; _row = Slots.Length; }
        else if (video == _departureVideo && Screen == ArenaLoadoutScreen.Outro)
        {
            _command = catalog.Command(Choice);
            Close();
        }
    }

    // ---- The rows ----

    // The heroes of the two campaigns; the campaign's NPCs are not offered (owner, 2026-12-03).
    private List<(ArenaSide Side, string Label)> SideRows
    {
        get
        {
            var rows = new List<(ArenaSide Side, string Label)>
            {
                (ArenaSide.Light, text.Format("§LMENU_TEAMLIGHT")),
                (ArenaSide.Dark, text.Format("§LMENU_TEAMDARK")),
            };
            return [.. rows.Where(r => catalog.Heroes(r.Side).Length > 0)];
        }
    }

    private ImmutableArray<(int Type, string Icon, string Label)> Slots => _ammoGroup == 0
        ? catalog.Slots(Side, Hero)
        : [.. catalog.Slots(Side, Hero, ammo: true).Where(slot => InAmmoGroup(slot.Type, _ammoGroup))];

    private Dictionary<int, string> Chosen
    {
        get
        {
            var key = Side + ":" + Hero;
            if (_chosen.TryGetValue(key, out var chosen)) { return chosen; }
            var items = catalog.Items(Side, Hero);
            chosen = catalog.DefaultItems(Side, Hero)
                .Select(id => items.First(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
                .ToDictionary(item => item.Type, item => item.Id);
            _chosen[key] = chosen;
            return chosen;
        }
    }

    private CampaignItem? ChosenItem(int type) => Chosen.TryGetValue(type, out var id)
        ? catalog.Items(Side, Hero).FirstOrDefault(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) : null;

    // The empty slot first, then the items of the type (CampaignWindow.TypeItems).
    private IReadOnlyList<CampaignItem?> TypeItems(int type) => [null, .. catalog.Items(Side, Hero).Where(item => item.Type == type)];

    private int CurrentType => Slots is { Length: > 0 } slots ? slots[Math.Min(_row, slots.Length - 1)].Type : 0;

    private bool GroupRow => _ammoGroup == 0 && _row < Slots.Length && (CurrentType & 0x8000) != 0;

    private static bool InAmmoGroup(int type, int group) => type >= (group & 0xFFF) && type <= (group & 0xFFF) + 0xE;

    private void Choose(int type, CampaignItem? item)
    {
        if (item is null) { Chosen.Remove(type); } else { Chosen[type] = item.Id; }
    }

    // ---- Input ----

    public void Move(int direction)
    {
        switch (Screen)
        {
            case ArenaLoadoutScreen.Equipment or ArenaLoadoutScreen.Ammo:
                var count = Slots.Length + 1; _row = (_row + direction % count + count) % count; break;
            case ArenaLoadoutScreen.Items:
                var items = TypeItems(CurrentType).Count; _itemRow = (_itemRow + direction % items + items) % items; break;
        }
    }

    public void Horizontal(int direction)
    {
        switch (Screen)
        {
            // The side is chosen as the hero is: the arrows beside one name (owner, 2026-11-30).
            case ArenaLoadoutScreen.Side:
                var rows = SideRows.Count; if (rows == 0) { return; }
                _sideRow = (_sideRow + direction % rows + rows) % rows; break;
            case ArenaLoadoutScreen.Character:
                var heroes = catalog.Heroes(Side).Length; if (heroes == 0) { return; }
                _heroes[Side] = (_heroes.GetValueOrDefault(Side) + direction % heroes + heroes) % heroes; break;
            case ArenaLoadoutScreen.Items: Move(direction); break;
            case ArenaLoadoutScreen.Equipment or ArenaLoadoutScreen.Ammo when _row < Slots.Length:
                if (GroupRow) { OpenAmmo(); break; }
                var items = TypeItems(CurrentType);
                var index = items.ToList().FindIndex(item => item?.Id == ChosenItem(CurrentType)?.Id);
                Choose(CurrentType, items[(index + direction % items.Count + items.Count) % items.Count]); break;
        }
    }

    public void Confirm()
    {
        switch (Screen)
        {
            case ArenaLoadoutScreen.Side:
                var rows = SideRows; if (rows.Count == 0) { return; }
                Side = rows[_sideRow].Side;
                Screen = ArenaLoadoutScreen.Character; break;
            case ArenaLoadoutScreen.Character:
                if (Hero.Length == 0) { return; }
                _equipmentOpened = true;
                _equipmentVideo = new MenuVideo("*VIDEO_Gui_CharBird_02B", ++_videoVersion, Sound: true);
                Screen = ArenaLoadoutScreen.OpeningEquipment; break;
            case ArenaLoadoutScreen.Equipment or ArenaLoadoutScreen.Ammo:
                if (_row == Slots.Length) { if (Screen == ArenaLoadoutScreen.Ammo) { Back(); } else { Depart(); } break; }
                if (GroupRow) { OpenAmmo(); break; }
                _itemsReturn = Screen;
                _itemRow = Math.Max(0, TypeItems(CurrentType).ToList().FindIndex(item => item?.Id == ChosenItem(CurrentType)?.Id));
                _itemFirst = 0; Screen = ArenaLoadoutScreen.Items; break;
            case ArenaLoadoutScreen.Items:
                Choose(CurrentType, TypeItems(CurrentType)[_itemRow]);
                Screen = _itemsReturn; break;
        }
    }

    /// <summary>One screen back; false on the first screen of the window the server opened (the pause menu takes Escape).</summary>
    public bool Back()
    {
        switch (Screen)
        {
            case ArenaLoadoutScreen.Items: Screen = _itemsReturn; break;
            case ArenaLoadoutScreen.Ammo: _ammoGroup = 0; _row = _ammoParentRow; Screen = ArenaLoadoutScreen.Equipment; break;
            case ArenaLoadoutScreen.Equipment: Screen = ArenaLoadoutScreen.Character; break;
            case ArenaLoadoutScreen.Character: Screen = ArenaLoadoutScreen.Side; break;
            case ArenaLoadoutScreen.Side:
                if (Entering) { return false; }
                Close(); break;
        }
        _pressed = "";
        return true;
    }

    private void OpenAmmo()
    {
        _ammoGroup = CurrentType; _ammoParentRow = _row; _row = 0; Screen = ArenaLoadoutScreen.Ammo;
    }

    private void Depart()
    {
        _departureVideo = new MenuVideo("*VIDEO_Gui_CharBird_02C", ++_videoVersion, Sound: true);
        Screen = ArenaLoadoutScreen.Outro;
    }

    public void Hover(Vector2 point)
    {
        var id = HitTest(point);
        if (id.Length == 0) { return; }
        var parts = id.Split(':');
        var index = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : -1;
        switch (parts[0])
        {
            case "row" or "left" or "right": _row = index; break;
            case "item": _itemRow = index; break;
            case "continue" or "back": _row = Slots.Length; break;
        }
    }

    /// <summary>A press and its release on the same thing act on it, as the menus' buttons do.</summary>
    public void Pointer(Vector2 point, bool down)
    {
        if (!InputReady) { _pressed = ""; return; }
        var id = HitTest(point);
        if (down) { _pressed = id; return; }
        if (id.Length == 0 || id != _pressed) { _pressed = ""; return; }
        _pressed = "";
        Hover(point);
        switch (id.Split(':')[0])
        {
            case "previous": Horizontal(-1); break;
            case "next": Horizontal(1); break;
            case "left": Horizontal(-1); break;
            case "right": Horizontal(1); break;
            default: Confirm(); break;
        }
    }

    private string HitTest(Vector2 point)
    {
        switch (Screen)
        {
            case ArenaLoadoutScreen.Side or ArenaLoadoutScreen.Character:
                return Inside(new Vector4(40, 260, 32, 32), point) ? "previous" : Inside(new Vector4(260, 260, 32, 32), point) ? "next"
                    : Inside(new Vector4(75, 260, 180, 32), point) ? "hero" : "";
            case ArenaLoadoutScreen.Items:
                var (first, count) = ItemWindow();
                for (var i = 0; i < count; i++) { if (Inside(RowBounds(i), point)) { return "item:" + Number(first + i); } }
                return "";
            case ArenaLoadoutScreen.Equipment or ArenaLoadoutScreen.Ammo:
                var slots = Slots.Length;
                for (var i = 0; i < slots; i++)
                {
                    if (i == _row && TypeItems(Slots[i].Type).Count > 1 && (Slots[i].Type & 0x8000) == 0)
                    {
                        if (Inside(ArrowBounds(i, false), point)) { return "left:" + Number(i); }
                        if (Inside(ArrowBounds(i, true), point)) { return "right:" + Number(i); }
                    }
                    if (Inside(RowBounds(i), point)) { return "row:" + Number(i); }
                }
                if (Screen == ArenaLoadoutScreen.Ammo) { return Inside(RowBounds(slots), point) ? "back" : ""; }
                return Inside(ContinueBounds, point) ? "continue" : "";
            default:
                return "";
        }
    }

    private (int First, int Count) ItemWindow()
    {
        var items = TypeItems(CurrentType).Count;
        _itemFirst = KeepVisible(_itemFirst, _itemRow, items);
        return (_itemFirst, Math.Min(items - _itemFirst, ListRows));
    }

    /// <summary>The rows a list of items shows at once, here and on the campaign's equipment screen.</summary>
    internal const int ListRows = 7;

    /// <summary>The first row shown: it moves only as far as the selected one needs, so the pointer never scrolls.</summary>
    internal static int KeepVisible(int first, int selected, int count) =>
        Math.Clamp(Math.Clamp(first, Math.Max(0, selected - ListRows + 1), Math.Max(0, selected)), 0, Math.Max(0, count - ListRows));

    private static Vector4 RowBounds(int row) => new(40, 58 + row * 25, 268, 25);
    private static Vector4 ArrowBounds(int row, bool right) => new(right ? 290 : 38, 60 + row * 25, 18, 22);
    private static bool Inside(Vector4 bounds, Vector2 point) =>
        point.X >= bounds.X && point.X < bounds.X + bounds.Z && point.Y >= bounds.Y && point.Y < bounds.Y + bounds.W;
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // ---- Drawing ----

    public void Render(IOverlaySink sink, float time)
    {
        if (!Visible) { return; }
        // GW100572A0: the white highlight, alpha 15..27, as the campaign's equipment.
        var selection = ((uint)((Math.Sin(time * 4.0) + 1) * 128 * 0.050000001 + 15) << 24) | 0xFFFFFF;
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
        var character = Screen is ArenaLoadoutScreen.Intro or ArenaLoadoutScreen.Side or ArenaLoadoutScreen.Character;
        Background(_characterVideo);
        if (!character && _equipmentOpened) { Background(_equipmentVideo); }
        if (Screen == ArenaLoadoutScreen.Outro) { Background(_departureVideo); }
        if (Screen is ArenaLoadoutScreen.Intro or ArenaLoadoutScreen.OpeningEquipment or ArenaLoadoutScreen.Outro) { return; }
        if (!character)
        {
            sink.Image("*VIDEO_Gui_CharBird_02LA", new Vector4(0, 0, 640, 480), 0xFF7F7F7F, new Vector4(0, 0, 512, 480));
            sink.Rectangle(new Vector4(40, 56, 270, 194), 0x70000000);
        }
        var title = Screen switch
        {
            ArenaLoadoutScreen.Side => "§LREMAKE_SIDE",
            ArenaLoadoutScreen.Character => "§LMENU_EQUIPSEL",
            _ => "§LMENU_EQUIP",
        };
        Label(text.Format(title), new Vector2(320, 24), 26, 0x80B4C8FA, 640, true);
        switch (Screen)
        {
            case ArenaLoadoutScreen.Side: RenderSides(sink, selection); break;
            case ArenaLoadoutScreen.Character: RenderCharacter(sink, selection, time); break;
            default: RenderEquipment(sink, selection, time); break;
        }

        void Background(MenuVideo video) => sink.Image(video.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7F, new Vector4(0, 0, 512, 480));

        void Label(string label, Vector2 at, float size, uint color, float width, bool centered = false, int phase = 2) =>
            DrawLabel(sink, label, at, size, color, width, centered, phase);
    }

    private void RenderSides(IOverlaySink sink, uint selection)
    {
        // Laid out as the character screen: the side between the arrows, its heroes on the plate below.
        var rows = SideRows;
        if (rows.Count == 0) { return; }
        var row = rows[Math.Clamp(_sideRow, 0, rows.Count - 1)];
        Arrows(sink, selection);
        DrawLabel(sink, row.Label, new Vector2(170, 275), 18, 0x80B4C8FA, 190, true, phase: 0);
        var heroes = string.Join(", ", catalog.Heroes(row.Side).Select(hero => text.Format("§LCHAR_" + hero.ToUpperInvariant())));
        var lines = heroes + (Entering ? "" : "\n\n" + text.Format("§LREMAKE_NEXTSPAWN"));
        DrawLabel(sink, lines, new Vector2(48, 350), 14, 0x80B4C8FA, 245);
    }

    private static void Arrows(IOverlaySink sink, uint selection)
    {
        sink.Rectangle(new Vector4(75, 264, 180, 28), selection);
        sink.AdditiveImage("*VIDEO_Gui_CharBird_LA", new Vector4(40, 260, 32, 32), 0xFF7F7F7F, new Vector4(45, 50, 32, 32));
        sink.AdditiveImage("*VIDEO_Gui_CharBird_RA", new Vector4(260, 260, 32, 32), 0xFF7F7F7F, new Vector4(35, 50, 32, 32));
    }

    private void RenderCharacter(IOverlaySink sink, uint selection, float time)
    {
        Arrows(sink, selection);
        DrawLabel(sink, text.Format("§LCHAR_" + Hero.ToUpperInvariant()), new Vector2(170, 275), 18, 0x80B4C8FA, 190, true, phase: 0);
        // Health first (owner, 2026-11-30); the armour's template may differ.
        var template = catalog.Template(Choice) ?? "Player_" + Hero;
        var description = text.Format("§LREMAKE_HEALTH", Number(catalog.Health(template))) + "\n" + text.Format("§LCHARDESC_" + Hero.ToUpperInvariant());
        DrawLabel(sink, description, new Vector2(48, 350), 14, 0x80B4C8FA, 245);
        Preview(sink, time);
    }

    private void RenderEquipment(IOverlaySink sink, uint selection, float time)
    {
        var slots = Slots;
        var items = Screen == ArenaLoadoutScreen.Items ? TypeItems(CurrentType) : [];
        var (first, shown) = Screen == ArenaLoadoutScreen.Items ? ItemWindow() : (0, slots.Length);
        for (var row = 0; row < shown; row++)
        {
            var y = 60 + row * 25;
            var group = Screen != ArenaLoadoutScreen.Items && (slots[row].Type & 0x8000) != 0;
            var item = Screen == ArenaLoadoutScreen.Items ? items[first + row] : group ? null : ChosenItem(slots[row].Type);
            if (Screen == ArenaLoadoutScreen.Items ? first + row == _itemRow : row == _row)
            { sink.Rectangle(new Vector4(38, y - 2, 270, 25), selection); }
            if (Screen != ArenaLoadoutScreen.Items && slots[row].Icon is { Length: > 0 } icon)
            { sink.AdditiveImage(_ammoGroup == 0 ? icon : "GUI_ICON_ARROWS32", new Vector4(55, y, 22, 22), 0xFF7F7F7F); }
            if (group) { DrawLabel(sink, "v", new Vector2(299, y), 16, 0x80F5D7BE, 18, true, phase: row); }
            else if (Screen != ArenaLoadoutScreen.Items && row == _row && TypeItems(slots[row].Type).Count > 1)
            {
                var left = ArrowBounds(row, false); var right = ArrowBounds(row, true);
                DrawLabel(sink, "<", new Vector2(left.X + left.Z / 2, left.Y), 16, 0x80F5D7BE, left.Z, true, phase: row);
                DrawLabel(sink, ">", new Vector2(right.X + right.Z / 2, right.Y), 16, 0x80F5D7BE, right.Z, true, phase: row);
            }
            var label = group ? AmmoGroupName(slots[row]) : item is null ? text.Format("§LMENU_EMPTYSLOT") : text.Format(item.Name, Number(item.Quantity));
            var x = Screen == ArenaLoadoutScreen.Items ? 48 : 80;
            DrawLabel(sink, label, new Vector2(x, y), 16, 0x80B4C8FA, Screen == ArenaLoadoutScreen.Items ? 250 : 205, phase: row, singleLine: true);
        }
        if (Screen == ArenaLoadoutScreen.Equipment)
        {
            if (_row == slots.Length) { sink.Rectangle(ContinueBounds, selection); }
            DrawLabel(sink, text.Format("§LMENU_ENTERGAME"), new Vector2(170, 278), 22, 0x80B4C8FA, 248, true, phase: slots.Length);
        }
        else if (Screen == ArenaLoadoutScreen.Ammo)
        {
            var y = 60 + slots.Length * 25;
            if (_row == slots.Length) { sink.Rectangle(new Vector4(38, y - 2, 270, 25), selection); }
            DrawLabel(sink, text.Format("§LMENU_BACK"), new Vector2(48, y), 16, 0x80B4C8FA, 245, phase: slots.Length);
        }
        var described = Screen == ArenaLoadoutScreen.Items ? items[_itemRow] : _row < slots.Length && !GroupRow ? ChosenItem(CurrentType) : null;
        if (described is not null)
        { DrawLabel(sink, text.Format(described.Description, Number(described.Quantity)), new Vector2(48, 350), 14, 0x80B4C8FA, 245); }
        Preview(sink, time);
    }

    private string AmmoGroupName((int Type, string Icon, string Label) slot)
    {
        var quantity = Chosen.Values.Select(id => catalog.Items(Side, Hero).FirstOrDefault(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            .Where(item => item is not null && InAmmoGroup(item.Type, slot.Type)).Sum(item => item!.Quantity);
        return quantity == 0 ? text.Format("§LMENU_NOAMMO") : text.Format(slot.Label, Number(quantity));
    }

    // The character as it will appear: a hero's armour picks its model (Player_…A1–A3).
    private void Preview(IOverlaySink sink, float time)
    {
        var template = catalog.Template(Choice) ?? "Player_" + Hero;
        if (!_models.TryGetValue(template, out var model)) { model = catalog.Model(template); _models[template] = model; }
        if (model.Length > 0) { sink.Model(model, PreviewBounds, time, Animation, 0, time); }
    }

    private void DrawLabel(IOverlaySink sink, string label, Vector2 at, float size, uint color, float width, bool centered = false, int phase = 2, bool singleLine = false)
    {
        if (singleLine) { while (size > 1 && sink.TextLines(Font, label, size, width) > 1) { size -= 0.25f; } }
        // GW10049BC0: one float counter grows with every label, not with the frame's time.
        _textPhase += 0.002f;
        var alpha = (uint)((Math.Sin(_textPhase + phase * 15.0) + 1) * 128 * 0.14285715 + 105);
        sink.Text(Font, label, at, size, (alpha << 24) | (color & 0xFFFFFF), width, centered, outline: false);
    }
}
