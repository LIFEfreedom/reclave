using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

public enum CampaignEquipmentScreen { Intro, Character, OpeningEquipment, Equipment, Ammo, Items, Outro }

public sealed partial class CampaignWindow
{
    private int _equipmentVideoVersion, _equipmentRow;
    private int _ammoGroup, _ammoParentRow;
    private float _equipmentTextPhase;
    private MenuVideo _characterVideo, _equipmentVideo, _departureVideo;
    private MenuVideo[] _equipmentStills = [];
    private bool _equipmentOpened, _equipmentReadyQueued, _equipmentReadySent, _equipmentFadeQueued;
    public CampaignEquipmentScreen EquipmentScreen { get; private set; }
    /// <summary>The server's m_Data[2] of the game object, set by equip_fadecharacter 1 (GC:1004C365).</summary>
    public bool EquipmentCharacterShown { get; private set; }
    /// <summary>
    /// The world with the hero, between the window's background videos and its foreground (GW:1005C0D0).
    /// In phase 8 the original draws the world only once the game object's m_Data[2] is set (GC:10040895).
    /// The flag is the game's, so in the remake the window also waits for its own intro 02A: a guest
    /// whose video is still running does not get the hero because the host's video ended first.
    /// </summary>
    public bool EquipmentSceneVisible => Phase == 8 && EquipmentCharacterShown && EquipmentScreen != CampaignEquipmentScreen.Intro;
    public bool EquipmentInputReady => Phase == 8 && !EquipmentReady && !EquipmentWaiting && EquipmentScreen is CampaignEquipmentScreen.Character
        or CampaignEquipmentScreen.Equipment or CampaignEquipmentScreen.Ammo or CampaignEquipmentScreen.Items;
    /// <summary>
    /// Remake, coop: the player is ready and the others are not. The window stays on the equipment
    /// list, headed «Ожидаем других игроков», and its one choice «Отменить» leaves the network game.
    /// Before the server's answer the sent equipnext already counts.
    /// </summary>
    public bool EquipmentWaiting => Phase == 8 && EquipmentScreen == CampaignEquipmentScreen.Equipment && (EquipmentReady || _equipmentReadySent);
    // «Войти в игру» and «Отменить» share a row: a second Enter of the same press does not leave the game.
    private const double LeaveDelaySeconds = 1;
    private double _equipmentWaitingSince = double.NegativeInfinity;
    // When equipnext was sent last: a readiness the server has not confirmed is sent again. Null — sent
    // since the last update: the clock stands while the host holds the game, so the next update sets it (X-8).
    private double? _equipmentReadySentAt;
    // How many saves the server had failed to write when the window last looked.
    private int _saveFailures;
    public IReadOnlyList<MenuVideo> CampaignVideos
    {
        get
        {
            if (Phase == 5 && MapVideo is { } map) { return [map]; }
            if (Phase != 8) { return []; }
            var videos = new List<MenuVideo> { _characterVideo };
            if (_equipmentOpened) { videos.Add(_equipmentVideo); }
            if (EquipmentScreen == CampaignEquipmentScreen.Outro) { videos.Add(_departureVideo); }
            return videos;
        }
    }

    /// <summary>
    /// The one-frame stills of phase 8: the arrows LA and RA and the foreground frames 01LA, 00LA and
    /// 02LA that lay the lower wing over the hero. The original reads them as textures the moment a
    /// state draws them; here each is a decoder of its own, and one opened at the switch of the screen
    /// had no frame for its first moments, so the hero blinked in front of the wing. They open with
    /// the window, alongside its intro, and stay loaded for the whole phase.
    /// </summary>
    public IReadOnlyList<MenuVideo> EquipmentStills => Phase == 8 ? _equipmentStills : [];

    private void ResetEquipmentScreen()
    {
        EquipmentScreen = CampaignEquipmentScreen.Intro;
        _equipmentTextPhase = 0;
        _equipmentRow = 0; _equipmentOpened = _equipmentReadyQueued = _equipmentReadySent = _equipmentFadeQueued = false;
        _equipmentWaitingSince = double.NegativeInfinity;
        _ammoGroup = _ammoParentRow = 0;
        _characterVideo = new MenuVideo("*VIDEO_Gui_CharBird_02A", ++_equipmentVideoVersion, Sound: true);
        var version = _characterVideo.Version;
        _equipmentStills = [Still("LA"), Still("RA"), Still("01LA"), Still("00LA"), Still("02LA")];
        MenuVideo Still(string name) => new("*VIDEO_Gui_CharBird_" + name, version);
        _equipmentVideo = _departureVideo = default;
        _focusMode = false; CancelPointer();
        ClearEquipmentPredictions();
    }

    public void CompleteEquipmentVideo(MenuVideo video)
    {
        if (Phase != 8) { return; }
        // GW1005C0D0: конец 02A переводит окно в выбор (состояние 3) и шлёт equip_fadecharacter 1.
        if (video == _characterVideo && EquipmentScreen == CampaignEquipmentScreen.Intro)
        { EquipmentScreen = CampaignEquipmentScreen.Character; _equipmentFadeQueued = true; }
        else if (video == _equipmentVideo && EquipmentScreen == CampaignEquipmentScreen.OpeningEquipment)
        { EquipmentScreen = CampaignEquipmentScreen.Equipment; _equipmentRow = EquipmentTypes.Length; }
        else if (video == _departureVideo && EquipmentScreen == CampaignEquipmentScreen.Outro && !_equipmentReadySent)
        { _equipmentReadyQueued = true; }
    }

    private void OpenEquipmentScreen()
    {
        _equipmentOpened = true;
        _equipmentVideo = new MenuVideo("*VIDEO_Gui_CharBird_02B", ++_equipmentVideoVersion, Sound: true);
        EquipmentScreen = CampaignEquipmentScreen.OpeningEquipment; _focusMode = false; CancelPointer();
    }

    public bool Back(out string? command)
    {
        command = null;
        if (!CapturesInput || Phase != 8) { return false; }
        CancelPointer(); _focusMode = false;
        // Отправленная готовность уже считается: вернуться к герою, пока ответ в пути, нельзя (X-1).
        if (EquipmentReady || EquipmentWaiting) { return true; }
        switch (EquipmentScreen)
        {
            case CampaignEquipmentScreen.Character: command = CanAdvance ? "gui_prev 8" : null; break;
            case CampaignEquipmentScreen.Equipment: EquipmentScreen = CampaignEquipmentScreen.Character; break;
            case CampaignEquipmentScreen.Ammo:
                _ammoGroup = 0; _equipmentRow = _ammoParentRow;
                EquipmentScreen = CampaignEquipmentScreen.Equipment; SelectEquipmentRow(); break;
            case CampaignEquipmentScreen.Items: EquipmentScreen = CampaignEquipmentScreen.Equipment; SelectEquipmentRow(); break;
        }
        EnsureLayout(); return true;
    }

    private readonly record struct EquipmentSlot(int Type, string Icon, string Label);

    // GW1005AB40: порядок и группы задаются ITEMSLOT/SUBSLOT героя в Campaign.xrg.
    private List<EquipmentSlot> EquipmentSlots
    {
        get
        {
            if (definition.Character(Character) is not { } hero)
            {
                return [.. Equipment.Where(item => item.GetValue("AVAILABLE") == "1").Select(ItemType).Distinct()
                    .OrderBy(EquipmentTypeOrder).ThenBy(type => type).Select(type => new EquipmentSlot(type, DefaultEquipmentTypeIcon(type), ""))];
            }
            var slots = new List<EquipmentSlot>();
            var prefix = _ammoGroup == 0 ? "ITEMSLOT" : "SUBSLOT";
            for (var i = 0; hero.GetValue(prefix + i.ToString(CultureInfo.InvariantCulture)) is { } value; i++)
            {
                var fields = value.Split(',', StringSplitOptions.TrimEntries);
                var type = KeyFlags.Number(fields[0]);
                if (_ammoGroup != 0 && !InAmmoGroup(type, _ammoGroup)
                    || fields.Length > 2 && fields[2].Length > 0 && _progress?.IsOpen(fields[2]) != true) { continue; }
                var icon = (fields.Length > 1 ? fields[1] : "").Split(':', 2);
                slots.Add(new EquipmentSlot(type, _ammoGroup == 0 ? icon[0] : "GUI_ICON_ARROWS32", icon.Length > 1 ? icon[1] : ""));
            }
            return slots;
        }
    }
    private int[] EquipmentTypes => [.. EquipmentSlots.Select(slot => slot.Type)];
    private bool SelectedAmmoGroup => _ammoGroup == 0 && (CurrentEquipmentType & 0x8000) != 0;
    private static bool InAmmoGroup(int type, int group) => type >= (group & 0xFFF) && type <= (group & 0xFFF) + 0xE;
    private string AmmoGroupName(EquipmentSlot slot)
    {
        var quantity = Equipment.Where(item => item.GetValue("OWNED") == "1" && InAmmoGroup(ItemType(item), slot.Type))
            .Sum(item => int.Parse(item.GetValue("QUANTITY") ?? "0", CultureInfo.InvariantCulture));
        return quantity == 0 ? text.Format("§LMENU_NOAMMO") : text.Format(slot.Label, quantity.ToString(CultureInfo.InvariantCulture));
    }
    private void OpenAmmoGroup()
    {
        _ammoGroup = CurrentEquipmentType; _ammoParentRow = _equipmentRow;
        _equipmentRow = 0; EquipmentScreen = CampaignEquipmentScreen.Ammo;
        SelectEquipmentRow(); CancelPointer(); EnsureLayout();
    }
    // В оригинале щит идёт перед дальним оружием, боеприпасы — перед зельями.
    private static int EquipmentTypeOrder(int type) => type switch { 0x101 => 0x10, >= 0x110 and < 0x200 => 0x105, _ => type };
    private static string DefaultEquipmentTypeIcon(int type) => type switch
    {
        0 => "GUI_ICON_SWORDS32", 0x20 => "GUI_ICON_BOWS32", 0x21 => "GUI_ICON_CROSSBOWS32",
        0x101 => "GUI_ICON_SHIELDS32", 0x106 => "GUI_ICON_POTIONS32", 0x200 => "GUI_ICON_ARMOURS32",
        >= 0x110 and < 0x200 => "GUI_ICON_ARROWS32", _ => "",
    };
    private static int ItemType(RegistryNode item) => int.TryParse(item.GetValue("TYPE"), NumberStyles.Integer,
        CultureInfo.InvariantCulture, out var type) ? type : 0;
    // null — выбираемый пустой слот; каталог сервера содержит только настоящие предметы.
    private IReadOnlyList<RegistryNode?> TypeItems(int type) => [null, .. Equipment.Where(item => ItemType(item) == type)];
    private int CurrentEquipmentType => EquipmentTypes.Length == 0 ? 0 : EquipmentTypes[Math.Min(_equipmentRow, EquipmentTypes.Length - 1)];
    private RegistryNode? OwnedEquipment(int type) => Equipment.FirstOrDefault(item => ItemType(item) == type && item.GetValue("OWNED") == "1");

    private void SelectEquipmentRow()
    {
        var types = EquipmentTypes; _equipmentRow = Math.Clamp(_equipmentRow, 0, types.Length);
        if (_equipmentRow == types.Length) { return; }
        var item = SelectedAmmoGroup ? null : OwnedEquipment(types[_equipmentRow]);
        _itemSelection = Equipment.ToList().FindIndex(candidate => candidate.Key == item?.Key);
    }

    private void MoveEquipmentSelection(int direction)
    {
        if (!EquipmentInputReady || EquipmentScreen == CampaignEquipmentScreen.Character) { return; }
        _focusMode = false;
        if (EquipmentScreen == CampaignEquipmentScreen.Items)
        {
            var items = TypeItems(CurrentEquipmentType); if (items.Count == 0) { return; }
            var index = items.ToList().FindIndex(item => (item?.Key ?? "") == SelectedItem);
            _itemSelection = Equipment.ToList().FindIndex(item => item.Key == items[(index + direction % items.Count + items.Count) % items.Count]?.Key);
        }
        else { _equipmentRow = (_equipmentRow + direction % (EquipmentTypes.Length + 1) + EquipmentTypes.Length + 1) % (EquipmentTypes.Length + 1); SelectEquipmentRow(); }
        EnsureLayout();
    }

    public string? HorizontalCommand(int direction)
    {
        if (Phase == 5) { MoveMapLocation(direction); return null; }
        if (!EquipmentInputReady) { return null; }
        if (EquipmentScreen == CampaignEquipmentScreen.Character) { return CharacterCommand(direction); }
        if (EquipmentScreen == CampaignEquipmentScreen.Items) { MoveEquipmentSelection(direction); return null; }
        if (_equipmentRow >= EquipmentTypes.Length) { return null; }
        if (SelectedAmmoGroup) { OpenAmmoGroup(); return null; }
        var items = TypeItems(CurrentEquipmentType); if (items.Count == 0) { return null; }
        var index = items.ToList().FindIndex(item => (item?.Key ?? "") == SelectedItem);
        _itemSelection = Equipment.ToList().FindIndex(item => item.Key == items[(index + direction % items.Count + items.Count) % items.Count]?.Key);
        EnsureLayout(); return EquipmentScreen == CampaignEquipmentScreen.Ammo ? null : ItemCommand(true);
    }

    private string? ConfirmEquipment()
    {
        if (EquipmentWaiting) { return LeaveEquipmentWaiting(); }
        if (!EquipmentInputReady) { return null; }
        if (EquipmentScreen == CampaignEquipmentScreen.Character) { OpenEquipmentScreen(); return null; }
        if (EquipmentScreen == CampaignEquipmentScreen.Items)
        {
            var command = ItemCommand(true);
            if (command is not null || _itemSelection < 0 || Equipment.FirstOrDefault(item => item.Key == SelectedItem)?.GetValue("OWNED") == "1")
            { EquipmentScreen = CampaignEquipmentScreen.Equipment; }
            return command;
        }
        if (EquipmentScreen == CampaignEquipmentScreen.Ammo)
        {
            if (_equipmentRow == EquipmentTypes.Length) { Back(out _); return null; }
            return ItemCommand(true);
        }
        if (_equipmentRow == EquipmentTypes.Length) { return ReadyCommand(); }
        if (SelectedAmmoGroup) { OpenAmmoGroup(); return null; }
        _itemFirst = 0; EquipmentScreen = CampaignEquipmentScreen.Items; EnsureLayout(); return null;
    }

    private int FirstItem(IReadOnlyList<RegistryNode?> items, int selected) =>
        _itemFirst = ArenaLoadoutWindow.KeepVisible(_itemFirst, selected, items.Count);

    private static Vector4 EquipmentArrowBounds(int row, bool right) => new(right ? 290 : 38, 60 + row * 25, 18, 22);

    private string? LeaveEquipmentWaiting() =>
        CapturesInput && EquipmentWaiting && _scoreboardClock - _equipmentWaitingSince >= LeaveDelaySeconds ? LeaveGameCommand : null;

    private void BuildEquipmentLayout(RegistryNode root)
    {
        if (EquipmentWaiting) { Add("leave", new Vector4(45, 273, 248, 27)); return; }
        if (!EquipmentInputReady) { return; }
        if (EquipmentScreen == CampaignEquipmentScreen.Character)
        {
            Add("previous", new Vector4(40, 260, 32, 32)); Add("next", new Vector4(260, 260, 32, 32));
            Add("character-confirm", new Vector4(75, 260, 180, 32)); return;
        }
        if (EquipmentScreen == CampaignEquipmentScreen.Items)
        {
            var items = TypeItems(CurrentEquipmentType); var selected = items.ToList().FindIndex(item => (item?.Key ?? "") == SelectedItem);
            var first = FirstItem(items, selected);
            for (var i = first; i < Math.Min(items.Count, first + ArenaLoadoutWindow.ListRows); i++)
            { Add("equipment-item:" + items[i]?.Key, new Vector4(40, 58 + (i - first) * 25, 268, 25)); }
        }
        else
        {
            var types = EquipmentTypes;
            for (var i = 0; i < types.Length; i++)
            {
                if (i == _equipmentRow && TypeItems(types[i]).Count > 1)
                {
                    Add("equipment-left:" + i, EquipmentArrowBounds(i, false));
                    Add("equipment-right:" + i, EquipmentArrowBounds(i, true));
                }
                Add("equipment-row:" + i, new Vector4(40, 58 + i * 25, 268, 25));
            }
            if (EquipmentScreen == CampaignEquipmentScreen.Ammo)
            { Add("equipment-back", new Vector4(40, 58 + types.Length * 25, 268, 25)); }
            else { Add("continue", new Vector4(45, 273, 248, 27)); }
        }
        void Add(string id, Vector4 bounds)
        {
            var button = Button(id, bounds, "", true); button.SetValue("STYLE", "HIDDENFOCUS"); button.SetValue("NO_PAINT_BACKGROUND", "1"); root.Add(button);
        }
    }

    private void HoverEquipment(Vector2 point)
    {
        if (!EquipmentInputReady) { return; }
        EnsureLayout(); _gui?.Hover(point);
        if (_gui?.Focus is not { } focus) { return; }
        if (focus.StartsWith("equipment-row:", StringComparison.Ordinal)
            || focus.StartsWith("equipment-left:", StringComparison.Ordinal) || focus.StartsWith("equipment-right:", StringComparison.Ordinal))
        {
            var row = int.Parse(focus[(focus.LastIndexOf(':') + 1)..], CultureInfo.InvariantCulture);
            if (_equipmentRow != row) { _equipmentRow = row; SelectEquipmentRow(); }
        }
        else if (focus.StartsWith("equipment-item:", StringComparison.Ordinal))
        { _itemSelection = Equipment.ToList().FindIndex(item => item.Key == focus[15..]); }
        else if (focus is "continue" or "equipment-back") { _equipmentRow = EquipmentTypes.Length; }
    }

    private bool EquipmentAction(string id, out string? command)
    {
        command = null;
        if (id == "leave") { command = LeaveEquipmentWaiting(); return true; }
        if (id == "equipment-back") { Back(out command); return true; }
        if (id == "character-confirm") { command = ConfirmEquipment(); return true; }
        if (id.StartsWith("equipment-left:", StringComparison.Ordinal) || id.StartsWith("equipment-right:", StringComparison.Ordinal))
        {
            var row = int.Parse(id[(id.LastIndexOf(':') + 1)..], CultureInfo.InvariantCulture);
            if (_equipmentRow != row) { _equipmentRow = row; SelectEquipmentRow(); }
            command = HorizontalCommand(id.StartsWith("equipment-right:", StringComparison.Ordinal) ? 1 : -1); return true;
        }
        if (id.StartsWith("equipment-row:", StringComparison.Ordinal))
        {
            var row = int.Parse(id[14..], CultureInfo.InvariantCulture);
            if (_equipmentRow != row) { _equipmentRow = row; SelectEquipmentRow(); }
            if (SelectedAmmoGroup) { OpenAmmoGroup(); }
            else if (EquipmentScreen == CampaignEquipmentScreen.Ammo) { command = ItemCommand(true); }
            EnsureLayout(); return true;
        }
        if (id.StartsWith("equipment-item:", StringComparison.Ordinal))
        { _itemSelection = Equipment.ToList().FindIndex(item => item.Key == id[15..]); command = ConfirmEquipment(); return true; }
        return false;
    }

    private void RenderEquipment(ClientRegistry registry, IOverlaySink sink, float time, Action<IOverlaySink>? scene)
    {
        // GW100572A0: белая подложка, alpha 15..27, независимая от фазы текста.
        var selectionColor = ((uint)((Math.Sin(time * 4.0) + 1) * 128 * 0.050000001 + 15) << 24) | 0xFFFFFF;
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
        var character = EquipmentScreen is CampaignEquipmentScreen.Intro or CampaignEquipmentScreen.Character;
        // Новый декодер ещё может не выдать кадр: предыдущий фон остаётся под переходом.
        Background(_characterVideo);
        if (!character && _equipmentOpened) { Background(_equipmentVideo); }
        if (EquipmentScreen == CampaignEquipmentScreen.Outro) { Background(_departureVideo); }
        // GW1005C0D0: мир с героем лежит поверх фоновых видео, а поверх героя окно кладёт кадр переднего
        // плана с альфой — нижнее крыло и рамку панели: 01LA при выборе (состояние 3), 00LA справа при
        // переходе (5), 02LA при снаряжении (6). Так герой стоит между крыльями. Масштаб текстуры
        // (0.8, 1): 512 текселей по X на 640 единиц экрана.
        if (EquipmentSceneVisible) { scene?.Invoke(sink); }
        if (EquipmentScreen == CampaignEquipmentScreen.Character)
        { sink.Image("*VIDEO_Gui_CharBird_01LA", new Vector4(0, 0, 640, 480), 0xFF7F7F7F, new Vector4(0, 0, 512, 480)); }
        else if (EquipmentScreen == CampaignEquipmentScreen.OpeningEquipment)
        {
            // 00LA (256 текселей) начинается с x = 320 и обрезан прямоугольником x 350…640.
            sink.Image("*VIDEO_Gui_CharBird_00LA", new Vector4(350, 0, 290, 480), 0xFF7F7F7F, new Vector4(24, 0, 232, 480));
        }
        if (EquipmentScreen is CampaignEquipmentScreen.Intro or CampaignEquipmentScreen.OpeningEquipment or CampaignEquipmentScreen.Outro) { return; }
        if (!character)
        {
            sink.Image("*VIDEO_Gui_CharBird_02LA", new Vector4(0, 0, 640, 480), 0xFF7F7F7F, new Vector4(0, 0, 512, 480));
            sink.Rectangle(new Vector4(40, 56, 270, 194), 0x70000000);
        }
        Label(text.Format(EquipmentWaiting ? "§LREMAKE_WAITINGPLAYERS" : character ? "§LMENU_EQUIPSEL" : "§LMENU_EQUIP"), new Vector2(320, 24), 26, 0x80B4C8FA, 640, true);
        if (character)
        {
            sink.Rectangle(new Vector4(75, 264, 180, 28), selectionColor);
            sink.AdditiveImage("*VIDEO_Gui_CharBird_LA", new Vector4(40, 260, 32, 32), 0xFF7F7F7F, new Vector4(45, 50, 32, 32));
            sink.AdditiveImage("*VIDEO_Gui_CharBird_RA", new Vector4(260, 260, 32, 32), 0xFF7F7F7F, new Vector4(35, 50, 32, 32));
            Label(text.Format("§LCHAR_" + Character.ToUpperInvariant()), new Vector2(170, 275), 18, 0x80B4C8FA, 190, true, phase: 0);
            Label(text.Format("§LCHARDESC_" + Character.ToUpperInvariant()), new Vector2(48, 350), 14, 0x80B4C8FA, 245);
        }
        else
        {
            var slots = EquipmentSlots;
            var types = slots.Select(slot => slot.Type).ToArray();
            var items = EquipmentScreen == CampaignEquipmentScreen.Items ? TypeItems(CurrentEquipmentType) : [];
            var selected = items.ToList().FindIndex(item => (item?.Key ?? "") == SelectedItem);
            var first = EquipmentScreen == CampaignEquipmentScreen.Items ? FirstItem(items, selected) : 0;
            var count = EquipmentScreen == CampaignEquipmentScreen.Items ? Math.Min(items.Count - first, ArenaLoadoutWindow.ListRows) : types.Length;
            for (var row = 0; row < count; row++)
            {
                var group = EquipmentScreen != CampaignEquipmentScreen.Items && (types[row] & 0x8000) != 0;
                var item = EquipmentScreen == CampaignEquipmentScreen.Items ? items[row + first]
                    : EquipmentScreen == CampaignEquipmentScreen.Ammo && row == _equipmentRow
                        ? _itemSelection < 0 ? null : Equipment[_itemSelection] : OwnedEquipment(types[row]);
                var y = 60 + row * 25;
                if (EquipmentScreen == CampaignEquipmentScreen.Items ? row + first == selected : row == _equipmentRow)
                { sink.Rectangle(new Vector4(38, y - 2, 270, 25), selectionColor); }
                if (EquipmentScreen != CampaignEquipmentScreen.Items && slots[row].Icon is { Length: > 0 } icon)
                { sink.AdditiveImage(icon, new Vector4(55, y, 22, 22), 0xFF7F7F7F); }
                if (group)
                { Label("v", new Vector2(299, y), 16, 0x80F5D7BE, 18, true, phase: row); }
                else if (EquipmentScreen is CampaignEquipmentScreen.Equipment or CampaignEquipmentScreen.Ammo && row == _equipmentRow && TypeItems(types[row]).Count > 1)
                {
                    var left = EquipmentArrowBounds(row, false); var right = EquipmentArrowBounds(row, true);
                    Label("<", new Vector2(left.X + left.Z / 2, left.Y), 16, 0x80F5D7BE, left.Z, true, phase: row);
                    Label(">", new Vector2(right.X + right.Z / 2, right.Y), 16, 0x80F5D7BE, right.Z, true, phase: row);
                }
                var x = EquipmentScreen == CampaignEquipmentScreen.Items ? 48 : 80;
                Label(group ? AmmoGroupName(slots[row]) : item is null ? text.Format("§LMENU_EMPTYSLOT") : text.Format(item.GetValue("NAME") ?? item.Key, item.GetValue("QUANTITY") ?? "0"), new Vector2(x, y), 16, 0x80B4C8FA, EquipmentScreen == CampaignEquipmentScreen.Items ? 210 : 164, phase: row, singleLine: true);
                if (!group && item is not null) { Label(item.GetValue("PRICE") ?? "0", new Vector2(EquipmentScreen == CampaignEquipmentScreen.Items ? 260 : 248, y), 16, 0x80F5D7BE, 38, phase: row); }
            }
            if (EquipmentScreen == CampaignEquipmentScreen.Equipment)
            {
                if (_equipmentRow == types.Length) { sink.Rectangle(new Vector4(45, 273, 248, 27), selectionColor); }
                Label(text.Format(EquipmentWaiting ? "§LREMAKE_CANCEL" : "§LMENU_ENTERGAME"), new Vector2(170, 278), 22, 0x80B4C8FA, 248, true, phase: types.Length);
            }
            else if (EquipmentScreen == CampaignEquipmentScreen.Ammo)
            {
                var y = 60 + types.Length * 25;
                if (_equipmentRow == types.Length) { sink.Rectangle(new Vector4(38, y - 2, 270, 25), selectionColor); }
                Label(text.Format("§LMENU_BACK"), new Vector2(48, y), 16, 0x80B4C8FA, 245, phase: types.Length);
            }
            var refunded = EquipmentScreen == CampaignEquipmentScreen.Items ? int.Parse(OwnedEquipment(CurrentEquipmentType)?.GetValue("PRICE") ?? "0", CultureInfo.InvariantCulture) : 0;
            Label(text.Format("§LMENU_GOLD") + " " + (FreeGold + refunded).ToString(CultureInfo.InvariantCulture) + " / " + _progress!.Gold.ToString(CultureInfo.InvariantCulture), new Vector2(170, 309), 20, 0x80F5D7BE, 280, true, phase: 1);
            if (_equipmentRow < types.Length && Equipment.FirstOrDefault(item => item.Key == SelectedItem) is { } description)
            { Label(text.Format(description.GetValue("DESC") ?? "", description.GetValue("QUANTITY") ?? "0"), new Vector2(48, 350), 14, 0x80B4C8FA, 245); }
        }
        RenderSaveError(registry, sink);
        void Background(MenuVideo video) => sink.Image(video.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7F, new Vector4(0, 0, 512, 480));
        void Label(string label, Vector2 at, float size, uint color, float width, bool centered = false, int phase = 2, bool singleLine = false)
        {
            // Строка предмета не должна переноситься поверх следующего слота или цены.
            if (singleLine)
            { while (size > 1 && sink.TextLines("Clairvaux", label, size, width) > 1) { size -= 0.25f; } }
            // GW10049BC0: общий float-счётчик увеличивается на каждую надпись, а не по времени кадра.
            _equipmentTextPhase += 0.002f;
            var alpha = (uint)((Math.Sin(_equipmentTextPhase + phase * 15.0) + 1) * 128 * 0.14285715 + 105);
            sink.Text("Clairvaux", label, at, size, (alpha << 24) | (color & 0xFFFFFF), width, centered, outline: false);
        }
    }
}
