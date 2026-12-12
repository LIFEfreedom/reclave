namespace Reclave.Engine.Tests;

/// <summary>ReviewV2 I11: приватные члены продукта, которых касаются тесты, в одном месте.
/// Переименование члена роняет ровно один понятный тест — PrivateMembersTests.</summary>
internal static class PrivateMembers
{
    internal static (Type Type, string[] Names)[] All =>
    [
        (typeof(global::Reclave.Game.Server.AI.AiCore), [
            AiCore.ActivationTick, AiCore.CatchPoint, AiCore.Catching, AiCore.ChargeGoal, AiCore.ChargePhase,
            AiCore.ChargeTimer, AiCore.Combat, AiCore.CombatPause, AiCore.DetectedEventsField, AiCore.Follow, AiCore.Heading,
            AiCore.IdleVoiceField, AiCore.Injured, AiCore.Investigating, AiCore.LastWaypoint, AiCore.LookGoal,
            AiCore.LookTicks, AiCore.ManeuverBlocking, AiCore.ManeuverTicks, AiCore.MeleeThreshold,
            AiCore.MovedThisTick, AiCore.NoiseField, AiCore.NoiseTurning, AiCore.NoiseUntil, AiCore.NoiseVoice,
            AiCore.PathStateBackingField, AiCore.PathArrived, AiCore.PreviousCoefficient, AiCore.PreviousSpeed,
            AiCore.PursuitDetour, AiCore.Request, AiCore.ScriptAnimation, AiCore.ScriptAnimationUntil, AiCore.ScriptCatching, AiCore.SeenVoice, AiCore.SideStep, AiCore.SituationFacing, AiCore.SituationMovement,
            AiCore.Stuck, AiCore.TargetUpdates, AiCore.AnalyzeSituation, AiCore.AnyMeleeThreat, AiCore.BattleVoice,
            AiCore.Bypass, AiCore.Charge, AiCore.CombatAction, AiCore.CombatTarget, AiCore.Dodge, AiCore.Engage,
            AiCore.Evade, AiCore.ExecuteManeuver, AiCore.Flank, AiCore.FollowPathPoint, AiCore.FreeCombatPoint,
            AiCore.Idle, AiCore.IdleVoiceMethod, AiCore.MeleeThreat, AiCore.NoiseMethod, AiCore.Observe,
            AiCore.EventMethod, AiCore.EventTicksField,
            AiCore.Patrol, AiCore.PauseScript, AiCore.PurgeStale, AiCore.Pursue, AiCore.RetreatFromMelee, AiCore.ScriptAction,
            AiCore.ScriptFollowAction, AiCore.SelectMeleeManeuver, AiCore.ShouldBlock, AiCore.SmoothLookGoal, AiCore.Speak,
            AiCore.TakeAction, AiCore.Threat, AiCore.TurnToNoise, AiCore.UpdateIntensity, AiCore.UpdateMeleeCost,
            AiCore.WraithIdle, AiCore.WraithMoveTowards, AiCore.WraithOrbitPoint, AiCore.WraithPointFree,
            AiCore.WraithReady, AiCore.WraithTargetVisible,
        ]),
        (typeof(global::Reclave.Engine.Client.ClientWorld), [ClientWorld.MessagesUpdateField, ClientWorld.ClassMessagesUpdateField]),
        (typeof(global::Reclave.Engine.Server.ServerWorld), [ServerWorld.TickBackingField]),
        (typeof(global::Reclave.Game.Server.CharacterObject), [CharacterObject.Motion, CharacterObject.HeldWeapon, CharacterObject.PendingWeapon, CharacterObject.Melee, CharacterObject.WeaponFireTick, CharacterObject.PotionUse, CharacterObject.PotionRestore, CharacterObject.PotionStage, CharacterObject.PotionWasEquipped, CharacterObject.BowStage, CharacterObject.BowAnimationEnd, CharacterObject.WeaponAfterReload]),
        (typeof(global::Reclave.Game.Server.AI.AiDevices), [AiDevices.Move]),
        (typeof(global::Reclave.Game.Server.AI.AiWorld), [AiWorld.TickField]),
        (typeof(global::Reclave.Game.Server.Rpg.RpgChar), [RpgChar.OffHandBeforeTwoHanded]),
        (typeof(global::Reclave.Game.Server.TriggerAiDieObject), [TriggerAiDieObject.Seen]),
        (typeof(global::Reclave.Game.Server.GameObject), [GameObject.CampaignPhase, GameObject.Records]),
        (typeof(global::Reclave.Game.Server.PlayerRecord), [PlayerRecord.Checkpoint]),
        (typeof(global::Reclave.Game.Server.PainBoxObject), [PainBoxObject.Victims]),
        (typeof(global::Reclave.Game.Server.ExplosionSpawnObject), [ExplosionSpawnObject.Spawned]),
        (typeof(global::Reclave.Game.Server.ObjAnimObject), [ObjAnimObject.Impulses]),
        (typeof(global::Reclave.Game.Server.SoundObject), [SoundObject.Next]),
        (typeof(global::Reclave.Audio.SoundSystem), [SoundSystem.StartVoice, SoundSystem.MusicRetryAfter]),
        (typeof(global::Reclave.Game.Server.Rpg.RpgItem), [RpgItem.ItemType]),
        (typeof(global::Reclave.Engine.Server.ServerNetwork), [ServerNetwork.OwnAddressesExpired, ServerNetwork.Append, ServerNetwork.MaxPendingEvents]),
    ];

    internal static class ServerNetwork
    {
        internal const string OwnAddressesExpired = "OwnAddressesExpired";
        internal const string Append = "Append";
        internal const string MaxPendingEvents = "MaxPendingEvents";
        internal const string MaxRconAddresses = "MaxRconAddresses";
        internal const string RconStrikesField = "_rconStrikes";
        internal const string RconStrikes = "RconStrikes";
    }

    internal static class ClientWorld
    {
        internal const string MessagesUpdateField = "_messagesUpdate";
        internal const string ClassMessagesUpdateField = "_classMessagesUpdate";
    }

    internal static class ServerWorld
    {
        internal const string TickBackingField = "<Tick>k__BackingField";
    }

    internal static class AiCore
    {
        internal const string ActivationTick = "_activationTick";
        internal const string Catching = "_catching";
        internal const string CatchPoint = "_catchPoint";
        internal const string ChargeGoal = "_chargeGoal";
        internal const string ChargePhase = "_chargePhase";
        internal const string ChargeTimer = "_chargeTimer";
        internal const string Combat = "_combat";
        internal const string CombatPause = "_combatPause";
        internal const string DetectedEventsField = "_detectedEvents";
        internal const string Follow = "_follow";
        internal const string Heading = "_heading";
        internal const string IdleVoiceField = "_idleVoice";
        internal const string Injured = "_injured";
        internal const string Investigating = "_investigating";
        internal const string LastWaypoint = "_lastWaypoint";
        internal const string LookGoal = "_lookGoal";
        internal const string LookTicks = "_lookTicks";
        internal const string ManeuverBlocking = "_maneuverBlocking";
        internal const string ManeuverTicks = "_maneuverTicks";
        internal const string MeleeThreshold = "_meleeThreshold";
        internal const string MovedThisTick = "_movedThisTick";
        internal const string NoiseField = "_noise";
        internal const string NoiseTurning = "_noiseTurning";
        internal const string NoiseUntil = "_noiseUntil";
        internal const string NoiseVoice = "_noiseVoice";
        internal const string PathArrived = "_pathArrived";
        internal const string PathStateBackingField = "<PathState>k__BackingField";
        internal const string PreviousCoefficient = "_previousCoefficient";
        internal const string PreviousSpeed = "_previousSpeed";
        internal const string PursuitDetour = "_pursuitDetour";
        internal const string Request = "_request";
        internal const string ScriptAnimation = "_scriptAnimation";
        internal const string ScriptAnimationUntil = "_scriptAnimationUntil";
        internal const string ScriptCatching = "_scriptCatching";
        internal const string SeenVoice = "_seenVoice";
        internal const string SideStep = "_sideStep";
        internal const string SituationFacing = "_situationFacing";
        internal const string SituationMovement = "_situationMovement";
        internal const string Stuck = "_stuck";
        internal const string TargetUpdates = "_targetUpdates";
        internal const string AnalyzeSituation = "AnalyzeSituation";
        internal const string AnyMeleeThreat = "AnyMeleeThreat";
        internal const string BattleVoice = "BattleVoice";
        internal const string Bypass = "Bypass";
        internal const string Charge = "Charge";
        internal const string CombatAction = "CombatAction";
        internal const string CombatTarget = "CombatTarget";
        internal const string Dodge = "Dodge";
        internal const string Engage = "Engage";
        internal const string Evade = "Evade";
        internal const string ExecuteManeuver = "ExecuteManeuver";
        internal const string Flank = "Flank";
        internal const string FollowPathPoint = "FollowPathPoint";
        internal const string FreeCombatPoint = "FreeCombatPoint";
        internal const string Idle = "Idle";
        internal const string IdleVoiceMethod = "IdleVoice";
        internal const string MeleeThreat = "MeleeThreat";
        internal const string NoiseMethod = "Noise";
        internal const string EventMethod = "Event";
        internal const string EventTicksField = "_eventTicks";
        internal const string Observe = "Observe";
        internal const string Patrol = "Patrol";
        internal const string PauseScript = "PauseScript";
        internal const string PurgeStale = "PurgeStale";
        internal const string Pursue = "Pursue";
        internal const string RetreatFromMelee = "RetreatFromMelee";
        internal const string ScriptAction = "ScriptAction";
        internal const string ScriptFollowAction = "ScriptFollowAction";
        internal const string SelectMeleeManeuver = "SelectMeleeManeuver";
        internal const string ShouldBlock = "ShouldBlock";
        internal const string SmoothLookGoal = "SmoothLookGoal";
        internal const string Speak = "Speak";
        internal const string TakeAction = "TakeAction";
        internal const string Threat = "Threat";
        internal const string TurnToNoise = "TurnToNoise";
        internal const string UpdateIntensity = "UpdateIntensity";
        internal const string UpdateMeleeCost = "UpdateMeleeCost";
        internal const string WraithIdle = "WraithIdle";
        internal const string WraithMoveTowards = "WraithMoveTowards";
        internal const string WraithOrbitPoint = "WraithOrbitPoint";
        internal const string WraithPointFree = "WraithPointFree";
        internal const string WraithReady = "WraithReady";
        internal const string WraithTargetVisible = "WraithTargetVisible";
    }

    internal static class CharacterObject
    {
        internal const string Motion = "_motion";
        internal const string HeldWeapon = "_heldWeapon";
        internal const string BowStage = "_bowStage";
        internal const string BowAnimationEnd = "_bowAnimationEnd";
        internal const string WeaponAfterReload = "_weaponAfterReload";
        internal const string PendingWeapon = "_pendingWeapon";
        internal const string Melee = "_melee";
        internal const string WeaponFireTick = "_weaponFireTick";
        internal const string PotionUse = "_potionUse";
        internal const string PotionRestore = "_potionRestore";
        internal const string PotionStage = "_potionStage";
        internal const string PotionWasEquipped = "_potionWasEquipped";
    }

    internal static class AiWorld
    {
        internal const string TickField = "_tick";
    }

    internal static class AiDevices
    {
        internal const string Move = "_move";
    }

    internal static class RpgChar
    {
        internal const string OffHandBeforeTwoHanded = "_offHandBeforeTwoHanded";
    }


    internal static class TriggerAiDieObject
    {
        internal const string Seen = "_seen";
    }

    internal static class GameObject
    {
        internal const string CampaignPhase = "CampaignPhase";
        internal const string Records = "_records";
    }

    internal static class PlayerRecord
    {
        internal const string Checkpoint = "Checkpoint";
    }

    internal static class PainBoxObject
    {
        internal const string Victims = "_victims";
    }

    internal static class ExplosionSpawnObject
    {
        internal const string Spawned = "_spawned";
    }

    internal static class ObjAnimObject
    {
        internal const string Impulses = "_impulses";
    }

    internal static class SoundObject
    {
        internal const string Next = "_next";
    }

    internal static class SoundSystem
    {
        internal const string StartVoice = "StartVoice";
        internal const string MusicRetryAfter = "_musicRetryAfter";
    }

    internal static class RpgItem
    {
        internal const string ItemType = "ItemType";
    }

}
