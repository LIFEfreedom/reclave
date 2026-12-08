using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

public sealed partial class CampaignWindow
{
    private GuiWindow? _gui;
    // ReviewV2 №174: сигнатура раскладки хранится полями и сравнивается поэлементно —
    // на кадр без изменений состояния ни одной аллокации (вместо string.Join на вызов).
    private bool _layoutHasWindow;
    private string _layoutWindow = "";
    private int _layoutPhase = -1;
    private bool _layoutCanAdvance;
    private bool _layoutWorldReady = true;
    private bool _layoutMapVideoReady;
    private CampaignEquipmentScreen _layoutEquipmentScreen;
    private int _layoutEquipmentRow = -1;
    private int _layoutAmmoGroup = -1;
    private bool _layoutEquipmentReady;
    private bool _layoutEquipmentWaiting;
    private string _layoutCharacter = "";
    private string _layoutChallenge = "";
    private string _layoutItem = "";
    private string _layoutResultSequence = "";
    private int _layoutScoreboardPage = -1;
    private int _layoutScoreboardPages = -1;
    private bool _layoutScoreboardBusy;
    private string[] _layoutChoiceKeys = [];
    private string[] _layoutEquipment = [];
    private bool _focusMode;
    public string SelectedItem => _itemSelection >= 0 && Equipment.Count > 0 ? Equipment[_itemSelection].Key : "";
    public void CancelPointer() => _gui?.CancelPointer();

    public void MoveFocus(int direction)
    {
        if (Phase == 5) { MoveMapMission(direction); return; }
        if (Phase == 8) { MoveEquipmentSelection(direction); return; }
        if (Phase == 10 && ScoreboardBusy) { return; }
        EnsureLayout(); _focusMode = true; _gui?.MoveFocus(direction);
    }

    public string? Pointer(Vector2 point, bool down)
    {
        if (!CapturesInput) { return null; }
        if (Phase == 5 && !MapVideoReady) { return null; }
        if (Phase == 12) { return null; }
        if (Phase == 8 && !EquipmentInputReady && !EquipmentWaiting) { return null; }
        if (Phase is 9 or 12 && !_worldReady) { return null; }
        if (Phase == 10 && ScoreboardBusy) { return null; }
        EnsureLayout();
        return _gui?.Pointer(point, down) is { } action ? Resolve(action) : null;
    }

    private string? Resolve(GuiAction action)
    {
        _focusMode = false;
        if (Phase == 8 && EquipmentAction(action.Id, out var equipmentCommand)) { return equipmentCommand; }
        if (action.Id.StartsWith("location:", StringComparison.Ordinal))
        {
            SelectMapLocation(action.Id[9..]);
            return null;
        }
        if (action.Id.StartsWith("challenge:", StringComparison.Ordinal))
        {
            if (!SelectMapChallenge(action.Id[10..])) { return null; }
            return CanAdvance ? "challenge " + SelectedChallenge : null;
        }
        if (action.Id.StartsWith("item:", StringComparison.Ordinal))
        {
            var index = Equipment.ToList().FindIndex(c => c.Key.Equals(action.Id[5..], StringComparison.OrdinalIgnoreCase));
            if (index >= 0) { _itemSelection = index; }
            return null;
        }
        return action.Id switch
        {
            "buy" => ItemCommand(true), "sell" => ItemCommand(false),
            "previous" => CharacterCommand(-1), "next" => CharacterCommand(1),
            "continue" => Phase == 8 ? ReadyCommand() : ConfirmCommand(), "replay" => ReplayCommand(), _ => null,
        };
    }

    private string CurrentLocation => Choices.Count > 0 ? Choices[_selection].GetValue("LOCATION") ?? "" : "";
    private IReadOnlyList<RegistryNode> LocationChoices => [.. Choices.Where(c => (c.GetValue("LOCATION") ?? "").Equals(CurrentLocation, StringComparison.OrdinalIgnoreCase))];

    private void EnsureLayout()
    {
        // ReviewV3 №190: пустое окно сбрасывает признак — возврат того же окна пересобирает раскладку.
        if (_window is null) { _gui = null; _focusMode = false; _layoutHasWindow = false; return; }
        if (LayoutSignatureMatches()) { return; }
        StoreLayoutSignature();
        var root = _window.Clone();
        if (Phase == 5)
        {
            var choices = LocationChoices; var panel = LocationMenuBounds();
            for (var i = 0; i < choices.Count; i++)
            { root.Add(Button("challenge:" + choices[i].Key, new Vector4(panel.X + 10, panel.Y + 10 + i * 20, 281, 20), "§LCHALLENGE_" + choices[i].Key.ToUpperInvariant(), true)); }
            foreach (var (name, bounds) in MapLocations())
            {
                var button = Button("location:" + name, bounds, "", true);
                button.SetValue("STYLE", "HIDDENFOCUS"); button.SetValue("NO_PAINT_BACKGROUND", "1");
                root.Add(button);
            }
        }
        else if (Phase == 8) { BuildEquipmentLayout(root); }
        else if (Phase == 10)
        {
            // Remake, coop (decisions.md 50): the pages before the statistics have one «Продолжить»;
            // the statistics page, the last one, has the buttons of the original's last page.
            var beforeStats = !ScoreboardFinalPage;
            if (!beforeStats)
            {
                var replay = Button("replay", new Vector4(15, 417, 180, 44), "§LMENU_SCOREREPLAY", CanAdvance && !ScoreboardBusy);
                replay.SetValue("STYLE", "HIDDENFOCUS"); replay.SetValue("NO_PAINT_BACKGROUND", "1");
                root.Add(replay);
            }
            var next = _scoreboardPage + 1 < ScoreboardPages.Count;
            var label = beforeStats ? "§LMENU_CONTINUE" : next ? "§LMENU_NEXTPAGE" : "§LMENU_ENDMISSION";
            var button = Button("continue", new Vector4(422, 417, 210, 44), label, (CanAdvance || next) && !ScoreboardBusy);
            button.SetValue("STYLE", "HIDDENFOCUS"); button.SetValue("NO_PAINT_BACKGROUND", "1");
            root.Add(button);
        }
        else if (Phase == 9 && _worldReady)
        {
            var button = Button("continue", BriefingButton, "", CanAdvance);
            button.SetValue("STYLE", "HIDDENFOCUS"); button.SetValue("NO_PAINT_BACKGROUND", "1");
            root.Add(button);
        }
        else if (Phase == 6)
        { root.Add(Button("continue", new Vector4(236, 360, 168, 30), "§LMENU_CONTINUE", true)); }
        var focus = _gui?.Focus ?? "";
        _gui = new GuiWindow(root);
        if (!_focusMode || !_gui.SetFocus(focus)) { _gui.SetFocus(Phase == 5 ? MapFocus : "item:" + SelectedItem); }
    }

    private static RegistryNode Button(string id, Vector4 rectangle, string label, bool enabled)
    {
        var node = new RegistryNode("WINDOW", "");
        node.SetValue("CLASSNAME", "P3Button"); node.SetValue("ID", id); node.SetValue("TEXT", label);
        node.SetValue("RGN", string.Create(CultureInfo.InvariantCulture, $"{rectangle.X},{rectangle.Y},{rectangle.Z},{rectangle.W}"));
        if (!enabled) { node.SetValue("STATUS", "INACTIVE"); node.SetValue("TEXTCOLOR_BG", "0xff888888"); }
        return node;
    }

    /// <summary>Книга паузы из подтверждённого прогресса клиента; серверные объекты не нужны.</summary>
    public void RenderInGameBriefing(IOverlaySink sink)
    {
        if (_progress is not null && definition.Campaign(_progress.Name) is { } campaign)
        { RenderBriefing(sink, campaign); }
    }

    private bool LightBriefing => definition.Campaign(_progress?.Name ?? "")?.GetValue("BRIEFINGTEXTURE")?.Contains("BriefingD", StringComparison.OrdinalIgnoreCase) != true;
    private Vector4 BriefingButton => new(266, LightBriefing ? 400 : 406, 108, 28);

    private void RenderBriefing(IOverlaySink sink, RegistryNode campaign, float? loadingTime = null)
    {
        var light = campaign.GetValue("BRIEFINGTEXTURE")?.Contains("BriefingD", StringComparison.OrdinalIgnoreCase) != true;
        if (campaign.GetValue("BRIEFINGTEXTURE") is { } texture)
        {
            // Книга 512 px: продолжение крайних столбцов занимает по 64 px с каждой стороны.
            // Половинный цвет, как у остальных фонов GUI: кадр проходит overbright ×2, белый тинт засвечивал книгу.
            sink.Image(texture, new Vector4(0, 0, 64, 480), 0xFF7F7F7F, new Vector4(0, 0, 1, 480));
            sink.Image(texture, new Vector4(64, 0, 512, 480), 0xFF7F7F7F, new Vector4(0, 0, 512, 480));
            sink.Image(texture, new Vector4(576, 0, 64, 480), 0xFF7F7F7F, new Vector4(511, 0, 1, 480));
            if (loadingTime is { } now)
            {
                // GW100EB310: отдельные фрагменты книги, цикл левый/верхний/правый с шагом 0.333 с.
                var step = (int)(Math.Max(0, now) / 0.3330000042915344 % 3);
                var at = light ? step switch { 0 => new Vector2(99, 326), 1 => new Vector2(190, 244), _ => new Vector2(282, 327) }
                    : step switch { 0 => new Vector2(100, 334), 1 => new Vector2(192, 250), _ => new Vector2(283, 333) };
                sink.AdditiveImage(texture + "_GRAYS" + (step + 1).ToString(CultureInfo.InvariantCulture),
                    new Vector4(64 + at.X, at.Y, 128, 128), 0x80FF370F, new Vector4(0, 0, 128, 128));
            }
        }
        // GW:100EB310: области текста отличаются у двух книг кампании.
        var left = light ? new Vector4(83, 99, 192, 246) : new Vector4(68, 114, 217, 271);
        var right = light ? new Vector4(384, 99, 167, 246) : new Vector4(369, 114, 192, 271);
        var id = (_progress?.LastChallenge ?? "").ToUpperInvariant();
        try
        {
            sink.Clip(left);
            sink.Text("Clairvaux", text.Format("§LBRIEFING_" + id).Replace('|', '\n'), new Vector2(left.X, left.Y), 14, 0xFFE8D09B, left.Z, centered: false);
            sink.Clip(right);
            sink.Text("Clairvaux", text.Format("§LSTORY_" + id).Replace('|', '\n'), new Vector2(right.X, right.Y), 14, 0xFFE8D09B, right.Z, centered: false);
        }
        finally { sink.Clip(null); }
    }

    private bool LayoutSignatureMatches()
    {
        if (_layoutHasWindow != (_window is not null) || _layoutWindow != _windowName || _layoutPhase != Phase
            || _layoutCanAdvance != CanAdvance || _layoutWorldReady != _worldReady || _layoutMapVideoReady != MapVideoReady
            || _layoutEquipmentScreen != EquipmentScreen || _layoutEquipmentRow != _equipmentRow || _layoutAmmoGroup != _ammoGroup
            || _layoutEquipmentReady != EquipmentReady || _layoutEquipmentWaiting != EquipmentWaiting || _layoutCharacter != Character || _layoutChallenge != SelectedChallenge
            || _layoutItem != SelectedItem || _layoutResultSequence != _resultSequence || _layoutScoreboardPage != _scoreboardPage
            || _layoutScoreboardPages != ScoreboardPages.Count || _layoutScoreboardBusy != ScoreboardBusy) { return false; }
        if (_layoutChoiceKeys.Length != Choices.Count) { return false; }
        for (var i = 0; i < Choices.Count; i++) { if (_layoutChoiceKeys[i] != Choices[i].Key) { return false; } }
        if (_layoutEquipment.Length != Equipment.Count * 3) { return false; }
        for (var i = 0; i < Equipment.Count; i++)
        {
            var item = Equipment[i];
            var o = i * 3;
            if (_layoutEquipment[o] != item.Key || _layoutEquipment[o + 1] != (item.GetValue("OWNED") ?? "")
                || _layoutEquipment[o + 2] != (item.GetValue("AVAILABLE") ?? "")) { return false; }
        }
        return true;
    }

    private void StoreLayoutSignature()
    {
        _layoutHasWindow = _window is not null;
        _layoutWindow = _windowName;
        _layoutPhase = Phase;
        _layoutCanAdvance = CanAdvance;
        _layoutWorldReady = _worldReady;
        _layoutMapVideoReady = MapVideoReady;
        _layoutEquipmentScreen = EquipmentScreen;
        _layoutEquipmentRow = _equipmentRow;
        _layoutAmmoGroup = _ammoGroup;
        _layoutEquipmentReady = EquipmentReady;
        _layoutEquipmentWaiting = EquipmentWaiting;
        _layoutCharacter = Character;
        _layoutChallenge = SelectedChallenge;
        _layoutItem = SelectedItem;
        _layoutResultSequence = _resultSequence;
        _layoutScoreboardPage = _scoreboardPage;
        _layoutScoreboardPages = ScoreboardPages.Count;
        _layoutScoreboardBusy = ScoreboardBusy;
        _layoutChoiceKeys = new string[Choices.Count];
        for (var i = 0; i < Choices.Count; i++) { _layoutChoiceKeys[i] = Choices[i].Key; }
        _layoutEquipment = new string[Equipment.Count * 3];
        for (var i = 0; i < Equipment.Count; i++)
        {
            var item = Equipment[i];
            _layoutEquipment[i * 3] = item.Key;
            _layoutEquipment[i * 3 + 1] = item.GetValue("OWNED") ?? "";
            _layoutEquipment[i * 3 + 2] = item.GetValue("AVAILABLE") ?? "";
        }
    }
}
