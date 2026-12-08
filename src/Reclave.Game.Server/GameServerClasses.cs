using System.Collections.Immutable;
using Reclave.Engine.Server;

namespace Reclave.Game.Server;

/// <summary>The object classes of the remake's server.</summary>
public static class GameServerClasses
{
    /// <summary>
    /// The CWObject classes GameClasses.dll registers in MRTC, without the CWObject_ prefix
    /// (<c>python analysis/tools/classes.py GameClasses mrtc</c>). A level's CLASSNAME is looked up here
    /// before the templates, and a name that is neither creates nothing (func_door).
    /// </summary>
    public static readonly ImmutableArray<string> Original =
    [
        "AnimModel", "AreaInfo", "Arrow", "Attach", "AttachModel", "Blizzard", "Blood", "Bolt", "BoltThrower_Hit", "Bomb",
        "BurstArrow", "Character", "ClientCoordSys", "ClientCreature", "ClientDebris", "ClientModel", "ClientModel_Ext",
        "CoordinateSystem", "Damage", "DarkZone", "Dynamic", "DynamicLight", "DynamicLight2", "Emitter", "Engine_Path",
        "Engine_Rotate", "Engine_Wheel", "Explosion", "Explosion_Spawn", "Ext_Model", "Ext_ModelEmitter", "FireWall", "Flare",
        "FleeZone", "FogVolume", "Func_Float", "Func_LOD", "Func_Mirror", "Func_Plat", "Func_Portal", "Func_RotatePlat",
        "Func_UserPortal", "Game", "GameCampaign", "Game_Settings", "Gib", "GibBlood", "Grass", "Hook", "Hook_NoRotate",
        "Hook_Projectile", "Hook_To_Circle", "Hook_To_Line", "Hook_To_Target", "Info_Intermission", "Info_Player_Start",
        "Info_Teleport_Destination", "Item", "Light", "Light2", "Light_Flame", "Light_WallTorch", "Light_WallTorch3",
        "Light_WallTorch5", "Line", "MergedSolid", "MessageBranch", "MessagePipe", "Model", "Model_Butterfly", "Model_RPG",
        "Model_Target", "Model_Toggle", "NavigationProbe", "NavNode", "Null", "Number", "ObjAnim", "P3CTF", "P3DM",
        "P3TeamDM", "PainBox", "Physical", "Player", "Prefab", "Projectile", "Projectile_Bolt", "Projectile_Bounce",
        "Projectile_Bouncer", "Projectile_Homing", "Projectile_HomingSkelAnim", "Projectile_Instant",
        "Projectile_Rocketlauncher", "Projectile_Tracer", "Rat", "RocketTrail", "RocketTrail_UW", "RPG", "ShotGun_Hit",
        "Siege", "SineFlare", "Sound", "Sparkles1", "Spectator", "SpectatorIntermission", "Spell_FireBolt", "StaffShield",
        "StaffShockwave", "Static", "System", "TeleportController", "TestRaft", "Torch5", "TraceLight2", "Trigger",
        "Trigger_AccPad", "Trigger_AIDie", "Trigger_ChangeWorld", "Trigger_Checkpoint", "Trigger_Damage", "Trigger_Destroy",
        "Trigger_Ext", "Trigger_Message", "Trigger_RPG", "Trigger_Teleport", "Trigger_TransitZone", "Trigger_WaterJump",
        "Wallmark", "Weapon_MagicFlame", "Weapon_Rocket", "WorldSky", "WorldSpawn",
    ];

    /// <summary>Every original class, with the remake's own behaviour where there is one.</summary>
    public static void Register(ServerClassRegistry registry)
    {
        foreach (var name in Original)
        {
            registry.RegisterKnown(name);
        }

        registry.Register("GameCampaign", static () => new GameObject());
        registry.Register("Game", static () => new GameObject());
        // The network modes: the game object with the rules of the class (MatchRules).
        registry.Register("P3DM", static () => new GameObject());
        registry.Register("P3TeamDM", static () => new GameObject());
        registry.Register("P3CTF", static () => new GameObject());
        registry.Register("Character", static () => new CharacterObject());
        registry.Register("Spectator", static () => new CharacterObject());
        registry.Register("SpectatorIntermission", static () => new CharacterObject());
        registry.Register("RPG", static () => new DialogueObject());
        registry.Register("AreaInfo", static () => new AreaInfoObject());
        registry.Register("Item", static () => new ItemObject());
        registry.Register("Ext_Model", static () => new ExtModelObject());
        registry.Register("Damage", static () => new DamageObject());
        registry.Register("Explosion", static () => new ExplosionObject());
        registry.Register("Explosion_Spawn", static () => new ExplosionSpawnObject());
        registry.Register("PainBox", static () => new PainBoxObject());
        registry.Register("FireWall", static () => new FireWallObject());
        registry.Register("StaffShockwave", static () => new StaffShockwaveObject());
        registry.Register("AttachModel", static () => new AttachModelObject());
        registry.Register("StaffShield", static () => new StaffShieldObject());
        registry.Register("Projectile", static () => new ProjectileObject());
        registry.Register("Tracer", static () => new TracerObject());
        registry.Register("Projectile_Tracer", static () => new TracerObject());
        registry.Register("BurstArrow", static () => new BurstArrowObject());
        registry.Register("Arrow", static () => new BurstArrowObject(4));
        registry.Register("Bouncer", static () => new BouncerObject());
        registry.Register("Projectile_Bouncer", static () => new BouncerObject());
        registry.Register("Bomb", static () => new BouncerObject());
        registry.Register("Instant", static () => new InstantObject());
        registry.Register("Projectile_Instant", static () => new InstantObject());
        registry.Register("Homing", static () => new HomingObject());
        registry.Register("Projectile_Homing", static () => new HomingObject());
        registry.Register("HomingSkelAnim", static () => new HomingSkelAnimObject());
        registry.Register("Projectile_HomingSkelAnim", static () => new HomingSkelAnimObject());
        registry.Register("Weapon_Rocket", static () => new ProjectileObject());
        registry.Register("Projectile_Rocketlauncher", static () => new ProjectileObject());
        registry.Register("Emitter", static () => new EmitterObject());
        registry.MarkPlayable("Character");
        registry.Register("WorldSpawn", static () => new WorldSpawnObject());
        registry.Register("Info_Player_Start", static () => new PlayerStartObject());
        registry.Register("Info_Intermission", static () => new IntermissionObject());
        registry.Register("Game_Settings", static () => new GameSettingsObject());
        registry.Register("WorldSky", static () => new WorldSkyObject());
        registry.Register("Func_UserPortal", static () => new UserPortalObject());
        registry.Register("Light", static () => new LightObject());
        foreach (var name in ModelClasses.Names)
        {
            registry.Register(name, static () => new ModelObject());
        }

        // CWObject_Model_Butterfly: a model the server only places (its refresh 100613A0 does nothing);
        // the clients fly it (ButterflyClient).
        registry.Register("Model_Butterfly", static () => new ModelObject());
        registry.Register("Wallmark", static () => new WallmarkObject());

        registry.Register("ObjAnim", static () => new ObjAnimObject());
        registry.Register("Sound", static () => new SoundObject());
        registry.Register("Static", static () => new StaticObject());
        registry.Register("MergedSolid", static () => new MergedSolidObject());
        registry.Register("Model_Toggle", static () => new ModelToggleObject());
        registry.Register("Attach", static () => new AttachObject());
        registry.Register("Hook", static () => new HookObject { Kind = AttachKind.Hook });
        registry.Register("Hook_Projectile", static () => new HookObject { Kind = AttachKind.Hook });
        registry.Register("Hook_To_Circle", static () => new HookObject { Kind = AttachKind.Hook });
        registry.Register("Siege", static () => new SiegeObject());
        registry.Register("Hook_NoRotate", static () => new HookObject { Kind = AttachKind.HookNoRotate });
        registry.Register("Hook_To_Target", static () => new HookObject { Kind = AttachKind.HookToTarget });
        registry.Register("Hook_To_Line", static () => new HookObject { Kind = AttachKind.HookToLine });
        registry.Register("Engine_Wheel", static () => new HookObject { Kind = AttachKind.EngineWheel });
        registry.Register("Engine_Rotate", static () => new EngineRotateObject());
        registry.Register("Engine_Path", static () => new EnginePathObject());
        registry.Register("Dynamic", static () => new EnginePathObject());
        registry.Register("Prefab", static () => new PrefabObject());
        registry.Register("Trigger", static () => new TriggerObject());
        registry.Register("Trigger_Checkpoint", static () => new CheckpointObject());
        registry.Register("Trigger_Message", static () => new TriggerMessageObject());
        registry.Register("Trigger_Destroy", static () => new TriggerDestroyObject());
        registry.Register("Trigger_Damage", static () => new TriggerDamageObject());
        registry.Register("Trigger_Teleport", static () => new TriggerTeleportObject());
        registry.Register("Trigger_AccPad", static () => new TriggerAccPadObject());
        registry.Register("Trigger_AIDie", static () => new TriggerAiDieObject());
        registry.Register("FleeZone", static () => new ZoneObject(GameMessages.FleeZone));
        registry.Register("DarkZone", static () => new ZoneObject(GameMessages.DarkZone));
        registry.Register("Trigger_Ext", static () => new TriggerExtObject());
        registry.Register("Trigger_WaterJump", static () => new TriggerWaterJumpObject());
        registry.Register("System", static () => new SystemObject());
        registry.Register("MessagePipe", static () => new MessagePipeObject());
        registry.Register("MessageBranch", static () => new MessageBranchObject());
        registry.Register("TeleportController", static () => new TeleportControllerObject());
    }
}
