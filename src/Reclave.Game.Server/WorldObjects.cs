using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>
/// <c>model</c> (GameClasses.dll 10027940): up to three models and two sounds; a BSP model among them
/// is solid (<see cref="ModelKeys"/>).
/// </summary>
public class ModelObject : ServerObject
{
    protected override bool OnEvalKey(string key, RegistryNode node) => ModelKeys.Evaluate(this, key, node) || base.OnEvalKey(key, node);

    // GC:10027C00: 0x1012 sets the render parameter COLORS3 (~P0 in m_Data[3]), as Ext_Model's does.
    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == GameMessages.ModelParameter)
        {
            Core.SetData(ExtModelWords.Colors + 3, ~message.Param0);
            return 1;
        }

        return base.OnMessage(message);
    }
}

/// <summary>GC10027010/100270B0: точка появления с TEAM=-1 по умолчанию.</summary>
public class PlayerStartObject : ServerObject
{
    protected override void OnCreate()
    {
        base.OnCreate();
        Core.Flags |= ObjectFlags.NoRefresh;
        Core.Data0 = -1;
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "TEAM") { Core.Data0 = KeyFlags.Number(node.Value); return true; }
        return base.OnEvalKey(key, node);
    }

    /// <summary>
    /// Eam4 «The Duel» (owner, 2026-11-29): the map's only start stands on the middle island, whose
    /// bridges are called only by standing on them at the far ledges — the island had no way out and
    /// both duellists appeared in one spot. Its start is replaced by one on each bridge at rest
    /// (x ±680, deck at z −8, facing the island): the bridge then carries its duellist to the island.
    /// </summary>
    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        if (GetType() != typeof(PlayerStartObject) || !World.WorldName.Equals("Eam4", StringComparison.OrdinalIgnoreCase)) { return; }
        var at = World.WorldMatrix(Index).Translation;
        if (Vector3.DistanceSquared(at, new Vector3(0, 0, 16)) > 1) { return; }
        foreach (var (x, yaw) in ((float, int)[])[(680, 180), (-680, 0)])
        {
            var keys = new RegistryNode("OBJECT", "");
            keys.SetValue("CLASSNAME", "Info_Player_Start");
            keys.SetValue("ORIGIN", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{x},0,8"));
            keys.SetValue("ANGLES", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"0,0,{yaw}"));
            World.Create(keys);
        }
        World.Destroy(Index);
    }
}

/// <summary>GC100270D0: точка камеры результатов отправляется клиентам даже при CLIENTFLAGS NOUPDATE.</summary>
public sealed class IntermissionObject : PlayerStartObject
{
    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        Core.Flags &= ~ObjectFlags.NoUpdate;
    }
}

/// <summary>GC10016500/10016560: ключи размещения и окончание чтения передаются объекту игры.</summary>
public sealed class GameSettingsObject : ServerObject
{
    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (World[ServerWorld.GameObjectIndex] is GameObject game) { return ServerWorld.EvalKey(game, node); }
        World.Log?.Invoke("(CWObject_Game_Settings::OnEvalKey) Не найден объект игры.");
        return false;
    }

    protected override void OnFinishEvalKeys()
    {
        if (World[ServerWorld.GameObjectIndex] is GameObject game) { game.FinishSettings(); }
        else { World.Log?.Invoke("(CWObject_Game_Settings::OnFinishEvalKeys) Не найден объект игры."); }
    }
}

/// <summary>
/// <c>worldspawn</c>, the level itself (GameClasses.dll 10030180, 10028D70, 10029E50): drawn with the
/// world in pass 1 and from everywhere (client flags 0x1002); BSPMODELINDEX names the world model,
/// which goes to slot 0 once all keys are read and becomes the object's MODEL primitive, WORLD +
/// PHYSMODEL + PHYSOBJECT: the level's walls are this object's (analysis/engine/physics.md). XR_MODE
/// goes to data word 0. RESOURCES, PLAYERS and AUTHOR are the level compiler's.
/// </summary>
public sealed class WorldSpawnObject : ServerObject
{
    private int _modelIndex = -1;

    public WorldSpawnObject()
    {
        Core.Flags |= ObjectFlags.FirstPass | ObjectFlags.LinkInfinite;
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "RESOURCES":
            case "PLAYERS":
            case "AUTHOR":
                return true;
            case "BSPMODELINDEX":
                _modelIndex = KeyFlags.Number(node.Value);
                return true;
            case "XR_MODE":
                Core.Data0 = KeyFlags.Number(node.Value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (_modelIndex < 0)
        {
            return;
        }

        Core.Model0 = (ushort)World.Resources.WorldModel(_modelIndex);
        var state = PhysicsState.Default;
        state.SetPrimitive(PrimitiveType.Model, Vector3.Zero, model: Core.Model0);
        state.Collision = CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject;
        if (!World.Physics.SetPhysics(Index, state))
        {
            World.Log?.Invoke("(CWObject_WorldSpawn::OnFinishEvalKeys) Unable to set world physics.");
        }
    }
}

/// <summary>
/// <c>worldsky</c>, the level's sky and depth fog (GameClasses.dll 1002E2C0, 1002BE10): pass 1 and
/// from everywhere; the fog keys go to the core as <see cref="WorldSkyData"/> lays them out, with
/// the original's defaults (no fog above water; under water 0…500 in 0xFF2C3236); SKY_NAME picks
/// the sky model <c>CMF:Sky:Skies\&lt;name&gt;.xrg</c>, Sky_Default without it.
/// </summary>
public sealed class WorldSkyObject : ServerObject
{
    public WorldSkyObject()
    {
        Core.Flags |= ObjectFlags.FirstPass | ObjectFlags.LinkInfinite;
        Core.Data0 = 0x10000;
        Core.Data1 = 100_000;
        Core.Data2 = 100_010;
        Core.Data4 = 0x10000;
        Core.Data6 = 500;
        Core.Data7 = unchecked((int)0xFF2C3236);
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "FOG_SEALEVEL":
                return true;
            case "FOG_DISABLE":
                Core.Anim0 |= WorldSkyData.DepthFog;
                return true;
            case "SKY_INDOOR":
                Core.Anim0 |= WorldSkyData.Indoor;
                return true;
            case "FOG_DEPTHNEAR":
                Core.Data1 = (int)ObjectPlacement.ParseFloat(value);
                return true;
            case "FOG_DEPTHFAR":
                Core.Data2 = (int)ObjectPlacement.ParseFloat(value);
                return true;
            case "FOG_DEPTHCOLOR":
                Core.Data3 = KeyFlags.Number(value);
                return true;
            case "FOG_DEPTHDENSITY":
                Core.Data0 = Density(value);
                return true;
            case "FOGWATER_DEPTHNEAR":
                Core.Data5 = (int)ObjectPlacement.ParseFloat(value);
                return true;
            case "FOGWATER_DEPTHFAR":
                Core.Data6 = (int)ObjectPlacement.ParseFloat(value);
                return true;
            case "FOGWATER_DEPTHCOLOR":
                Core.Data7 = KeyFlags.Number(value);
                return true;
            case "FOGWATER_DEPTHDENSITY":
                Core.Data4 = Density(value);
                return true;
            case "XR_FOGCULLOFFSET":
                Core.Anim2 = (short)KeyFlags.Number(value);
                return true;
            case "SKY_NAME":
                Core.Model0 = (ushort)SkyModel(value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (Core.Model0 == 0)
        {
            Core.Model0 = (ushort)SkyModel("Sky_Default");
        }
    }

    // Clamped to [0, 1] as (|d| − |d − 1| + 1) / 2, stored as 16.16.
    private static int Density(string value)
    {
        var density = ObjectPlacement.ParseFloat(value);
        return (int)((MathF.Abs(density) - MathF.Abs(density - 1) + 1) * 0.5f * 65536f);
    }

    private int SkyModel(string name) => World.Resources.GetOrAdd($@"CMF:Sky:Skies\{name}.xrg");
}

/// <summary>
/// <c>light</c> (GameClasses.dll 1002E4C0, 1002CDA0, 1002A2E0): a light of the level compiler. Its
/// light is already in the lightmaps, so the object destroys itself once its keys are read, unless
/// it has a flare (LIGHT_FLAGS bit 0x2, set by LIGHT_FLARE); a flare keeps it with its MODEL, FLARE
/// without one, and the core carries what the client sets the flare's animation state from every
/// frame (<see cref="LightFlare"/>): the colour, LIGHT_FLARE, FLARESIZE, FLARERANGE,
/// FLAREDEPTHOFFSET, the flags, the direction. The install turns flares off (XR_FLARES=0).
/// </summary>
public sealed class LightObject : ServerObject
{
    private const int FlareFlag = 0x2;

    // 1002E4C0: the colour 256 in every channel, the range 512; FLARESIZE 192 with FLARESIZE2 unset
    // (0xFFFF), FLARERANGE 1000, FLAREDEPTHOFFSET 8.
    private Vector3 _color = new(256);
    private float _range = 512;
    private int _id;
    private int _type;
    private int _lightFlags;

    public LightObject()
    {
        Core.Data4 = unchecked((int)0xFFFF00C0);
        Core.Data5 = 1000;
        Core.Data6 = 8;
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "LIGHT_ID":
                _id = KeyFlags.Number(value);
                Core.Anim0 = unchecked((short)_id);
                return true;
            case "LIGHT":
                _color = _color * Color(value) * (1 / 256f);
                return true;
            case "LIGHT_COLOR":
                _color *= Color(value, normalized: true);
                return true;
            case "LIGHT_RANGE":
                _range = ObjectPlacement.ParseFloat(value);
                Core.Anim1 = unchecked((short)(long)_range);
                return true;
            case "LIGHT_TYPE":
                _type = (ushort)KeyFlags.Number(value);
                return true;
            case "LIGHT_FLAGS":
                _lightFlags |= (ushort)KeyFlags.Number(value);
                return true;
            case "LIGHT_FLARE":
                Core.Data3 = KeyFlags.Number(value);
                _lightFlags |= Core.Data3 != 0 ? FlareFlag : 0;
                return true;
            case "LIGHT_FLAREDIRECTIONAL":
                _lightFlags |= KeyFlags.Number(value) != 0 ? 0x10 : 0;
                return true;
            case "LIGHT_FLAREABSOLUTE":
                _lightFlags |= KeyFlags.Number(value) != 0 ? 0x200 : 0;
                return true;
            case "LIGHT_FLARESIZE":
                Core.Data4 = (Core.Data4 & ~0xFFFF) | (ushort)KeyFlags.Number(value);
                return true;
            case "LIGHT_FLARESIZE2":
                Core.Data4 = (Core.Data4 & 0xFFFF) | (KeyFlags.Number(value) << 16);
                return true;
            case "LIGHT_FLARERANGE":
                Core.Data5 = KeyFlags.Number(value);
                return true;
            case "LIGHT_FLAREDEPTHOFFSET":
                Core.Data6 = KeyFlags.Number(value);
                return true;
            case "LIGHT_DIRECTION":
                Direct(ObjectPlacement.ParseVector(value));
                return true;
            case "LIGHT_DONTEVALTHISAGAIN":
            case "LIGHT_TRACELEN":
            case "LIGHT_POWER":
                return true;
            default:
                return ModelKeys.Evaluate(this, key, node) || base.OnEvalKey(key, node);
        }
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        if (_type != 0)
        {
            Core.Flags |= ObjectFlags.LinkInfinite;
        }

        // A quarter of the colour in bytes, alpha 255; the id, the type and the range.
        Core.Data0 = unchecked((int)(0xFF000000u | (Channel(_color.X) << 16) | (Channel(_color.Y) << 8) | Channel(_color.Z)));
        // The copy of FLARESIZE into an unset FLARESIZE2 never happens: the test is `sar 16` against
        // 0xFFFF, which a sign-extended half never equals; the client reads only the low half.
        Core.Data1 = unchecked((byte)_id | (_type << 8) | ((int)(long)_range << 16));

        Core.Flags |= (ObjectFlags)((uint)_lightFlags << 16);
        if ((_lightFlags & FlareFlag) == 0)
        {
            World.Destroy(Index);
            return;
        }

        if (Core.Model0 == 0)
        {
            Core.Model0 = (ushort)World.Resources.Model("FLARE");
        }
    }

    // 1002EF80: "0x…" is a colour's three bytes (over 255 for LIGHT_COLOR), otherwise up to three
    // numbers, one standing for all three.
    private static Vector3 Color(string value, bool normalized = false)
    {
        if (value.Contains("0x", StringComparison.Ordinal))
        {
            var color = (uint)KeyFlags.Number(value);
            var bytes = new Vector3((color >> 16) & 0xFF, (color >> 8) & 0xFF, color & 0xFF);
            return normalized ? bytes / 255 : bytes;
        }

        return value.Length == 0 ? Vector3.Zero : ObjectPlacement.ParseVector(value);
    }

    private static uint Channel(float value) => (uint)Math.Clamp((long)(value * 0.25f), 0, 255);

    // 1002CDA0 LIGHT_DIRECTION: X along the direction, the other axes from (1, 0, 0) or (0, 1, 0).
    private void Direct(Vector3 direction)
    {
        if (direction.LengthSquared() <= 0)
        {
            return;
        }

        var x = Vector3.Normalize(direction);
        var helper = x.X == 0 ? Vector3.UnitX : Vector3.UnitY;
        var z = -Vector3.Normalize(Vector3.Cross(helper, x));
        var y = Vector3.Cross(z, x);
        var place = World.WorldMatrix(Index).Translation;
        World.Physics.Place(Index, new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, place.X, place.Y, place.Z, 1));
    }
}

/// <summary>
/// A mark on the level's walls (CWObject_Wallmark, GameClasses.dll: creation 10062B10, keys 10062B30,
/// messages 10062D10): anim0 the surface's resource (WMSURFACE), anim1 the size (WMSIZE, 12 bits) with
/// bit 0x1000 — "project it" — and 0x2000 — SPAWNONCE. WAITSPAWN holds 0x1000 back until the level's
/// impulse (0x110). Each client projects the mark once it sees the bit (<see cref="WallmarkWords"/>).
/// </summary>
public sealed class WallmarkObject : ServerObject
{
    private bool _waitSpawn;

    public WallmarkObject() => Core.Anim1 = WallmarkWords.Project;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        var value = node.Value.Trim();
        switch (key)
        {
            case "WMSURFACE":
                Core.Anim0 = unchecked((short)World.Resources.GetOrAdd("SUR:" + value));
                return true;
            case "WMSIZE":
                Core.Anim1 = unchecked((short)((ushort)Core.Anim1 | (KeyFlags.Number(value) & WallmarkWords.SizeMask)));
                return true;
            case "WAITSPAWN":
                _waitSpawn = KeyFlags.Number(value) != 0;
                Core.Anim1 = unchecked((short)(Core.Anim1 & ~WallmarkWords.Project));
                return true;
            case "SPAWNONCE":
                Core.Anim1 = unchecked((short)((ushort)Core.Anim1 | (KeyFlags.Number(value) != 0 ? WallmarkWords.SpawnOnce : 0)));
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code != ObjectMessages.Impulse)
        {
            return base.OnMessage(message);
        }

        Core.Anim1 = unchecked((short)((ushort)Core.Anim1 | (_waitSpawn ? WallmarkWords.Project : 0)));
        return 1;
    }
}
