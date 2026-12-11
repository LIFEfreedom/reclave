using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Game.Characters;
using Reclave.Protocol;

namespace Reclave.Game.Client;

/// <summary>HUD GC:1015E040 в координатах 640 × 480; только подтверждённые данные владельца.</summary>
public static class HudPresentation
{
    private sealed record DamageNumber(int World, int Tick, int Amount, Vector3 Position, bool Player)
    {
        // Made once with the number: the frame draws it every time (ReviewV4 #242).
        public string Text { get; } = Amount.ToString(CultureInfo.InvariantCulture);
    }

    private sealed class DamageList { public List<DamageNumber> Items { get; } = []; }

    /// <summary>
    /// ReviewV4 #242: the strings the HUD draws every frame, made once per value - icon names cut
    /// from their resource names, the coin counter, the target labels translated. The
    /// HUD used to build each of them anew every frame. Bounded: a table past its limit starts over.
    /// </summary>
    internal sealed class HudText
    {
        private const int Limit = 1024;
        private readonly Dictionary<string, string> _rests = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _labels = new(StringComparer.Ordinal);
        private (int Coins, int Limit, string Text)? _coins;

        public string Rest(string name) => Get(_rests, name, static full => ResourceNames.Rest(full));

        public string Label(TextLocalization text, string label)
        {
            if (_labels.TryGetValue(label, out var formatted)) { return formatted; }
            if (_labels.Count >= Limit) { _labels.Clear(); }
            return _labels[label] = text.Format(label);
        }

        public string Coins(int coins, int limit)
        {
            if (_coins is { } last && last.Coins == coins && last.Limit == limit) { return last.Text; }
            var text = limit > 0 ? coins.ToString(CultureInfo.InvariantCulture) + "/" + limit.ToString(CultureInfo.InvariantCulture)
                : coins.ToString(CultureInfo.InvariantCulture);
            _coins = (coins, limit, text);
            return text;
        }

        private static string Get<TKey>(Dictionary<TKey, string> table, TKey key, Func<TKey, string> make)
            where TKey : notnull
        {
            if (table.TryGetValue(key, out var value)) { return value; }
            if (table.Count >= Limit) { table.Clear(); }
            return table[key] = make(key);
        }
    }

    internal static HudText Text(ClientWorld world) => world.Service(static _ => new HudText());

    [WireFormat]
    public static void DamageEvent(ClientWorld world, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 21) { return; }
        var reader = new NetReader(bytes);
        var item = new DamageNumber(world.WorldNumber, reader.ReadInt32(), reader.ReadInt32(), reader.ReadVector3(), reader.ReadByte() != 0);
        var items = world.Service(static _ => new DamageList()).Items;
        if (items.Count == 64) { items.RemoveAt(0); }
        items.Add(item);
    }

    public static void Render(ClientWorld world, IOverlaySink sink, bool subtitlesOff = false, bool damageIndication = true)
    {
        RenderDamage(world, sink, damageIndication);
        MatchPresentation.Render(world, sink);
        if (world[world.PlayerObject] is not { Class: CharacterClient } player) { return; }
        var state = MemoryMarshal.Read<CharacterState>(player.State);
        if ((state.Options & CharacterOptions.NoHud) != 0) { return; }
        var text = world.Service(static w => w.Files is { } files ? TextLocalization.Load(files) : new TextLocalization([]));
        var scale = sink.HudScale;
        var time = world.SurfaceTime;
        // Внутриигровой ролик (фаза кампании 6 или кинематографичная камера): никакого HUD поверх сцены.
        if ((player.Core.Flags & (ObjectFlags)0x6080000) != 0 || CutscenePresentation.Cinematic(world)
            || world.Registry.GetInt(ClientRegistry.Main, "CAMPAIGNPHASE") == 6) { return; }
        Target(world, sink, state.AimTarget, world.Registry.Get(ClientRegistry.Main, "HUD_TARGET_NAME") ?? "", scale, false);
        if (state.FocusTarget > 0 && state.FocusTarget != state.AimTarget && world[state.FocusTarget]?.Generation == state.FocusGeneration)
        { Target(world, sink, state.FocusTarget, world.Registry.Get(ClientRegistry.Main, "HUD_FOCUS_NAME") ?? "", scale, true); }
        if (state.Zoom > 1 && (state.AimHitCode & 0x80) != 0) { Number(sink, state.AimHitCode & 0x7F, 320, 305, scale); }

        var health = Math.Clamp(state.Health / (float)Math.Max(1, (int)state.MaxHealth), 0, 1);
        var healthColor = (state.Options & CharacterOptions.GiveAll) != 0 ? 0xFF40FFFFu : 0xFFFFFFFF;
        sink.Surface("GUI_HUDBAR03_01", new Vector4(16, 8, 256 * scale, 128 * scale), 0xFFFFFFFF, time);
        var healthSize = sink.SurfaceSize("GUI_HUDHEALTH3_01") * scale;
        // GC:1015E040: здоровая полоса использует время 0; ниже 30% материал пульсирует.
        sink.Surface("GUI_HUDHEALTH3_01", new Vector4(16 + 61 * scale, 8 + 50 * scale, healthSize.X, healthSize.Y), healthColor,
            health < 0.3f ? time : 0, health);
        var weaponAt = new Vector2(16 + 81 * scale, 8 + 68 * scale);
        if (HudData.Surface(state.HudSurface) > 0)
        {
            if (state.HudAmmoOverlay > 0)
            {
                // GC1015E040: подложка и кадр веера, от пустого (0.9999) до полного (0).
                Icon(world, sink, HudData.Item(HudData.Surface(state.HudSurface), -1), weaponAt, scale, 0);
                var frame = Math.Clamp(1 - HudData.Quantity(state.HudSurface) / 9f, 0, 0.9999f);
                Icon(world, sink, HudData.Item(state.HudAmmoOverlay, -1), weaponAt, scale, frame);
            }
            else { Icon(world, sink, state.HudSurface, weaponAt, scale, time); }
        }
        else if (state.HudMode == 0)
        {
            var manaSize = sink.SurfaceSize("GUI_HUDMANA01") * scale;
            sink.Surface("GUI_HUDMANA01", new Vector4(weaponAt, manaSize.X, manaSize.Y), 0xFFFFFFFF, time,
                ManaFill(manaSize.X, scale, state.Mana / (float)Math.Max(1, (int)state.MaxMana)));
            if (state.HudFlash > 0 && world.ServerTick - state.HudFlash < 20)
            { sink.Surface("GUI_HUDMANAFLASH01", new Vector4(weaponAt, manaSize.X, manaSize.Y), 0xFFFFFFFF, time, ManaFill(manaSize.X, scale, 1)); }
        }
        // Mode 1 (GC:1015B4E0, melee combo bar) is never set by the original server: no branch for it.

        // Центр подложки оружия совмещаем с правой круглой ячейкой.
        Icon(world, sink, state.HudHand0, new Vector2(16 + 155 * scale, 8 - 52 * scale), scale, time,
            quantityAt: new Vector2(16 + 90 * scale, 8 + 20 * scale), backdropOffset: new Vector2(-2, -30) * scale);
        Icon(world, sink, state.HudHand1, new Vector2(16 - 34 * scale, 8 - 51 * scale), scale, time,
            quantityAt: new Vector2(16 + 60 * scale, 8 + 24 * scale));
        Span<uint> slots = [state.HudSlot0, state.HudSlot1, state.HudSlot2, state.HudSlot3];
        var rows = 0;
        for (var slot = 0; slot < slots.Length; slot++)
        {
            if (HudData.Surface(slots[slot]) == 0) { continue; }
            Icon(world, sink, slots[slot], new Vector2(640 - 160 * scale, 80 * rows * scale - 20), scale, time,
                quantityAt: new Vector2(640 - 97 * scale, (80 * rows + 120) * scale - 20));
            rows++;
        }
        var limit = CutscenePresentation.State(world).CoinLimit;
        if (state.HudCoins != 0 || limit > 0)
        {
            var coinAt = new Vector2(640 - 150 * scale, 15 * scale);
            sink.Model(@"world\stuff\coin", new Vector4(coinAt, 45 * scale, 45 * scale), time);
            var coins = Text(world).Coins(state.HudCoins, limit);
            sink.Text("Clairvaux", coins, coinAt + new Vector2(45 * scale, 8.5f * scale), 18 * scale, 0xFFFFFFFF,
                100 * scale, centered: false);
        }
        var pickupAge = (world.ServerTick + world.Fraction - state.PickupTick) * 0.05f;
        if (state.PickupIcon > 0 && pickupAge is >= 0 and < 4)
        { Icon(world, sink, HudData.Item(state.PickupIcon, -1), new Vector2(640 - 160 * scale, 80 * rows * scale - 30), scale, time, (uint)((1 - pickupAge / 4) * 255) << 24 | 0xFFFFFF); }
        if (state.FleeTick > 0)
        {
            var remaining = 6 - (state.Clock - state.FleeTick) * 0.05f;
            if (remaining > 0) { sink.Text("Clairvaux", text.Format("§LGAME_CAMP_FLEEZONE", MathF.Ceiling(remaining).ToString(CultureInfo.InvariantCulture)), new Vector2(320, 170), 20, 0xFFFFFFFF); }
        }
        // Remake, coop: the server's line (a player has left) over the game, for its few seconds.
        if (CampaignWindow.NoticeText(world.Registry, text) is { Length: > 0 } notice)
        { sink.Text("Clairvaux", notice, new Vector2(320, 130), 18, 0xFFFFD27F); }
    }

    private static void Icon(ClientWorld world, IOverlaySink sink, uint item, Vector2 at, float scale, float time, uint color = 0xFFFFFFFF, Vector2? quantityAt = null, Vector2 backdropOffset = default)
    {
        var surface = HudData.Surface(item);
        if (surface == 0) { return; }
        var name = Text(world).Rest(world.Resources.NameOf(surface));
        var size = sink.SurfaceSize(name) * scale;
        var rectangle = new Vector4(at.X, at.Y, size.X, size.Y);
        if ((item & HudData.Backdrop) != 0) { sink.Surface("GUI_ICON_BACKDROP2", rectangle + new Vector4(backdropOffset, 0, 0), color, time); }
        if ((item & HudData.Highlight) != 0) { color = color & 0xFF000000 | 0xFFFF80; }
        sink.Surface(name, rectangle, color, time);
        if (HudData.Quantity(item) >= 0)
        { var numberAt = quantityAt ?? new Vector2(at.X + size.X / 2, at.Y + size.Y - 16 * scale); Number(sink, HudData.Quantity(item), numberAt.X, numberAt.Y, scale, color); }
    }

    private static void Number(IOverlaySink sink, int number, float x, float y, float scale, uint color = 0xFFFFFFFF) =>
        sink.Text("Numbers", number.ToString(CultureInfo.InvariantCulture), new Vector2(x, y), 18 * scale, color, 100 * scale);

    /// <summary>
    /// Заполнение полосы маны (GC:1015E040): текстура GUI_HUDMANA01 (128×16) идёт в натуральную величину,
    /// а режет её прямоугольник 115×9 × мана — ровно непрозрачная полоса текстуры. Заполнение по всем
    /// 128 пикселям тратило первые 10% маны на прозрачный хвост: у полной полосы щит посоха не убавлял
    /// её на экране первые секунды.
    /// </summary>
    public static float ManaFill(float width, float scale, float mana) =>
        width <= 0 ? 0 : Math.Clamp(Math.Clamp(mana, 0, 1) * 115 * scale / width, 0, 1);

    private const string EnemyHealth = "GUI_HUDENEMYHEALTH01_01";

    /// <summary>
    /// Полоса здоровья цели: в текстуре GUI_HUDENEMYHEALTH01_01 (128×32) она — левый верхний угол 116×6,
    /// прорезь рамки GUI_HUDENEMYBAR01_01 — тоже 116×6 в (35, 30). Текстура идёт в натуральную величину,
    /// заполнение режет её ширину, и полное здоровье — 116 из 128. Растянутая в 116×8 вся текстура
    /// давала тонкую линию на 90% прорези и у целого противника.
    /// </summary>
    public static (Vector4 Rectangle, float Fill) EnemyHealthBar(Vector2 frame, float scale, float health) =>
        (new Vector4(frame.X + 35 * scale, frame.Y + 30 * scale, 128 * scale, 32 * scale), Math.Clamp(health, 0, 1) * 116 / 128);

    private static void Target(ClientWorld world, IOverlaySink sink, int index, string label, float scale, bool secondary)
    {
        if (world[index] is not { Class: CharacterClient } target || index == world.PlayerObject) { return; }
        var state = MemoryMarshal.Read<CharacterState>(target.State);
        // Полоса ХП противника вдвое крупнее остального HUD: своя шкала вместо общей HudScale.
        var enemyScale = scale * 2;
        var at = new Vector2(secondary ? 16 : 640 - 200 * enemyScale, 480 - 65 * enemyScale);
        var size = sink.SurfaceSize("GUI_HUDENEMYBAR01_01") * enemyScale;
        sink.Surface("GUI_HUDENEMYBAR01_01", new Vector4(at, size.X, size.Y), 0xFFFFFFFF, world.SurfaceTime);
        var (bar, fill) = EnemyHealthBar(at, enemyScale, state.Health / (float)Math.Max(1, (int)state.MaxHealth));
        sink.Surface(EnemyHealth, bar, 0xFFFFFFFF, world.SurfaceTime, fill);
        var text = world.Service(static w => w.Files is { } files ? TextLocalization.Load(files) : new TextLocalization([]));
        if (label.Length > 0) { sink.Text("Clairvaux", Text(world).Label(text, label), at + new Vector2(128 * enemyScale, 5 * enemyScale), 20 * enemyScale, 0xFFFFFFFF, 160 * enemyScale); }
    }

    private static void RenderDamage(ClientWorld world, IOverlaySink sink, bool enabled)
    {
        var items = world.Service(static _ => new DamageList()).Items;
        // In place, in order: a RemoveAll predicate closing over the world was an allocation a frame (ReviewV4 #242).
        var kept = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].World != world.WorldNumber || world.ServerTick - items[i].Tick >= 60) { continue; }
            items[kept++] = items[i];
        }
        items.RemoveRange(kept, items.Count - kept);
        if (!enabled || !world.TryGetCamera(out var camera)) { return; }
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            // CXR_Model_Number (GC:10062260): время в секундах, подъём 3*t*t, альфа (3-t)*85.
            var age = (world.ServerTick + world.Fraction - item.Tick) * 0.05f;
            if (age < 0) { continue; }
            var delta = item.Position - camera.Matrix.Translation + Vector3.UnitZ * (age * age * 3);
            var forward = new Vector3(camera.Matrix.M11, camera.Matrix.M12, camera.Matrix.M13);
            var depth = Vector3.Dot(delta, forward);
            if (depth <= 1) { continue; }
            var left = new Vector3(camera.Matrix.M21, camera.Matrix.M22, camera.Matrix.M23);
            var up = new Vector3(camera.Matrix.M31, camera.Matrix.M32, camera.Matrix.M33);
            // ReviewV3 №193: фокус — из общей проекции сцены (SceneProjection), не дубль формулы.
            var focal = SceneProjection.FocalLength(camera.FieldOfView);
            var x = 320 - Vector3.Dot(delta, left) * focal / SceneProjection.HeightOverWidth / sink.AspectRatio / depth;
            var y = 240 - Vector3.Dot(delta, up) * focal / depth;
            if (x < 0 || x > 640 || y < 0 || y > 480) { continue; }
            var alpha = (uint)Math.Clamp((3 - age) * 85, 0, 255);
            var color = item.Player ? 0xC06060u : 0x808080u;
            sink.Text("Clairvaux", item.Text, new Vector2(x, y),
                12 * focal / depth, alpha << 24 | color, 600, true, false);
        }
    }
}
