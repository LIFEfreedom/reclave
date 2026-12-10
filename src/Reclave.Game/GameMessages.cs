using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine.Physics;

namespace Reclave.Game;

/// <summary>
/// Message codes the game's classes send each other (analysis/gameplay/objects.md §Каталог кодов);
/// the engine's own are in ObjectMessages.
/// </summary>
public static class GameMessages
{
    public const int DiagnosticCutscene = 0x7FFF;
    public const int CutsceneCamera = 0x101B;
    /// <summary>GC10152EE0/1014B4E0: камера берётся из sender, не из P0.</summary>
    public const int StartInGameCutscene = 0x1008;
    /// <summary>GC1014C930: сценарное окончание внутриигровой сцены.</summary>
    public const int EndInGameCutscene = 0x1009;
    /// <summary>GC100531F0/10152EE0: сброс отложенного пропуска и timeleap после результата.</summary>
    public const int ResetCutsceneSkip = 0x140;
    public const int Fade = 0x12A;
    public const int FadeColor = 318;
    /// <summary>Damage by an explosion around a point; data — <see cref="RadiusDamageInfo"/>.</summary>
    public const int RadiusDamage = 0x101;

    /// <summary>Damage; data — <see cref="DamageInfo"/>, sender — the attacker.</summary>
    public const int Damage = 0x102;

    /// <summary>To an object arriving where another stands: the one there is crushed (telefrag); sender — the arriving object.</summary>
    public const int Telefrag = 0x106;

    /// <summary>To a trigger_ext: P0 &lt; 0 makes it wait for its spawn, otherwise it is spawned.</summary>
    public const int WaitSpawn = 0x100B;

    /// <summary>To a character: mount the object in P0 when it accepts a rider.</summary>
    public const int Mount = 0x100F;

    /// <summary>Вселение: данные — имя цели или $previoushost; без строки P0 — индекс цели.</summary>
    public const int Possess = 0x1010;
    /// <summary>От персонажа игре: P0 — слот игрока, P1 — цель, sender — нынешнее тело.</summary>
    public const int PossessionRequest = 0x137;

    /// <summary>To a character: a trigger that can be used is in reach; data — the RPG object it wants.</summary>
    public const int UseHint = 0x101F;

    /// <summary>To a character: it entered a flee zone.</summary>
    public const int FleeZone = 0x103B;

    /// <summary>To a character: it entered a dark zone.</summary>
    public const int DarkZone = 0x103C;

    /// <summary>Asks a trigger_ext whether it is an aim target.</summary>
    public const int AutoAimQuery = 0x134;

    /// <summary>To an object a teleport put down.</summary>
    public const int Teleported = 0x211;

    /// <summary>To an ACTIVE trigger from its own polling: P0 — the object found in it.</summary>
    public const int TriggerTouch = 0x300;

    /// <summary>To a messagepipe from one of its targets: P0 — whether that target is busy.</summary>
    public const int PipeState = 0x5000;

    /// <summary>Teleports the subject named in the data (teleportcontroller, character).</summary>
    public const int TeleportTo = 0x5001;

    /// <summary>To a character from objanim: P0 — a scripted animation sequence.</summary>
    public const int ScriptedAnimation = 0x5002;

    /// <summary>To the LINKEDTRIGGERS of a destroyed trigger_ext: a destroyable one goes too.</summary>
    public const int LinkedDestroyed = 0x5003;

    /// <summary>To an emitter: create its row using the velocity carried in data.</summary>
    public const int EmitVelocity = 0x5004;

    /// <summary>To a user portal: P0 bit 0 opens it; the sender is its controller.</summary>
    public const int PortalState = 0x200;

    /// <summary>To a user portal from a path that controls it, when the world spawns.</summary>
    public const int PortalController = 0x201;

    /// <summary>To the family: data — a <see cref="PathQuery"/> whose matrix gets the matrix at its path time.</summary>
    public const int MatrixAtTime = 0x204;

    /// <summary>To the family: data — a StrongBox that gets the rest matrix.</summary>
    public const int RestMatrix = 0x205;

    /// <summary>To a time owner: data — a <see cref="PathQuery"/> whose time it sets.</summary>
    public const int OwnerTime = 0x208;

    /// <summary>To the family: P0 — the object whose time it follows from now on.</summary>
    public const int SetTimeOwner = 0x209;

    /// <summary>To the family: data — a StrongBox that gets the matrix at the current tick.</summary>
    public const int MatrixNow = 0x212;

    /// <summary>To a model: P0 goes to its models' render parameter (m_Data[3] holds its complement).</summary>
    public const int ModelParameter = 0x1012;

    /// <summary>
    /// To the game object from a player's character: a control record before the character reads it
    /// (P0 — the player, sender — the character, data — the record); an answer other than 0 takes it.
    /// </summary>
    public const int PlayerControl = 0x81;

    /// <summary>To the game object: a character died (P0 — its player number, P1 — the damage type &lt;&lt; 16, sender — the killer).</summary>
    public const int CharacterKilled = 0x12B;

    /// <summary>To the game object: a homing projectile requests a skeleton animation.</summary>
    public const int HomingAnimation = 0x132;

    /// <summary>
    /// To the game object: filter P0 damage to sender from the attacker P1 (the original's sender,
    /// 10151000); the campaign returns it unchanged, the modes decide by their rules (slot 84).
    /// </summary>
    public const int DamageFilter = 0x12C;

    /// <summary>To the game object from a dead player's character: appear again (P0 — the player, sender — the character).</summary>
    public const int RespawnRequest = 0x12F;

    /// <summary>To a character: TEAM = P0.</summary>
    public const int SetTeam = 0x121;

    /// <summary>To a character: sets the bits P0 of its flags (+308) and clears P1.</summary>
    public const int SetCharacterFlags = 0x1000;

    /// <summary>To a character: the answer is its own tick.</summary>
    public const int CharacterClock = 0x1001;

    /// <summary>To a character: the answer is 1 when it is dead.</summary>
    public const int IsDead = 0x1002;

    /// <summary>To a character: no damage while P0 = 1 — the byte PHYS_IMMUNE and AI_ONSTART_IMMUNE set too (+932).</summary>
    public const int Immortal = 0x100D;

    /// <summary>
    /// To a character: an impulse of its AI (P0 — the impulse; GameClasses.dll 100AFF00 → 100AD750),
    /// the scripts' <c>0x111</c> — 0 releases it, 64–95 are the scripted orders. Not the level's
    /// IMPULSE (0x110), which doors and paths take.
    /// </summary>
    public const int AiImpulse = 0x111;
    /// <summary>Передаёт кадр игрока ИИ при P0 = 1; любой другой P0 возвращает клиентский ввод.</summary>
    public const int AiControl = 0x100E;
    public const int CharacterSound = 0x100C;

    /// <summary>To a character: flying (no gravity, a flyer) while P0 = 1.</summary>
    public const int Flight = 0x1013;

    /// <summary>To a character: add P0 coins.</summary>
    public const int AddCoins = 0x1014;

    /// <summary>To a character: restore P0 health, capped at the RPG maximum.</summary>
    public const int Heal = 0x1015;

    /// <summary>To a character: set opacity from P0 as 16.16 fixed point.</summary>
    public const int Opacity = 0x1018;

    /// <summary>To a character: give the RPG item named by data, or remove it when P0 is negative.</summary>
    public const int ChangeItem = 0x1016;
    public const int CampaignGiveItem = 0x101C;
    public const int CampaignRemoveItem = 0x101D;

    /// <summary>Полнотелая анимация по имени в data; P0 — сдвиг старта назад в миллисекундах (GC:10152EE0).</summary>
    public const int NamedCharacterAnimation = 0x1017;

    /// <summary>To a character: answer its team.</summary>
    public const int CharacterTeam = 0x1022;

    /// <summary>To a siege object: accept sender as its rider.</summary>
    public const int SiegeMounted = 0x1020;

    /// <summary>Between a rider and siege object: end their control relationship.</summary>
    public const int SiegeUnmounted = 0x1021;

    /// <summary>To a character: play animation P0; P1 bit 0 selects full-body and bit 1 holds its wait.</summary>
    public const int CharacterAnimation = 0x1024;

    /// <summary>To a character: refresh the visible equipped item state.</summary>
    public const int EquipmentChanged = 0x102D;

    /// <summary>To a character: stun for P0 ticks.</summary>
    public const int Stun = 0x1030;

    /// <summary>To a character: set RPG wait to P0 ticks; −1 means 10 000.</summary>
    public const int SetWait = 0x1031;

    /// <summary>To a siege object: one complete rider control record in data.</summary>
    public const int SiegeControl = 0x1033;

    /// <summary>To a character: answer the skill named by data in fixed-point /256 units.</summary>
    public const int Skill = 0x1038;

    /// <summary>To a character: interrupt its equipped items.</summary>
    public const int Interrupt = 0x13F;

    /// <summary>To a character: replace its current camera-shake parameters.</summary>
    public const int CameraShake = 0x1011;

    /// <summary>
    /// On the client, from a trail model in a character's hand to the character (GC:10123F60 →
    /// 10154B20): 1 while a melee attack runs — the weapon's or shield's evolveclienttrail —, so the
    /// trail records its history only then.
    /// </summary>
    public const int ClientTrail = 0x1041;

    /// <summary>Asks a character whether an attached hit model may stay; data — <see cref="AttachModelRequest"/>.</summary>
    public const int AttachModel = 0x1042;

    /// <summary>To a character: answer the generation-checked target currently under its aim.</summary>
    public const int AimTarget = 0x1043;

    /// <summary>To a summoned character: its time is up after P0 of its own ticks (GC:100C29E0 → 10152EE0).</summary>
    public const int CompanionDuration = 0x1045;

    /// <summary>GC1014BD10: уведомление HUD; P0 — DLG, P1 — строка, data — числовая подстановка.</summary>
    public const int HudText = 0x1048;

    /// <summary>Controls a staff shield: P0 0 fades, 1 cancels fading, 2 flashes at Vector0.</summary>
    public const int StaffShield = 0x3002;

    /// <summary>To a character: no move forward while P0/65 536 &gt; 0, the zoom P1/65 536.</summary>
    public const int NoForward = 0x1034;

    /// <summary>To a character: every move axis away from 0 by P0/65 536, then times P1/65 536.</summary>
    public const int MoveModifiers = 0x1035;

    /// <summary>To a character: a ghost — not solid, bumping into nothing — while P0 = 1.</summary>
    public const int Ghost = 0x1039;

    /// <summary>To a character from an item on the ground: try to take the RPG item in data.</summary>
    public const int GroundPickup = 0x2001;

    /// <summary>To an item on the ground: replace its RPG item with data and delay pickup by P0; null removes it.</summary>
    public const int GroundExchange = 0x2002;

    /// <summary>GC10163A70: серверный запрос RPG-объекта; data — типизированный StrongBox, ответ1 при наличии объекта.</summary>
    public const int RpgQuery = 0x2006;
}

/// <summary>A path time and the matrix there, the data of <see cref="GameMessages.MatrixAtTime"/> and <see cref="GameMessages.OwnerTime"/>.</summary>
public sealed class PathQuery
{
    public float Time { get; set; }

    public Matrix4x4 Matrix { get; set; } = Matrix4x4.Identity;
}

/// <summary>Damage types (GameClasses.dll 101F9DD0): a name's position is its bit.</summary>
[Flags]
public enum DamageType
{
    None = 0,
    Fire = 0x1,
    Cold = 0x2,
    Poison = 0x4,
    Magic = 0x8,
    Pierce = 0x10,
    Slash = 0x20,
    Crush = 0x40,
    Hack = 0x80,
    Stab = 0x100,
    Explosive = 0x200,
    Special = 0x400,
    Suffocate = 0x800,
    Summon = 0x1000,
    Sniper = 0x2000,
    Blockable = 0x4000,
}

/// <summary>Names of <see cref="DamageType"/> as keys write them.</summary>
public static class DamageTypes
{
    public static readonly ImmutableArray<string> Names =
        ["Fire", "Cold", "Poison", "Magic", "Pierce", "Slash", "Crush", "Hack", "Stab", "Explosive", "Special", "Suffocate", "Summon", "Sniper", "Blockable"];
}

/// <summary>
/// What a 0x102 carries (the engine's 56-byte damage data, GameClasses.dll 10015560): the amount as
/// a 16-bit word, the type, the hit location and the stun; a point, a force and a direction only
/// when the attacker gives them.
/// </summary>
public sealed record DamageInfo(ushort Amount, DamageType Type, int Location = 0, int Stun = -1)
{
    public Vector3? Point { get; init; }

    public Vector3? Force { get; init; }

    public Vector3? Direction { get; init; }

    public string? Effect { get; init; }

    public CollisionInfo? Collision { get; init; }

    /// <summary>
    /// The remake's: what the attacker does when a blow the defender held for its block lands later
    /// (the damage message returned 0 for it), given the damage dealt (docs/decisions.md,
    /// «Выбрано пользователем» 20).
    /// </summary>
    public Action<int>? Landed { get; init; }
}

/// <summary>The original 28-byte radius-damage payload: center, damage, types, radius and force.</summary>
public readonly record struct RadiusDamageInfo(Vector3 Center, int Amount, DamageType Type, int Radius, int Force);

/// <summary>The four parameters a camera shake stores on a character.</summary>
public readonly record struct CameraShakeInfo(float Range, float Strength, float Duration, float Speed);

/// <summary>The hit location an <c>AttachModel</c> asks a character to accept.</summary>
public readonly record struct AttachModelRequest(int Node, int HitCode, int Type);
