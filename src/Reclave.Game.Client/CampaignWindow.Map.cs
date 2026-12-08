using System.Globalization;
using System.Numerics;
using Reclave.Engine.Client;

namespace Reclave.Game.Client;

public sealed partial class CampaignWindow
{
    private Dictionary<string, CampaignBonus> _bonuses = [];
    private int _mapVideoVersion;
    private int _mapWorldNumber;
    private double _mapClock, _mapSkipStarted = -1;
    public bool MapVideoSeekEnd { get; private set; }
    public MenuVideo? MapVideo => Phase == 5 ? new MenuVideo("*VIDEO_Gui_Map_01", _mapVideoVersion, Sound: !MapVideoSeekEnd) : null;
    public bool MapVideoReady { get; private set; }
    public float MapVideoVolume(double now) => MapVideoSeekEnd ? 0 : _mapSkipStarted < 0 ? 1
        : (float)(1 - Math.Clamp((now - _mapSkipStarted) * 2.5, 0, 1));

    private void SkipMapIntro()
    {
        if (_mapSkipStarted < 0) { _mapSkipStarted = _mapClock; CancelPointer(); }
    }

    private void UpdateMapIntro(double now)
    {
        _mapClock = now;
        if (Phase == 5 && !MapVideoReady && !MapVideoSeekEnd && _mapSkipStarted >= 0 && now - _mapSkipStarted > 0.4)
        { MapVideoSeekEnd = true; _mapVideoVersion++; }
    }

    public void CompleteMapVideo(MenuVideo video)
    {
        if (MapVideo == video && (_mapSkipStarted < 0 || MapVideoSeekEnd))
        { MapVideoReady = true; _mapSkipStarted = -1; }
    }

    private string MapFocus => "challenge:" + SelectedChallenge;

    public bool SelectMapChallenge(string id)
    {
        if (!CapturesInput || Phase != 5) { return false; }
        var index = Choices.ToList().FindIndex(c => c.Key.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (index < 0) { return false; }
        _selection = index; _focusMode = false;
        EnsureLayout(); _gui?.SetFocus(MapFocus);
        return true;
    }

    private void MoveMapLocation(int direction)
    {
        if (!MapVideoReady || Choices.Count == 0) { return; }
        var names = Choices.Select(c => c.GetValue("LOCATION") ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var index = names.FindIndex(n => n.Equals(CurrentLocation, StringComparison.OrdinalIgnoreCase));
        SelectMapLocation(names[(index + direction % names.Count + names.Count) % names.Count]);
    }

    private void MoveMapMission(int direction)
    {
        if (!MapVideoReady || Choices.Count == 0) { return; }
        var choices = LocationChoices;
        if (choices.Count == 1) { MoveMapLocation(direction); return; }
        var index = choices.ToList().FindIndex(c => c.Key.Equals(SelectedChallenge, StringComparison.OrdinalIgnoreCase));
        SelectMapChallenge(choices[(index + direction % choices.Count + choices.Count) % choices.Count].Key);
    }

    private void SelectMapLocation(string name)
    {
        if (CurrentLocation.Equals(name, StringComparison.OrdinalIgnoreCase)) { _gui?.SetFocus(MapFocus); return; }
        if (Choices.FirstOrDefault(c => (c.GetValue("LOCATION") ?? "").Equals(name, StringComparison.OrdinalIgnoreCase)) is { } first)
        { SelectMapChallenge(first.Key); }
    }

    public void Hover(Vector2 point)
    {
        if (Phase == 8) { HoverEquipment(point); return; }
        if (Phase != 5 || !MapVideoReady) { return; }
        EnsureLayout(); _gui?.Hover(point, keepFocus: true);
        if (_gui?.Focus is { } focus && focus.StartsWith("location:", StringComparison.Ordinal))
        {
            var name = focus[9..];
            SelectMapLocation(name);
        }
        else if (_gui?.Focus is { } mission && mission.StartsWith("challenge:", StringComparison.Ordinal))
        { SelectMapChallenge(mission[10..]); }
    }

    private IEnumerable<(string Name, Vector4 Bounds)> MapLocations()
    {
        foreach (var name in Choices.Select(c => c.GetValue("LOCATION") ?? "").Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (definition.Location(name)?.GetValue("POSITION") is not { } position) { continue; }
            var words = position.Split(',', StringSplitOptions.TrimEntries);
            if (words.Length != 2 || !float.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !float.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
                || !float.IsFinite(x) || !float.IsFinite(y)) { continue; }
            yield return (name, new Vector4(x - 15, y - 15, 32, 32));
        }
    }

    private Vector4 LocationMenuBounds()
    {
        var marker = MapLocations().FirstOrDefault(l => l.Name.Equals(CurrentLocation, StringComparison.OrdinalIgnoreCase)).Bounds;
        var x = marker.X + 15; var y = marker.Y + 15;
        return new Vector4(x + 301 >= 638 ? x - 301 : x, y, 301, 20 * (LocationChoices.Count + 1));
    }

    private void RenderMap(IOverlaySink sink, float time)
    {
        // GW100622C0: фон вместе с круглой рамкой и плашкой — последний кадр Bink, UV 512×480.
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
        sink.Image(MapVideo!.Value.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7F, new Vector4(0, 0, 512, 480));
        if (_mapSkipStarted >= 0)
        { sink.Rectangle(new Vector4(0, 0, 640, 480), (uint)((1 - MapVideoVolume(_mapClock)) * 255) << 24); }
        if (!MapVideoReady) { return; }
        foreach (var (name, bounds) in MapLocations())
        {
            // Иконка занимает только левую верхнюю четверть исходной текстуры 64×64.
            sink.Image("GUI_GenericLocation3_1", bounds, 0xFF7F7F7F, new Vector4(0, 0, 32, 32));
            if (name.Equals(CurrentLocation, StringComparison.OrdinalIgnoreCase))
            { sink.AdditiveImage("GUI_GenericLocation3_3", bounds, 0xFF7F7F7F, new Vector4(0, 0, 32, 32)); }
            // Ремейк (decisions.md 59): ненайденный предмет доп. миссии — малая метка у маркера локации.
            if (Choices.Any(c => Bonus(c.Key) == CampaignBonus.Hidden
                && (c.GetValue("LOCATION") ?? "").Equals(name, StringComparison.OrdinalIgnoreCase)))
            { RenderBonusMark(sink, new Vector4(bounds.X + 21, bounds.Y - 3, 14, 14), CampaignBonus.Hidden, time); }
        }
        // GW100622C0: исходная карточка локации занимает (30,301)–(157,428).
        if (definition.Location(CurrentLocation)?.GetValue("ICONSURFACE") is { } icon)
        { sink.Surface(icon, new Vector4(30, 301, 127, 127), 0xFF7F7F7F, time); }
        sink.Text("Clairvaux", text.Format("§LLOCATION_" + CurrentLocation.ToUpperInvariant()),
            new Vector2(320, 421), 26, 0xFFBFB7A6, 640, centered: true, outline: false);
        if (LocationChoices.Count > 0)
        {
            var panel = LocationMenuBounds();
            sink.Rectangle(panel, 0xF0181818);
            sink.Rectangle(new Vector4(panel.X, panel.Y, panel.Z, 1), 0xFF706859);
            sink.Rectangle(new Vector4(panel.X, panel.Y + panel.W - 1, panel.Z, 1), 0xFF706859);
        }
    }

    /// <summary>Доп. миссия миссии на карте; <see cref="CampaignBonus.None"/> у непройденной и у миссии без неё.</summary>
    public CampaignBonus Bonus(string challenge) => _bonuses.GetValueOrDefault(challenge);

    /// <summary>
    /// Ремейк (decisions.md 59): у строки пройденной миссии с доп. миссией — малая метка локации справа:
    /// пульсирует, пока предмет не найден, и тусклая, когда доп. миссия уже открыта.
    /// </summary>
    private void RenderMapBonuses(IOverlaySink sink, float time)
    {
        var choices = LocationChoices;
        if (choices.Count == 0) { return; }
        var panel = LocationMenuBounds();
        for (var i = 0; i < choices.Count; i++)
        {
            var bonus = Bonus(choices[i].Key);
            if (bonus == CampaignBonus.None) { continue; }
            RenderBonusMark(sink, new Vector4(panel.X + panel.Z - 26, panel.Y + 13 + i * 20, 14, 14), bonus, time);
        }
    }

    private static void RenderBonusMark(IOverlaySink sink, Vector4 bounds, CampaignBonus bonus, float time)
    {
        var source = new Vector4(0, 0, 32, 32);
        if (bonus == CampaignBonus.Found) { sink.Image("GUI_GenericLocation3_1", bounds, 0xFF404040, source); return; }
        sink.Image("GUI_GenericLocation3_1", bounds, 0xFF7F7F7F, source);
        var glow = (uint)(0x7F * (0.5 + 0.5 * Math.Sin(time * 4)));
        sink.AdditiveImage("GUI_GenericLocation3_3", bounds, 0xFF000000 | glow << 16 | glow << 8 | glow, source);
    }
}
