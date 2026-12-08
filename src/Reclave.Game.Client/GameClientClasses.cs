using System.Collections.Immutable;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;

namespace Reclave.Game.Client;

/// <summary>The client classes of the remake; a class without one draws nothing, like the original's empty statics.</summary>
public static class GameClientClasses
{
    public static void Register(ClientClassRegistry registry)
    {
        registry.Register("Game", new GameClient());
        registry.Register("GameCampaign", new GameClient());
        registry.Register("P3DM", new GameClient());
        registry.Register("P3TeamDM", new GameClient());
        registry.Register("P3CTF", new GameClient());
        registry.Register("WorldSpawn", new WorldSpawnClient());
        registry.Register("WorldSky", new WorldSkyClient());
        registry.Register("Func_UserPortal", new UserPortalClient());
        registry.Register("Character", new CharacterClient());
        registry.Register("Spectator", new CharacterClient());
        registry.Register("SpectatorIntermission", new CharacterClient());
        registry.Register("RPG", new DialogueClient());
        var model = new ModelClient();
        registry.Register("Item", new GroundItemClient());
        registry.Register("Light", new LightClient());
        registry.Register("Model_Butterfly", new ButterflyClient());
        registry.Register("Wallmark", new WallmarkClient());
        registry.Register("ClientDebris", new ClientDebrisClient());
        foreach (var name in ModelClasses.Names)
        {
            registry.Register(name, model);
        }

        // static and mergedsolid keep LIGHTINGMODE in Anim1 (GameClasses.dll 1002BB90, 10021020).
        var lit = new ModelClient(lightingModeInAnim1: true);
        registry.Register("Static", lit);
        registry.Register("MergedSolid", lit);

        var projectile = new ProjectileClient();
        foreach (var name in new[] { "Projectile", "Tracer", "Projectile_Tracer", "Bouncer", "Projectile_Bouncer", "Bomb",
                     "Instant", "Projectile_Instant", "Homing", "Projectile_Homing", "HomingSkelAnim",
                     "Projectile_HomingSkelAnim", "Weapon_Rocket", "Projectile_Rocketlauncher", "Spell_FireBolt" })
        {
            registry.Register(name, projectile);
        }

        registry.Register("BurstArrow", new BurstArrowClient());
        registry.Register("Arrow", new BurstArrowClient());

        var kinds = new Dictionary<AttachKind, AttachClient>();
        foreach (var (name, kind) in AttachClasses.Kinds)
        {
            if (!kinds.TryGetValue(kind, out var attach))
            {
                attach = new AttachClient(kind);
                kinds[kind] = attach;
            }

            registry.Register(name, attach);
        }

        // The Ext_Model family (100DDF30). AttachModel is one, not a time-machine object: its core may
        // move every tick, and on a node of its carrier it follows the carrier's pose; so does the
        // staff's shield, an AttachModel itself.
        var extModel = new ExtModelClient();
        foreach (var name in ExtModelClasses)
        {
            registry.Register(name, extModel);
        }

        var attachModel = new AttachModelClient();
        registry.Register("AttachModel", attachModel);
        registry.Register("StaffShield", attachModel);
        registry.Register("Explosion_Spawn", new ExplosionSpawnClient());
    }

    /// <summary>The classes drawn as an Ext_Model (besides AttachModel and StaffShield, which hang on nodes).</summary>
    public static readonly ImmutableArray<string> ExtModelClasses =
        ["Ext_Model", "Damage", "Explosion", "Explosion_Spawn", "PainBox", "FireWall", "StaffShockwave"];
}

/// <summary>The level's world model, at its place (GameClasses.dll 1002BCF0).</summary>
public sealed class WorldSpawnClient : ClientClass
{
    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (obj.Core.Model0 != 0)
        {
            sink.AddWorld(obj.Core.Model0, State(obj.Core, (float)world.Time));
        }
    }

    /// <summary>
    /// The state 1002BCF0 builds for the world (10025F60): time0 the client's game time — its tick ·
    /// 0.05 with the frame's fraction, not the object's age —, anim0 and anim1 the object's words,
    /// time1 0, so a surface with a CONTROLLER would hold its first frame (none of the data's has one).
    /// </summary>
    public static ModelAnimation State(in ObjectCore core, float time) => new() { Time0 = time, Anim0 = core.Anim0, Anim1 = core.Anim1 };
}

/// <summary>
/// The sky and the depth fog of the view (GameClasses.dll 1002C1B0): with FOG_DISABLE set — as in every
/// worldsky of the data — the fog depends on the medium at the eye (<see cref="ViewFog(in ObjectCore, in MediumDescription)"/>).
/// </summary>
public sealed class WorldSkyClient : ClientClass
{
    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if ((obj.Core.Anim0 & WorldSkyData.DepthFog) != 0)
        {
            var medium = world.Physics.GetMedium(world.Eye, out _);
            var fog = ViewFog(obj.Core, medium);
            // Variable 19 of the engine: XR_FOGCULLOFFSET, and past the back plane in water or a depthfog medium.
            sink.SetFog(fog with
            {
                Density = Math.Clamp(fog.Density, 0, 1),
                CullOffset = obj.Core.Anim2,
                InMedium = (medium.Flags & (uint)(MediumFlags.Liquid | MediumFlags.DepthFog)) != 0,
            });
        }

        if (obj.Core.Model0 != 0)
        {
            sink.AddSky(obj.Core.Model0, obj.Core.Anim0, SkyState(obj.Core, world.AnimationTime(obj)));
        }
    }

    /// <summary>
    /// The state 1002C1B0 gives the sky (10025F60): time0 the worldsky's age in seconds with the
    /// frame's fraction, anim0 its word of bits (FOG_DISABLE, SKY_INDOOR), anim1 and time1 0. The sky
    /// runs its layers, their keys and surfaces by time0 (MXR.dll 100768B0, 10073DF0).
    /// </summary>
    public static ModelAnimation SkyState(in ObjectCore core, float age) => new() { Time0 = age, Anim0 = core.Anim0 };

    /// <summary>
    /// The depth fog of a view whose eye is in <paramref name="medium"/> (1002C1B0, analysis/engine/client.md
    /// §Мир, небо, туман). A medium with depthfog (<c>*PHYSLAVA</c>) gives its own fog: from 0 to its
    /// attenuation, its fog density, its fog colour as it comes through a float (the low bits of a
    /// colour round). Otherwise the data words (<see cref="WorldSkyData"/>): 4–7, FOGWATER_*, when the
    /// medium is liquid, 0–3, FOG_*, else, with every byte of the colour halved, alpha too — the
    /// overbright of the frame doubles it back (<see cref="Reclave.Engine.PlayerPreferences.Overbright"/>).
    /// </summary>
    public static ViewFog ViewFog(in ObjectCore core, in MediumDescription medium)
    {
        if ((medium.Flags & (uint)MediumFlags.DepthFog) != 0)
        {
            // fild of the colour as unsigned, fstp to a float, __ftol2: the low 32 bits of the rounded value.
            var color = unchecked((uint)(ulong)(float)medium.FogColor);
            return new ViewFog(0, (float)(1.0 / medium.FogAttenuation), color, medium.FogDensity);
        }

        var (near, far, words, density) = WorldSkyData.Fog(core, (medium.Flags & (uint)MediumFlags.Liquid) != 0 ? 4 : 0);
        return new ViewFog(near, far, HalfColor(words), density);
    }

    // 1002E840 with 0.5: each byte times 0.5, truncated.
    private static uint HalfColor(uint color) => (color >> 1) & 0x7F7F7F7F;
}

/// <summary>
/// Models of the <see cref="ModelClasses"/>: up to three slots at the matrix interpolated between the
/// last two ticks (GameClasses.dll 1002B320), each with the state of 10037A80
/// (<see cref="ModelStates.Model"/>) — slot 0's instance and client data for all three, as the
/// original passes index 0 —; once a client tick the slots' instances get the current matrix
/// (10027CB0 → 10027C40). <c>static</c> and <c>mergedsolid</c> (<paramref name="lightingModeInAnim1"/>)
/// put their LIGHTINGMODE, kept in Anim1, into ANIMATTR0 (<see cref="LightingAttribute"/>).
/// </summary>
public sealed class ModelClient(bool lightingModeInAnim1 = false) : ClientClass
{
    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (obj.Core.Model0 == 0 && obj.Core.Model1 == 0 && obj.Core.Model2 == 0)
        {
            return;
        }

        var matrix = world.InterpolatedMatrix(obj);
        for (var slot = 0; slot < 3; slot++)
        {
            if (obj.Core.Model(slot) is var model and > 0)
            {
                var state = ModelStates.Model(obj, world, slot);
                sink.AddModel(model, matrix, lightingModeInAnim1 ? state with { Attribute0 = LightingAttribute(obj.Core.Anim1) } : state);
            }
        }
    }

    /// <summary>
    /// 1002BB90 / 10021020: LIGHTINGMODE 1 writes 0.0 to ANIMATTR0, 2 writes 1.0 (a BSP model then draws
    /// without lightmaps), anything else leaves the state's 0.
    /// </summary>
    public static float LightingAttribute(short lightingMode) => lightingMode == 2 ? 1 : 0;

    public override void OnRefresh(ClientObject obj, ClientWorld world) => RefreshSlots(obj, world);

    /// <summary>10027CB0: the instances of the three slots with the current matrix, the age's ticks and ~m_Data[3].</summary>
    public static void RefreshSlots(ClientObject obj, ClientWorld world)
    {
        if (ModelStates.HasInstances(obj))
        {
            ModelStates.RefreshInstances(obj, world, ModelStates.RefreshTicks(obj, world), obj.WorldMatrix, ~(uint)obj.Core.Data3);
        }
    }
}
