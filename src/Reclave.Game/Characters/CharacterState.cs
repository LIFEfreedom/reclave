using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Surfaces;
using Reclave.Protocol;

namespace Reclave.Game.Characters;

/// <summary>
/// A character's bits of the object's flags (+308; analysis/gameplay/character.md §Состояние и
/// сообщения): classes own the bits from 0x10000 up.
/// </summary>
[WireFormat]
public static class CharacterFlags
{
    public const ObjectFlags WaitSpawn = (ObjectFlags)0x1;
    public const ObjectFlags AiControlled = (ObjectFlags)0x10000;
    public const ObjectFlags Crouching = (ObjectFlags)0x20000;
    public const ObjectFlags Dead = (ObjectFlags)0x40000;

    /// <summary>Noclip, or a dead body hidden (HIDEWHENDEAD).</summary>
    public const ObjectFlags Noclip = (ObjectFlags)0x80000;

    public const ObjectFlags Spectator = (ObjectFlags)0x100000;
    public const ObjectFlags Immobile = (ObjectFlags)0x200000;
    public const ObjectFlags Hidden = (ObjectFlags)0x400000;
    public const ObjectFlags Controlling = (ObjectFlags)0x1000000;
    public const ObjectFlags CutsceneCamera = (ObjectFlags)0x4000000;
    public const ObjectFlags Blocking = (ObjectFlags)0x8000000;
    public const ObjectFlags Ghost = (ObjectFlags)0x10000000;
    public const ObjectFlags NoGravity = (ObjectFlags)0x20000000;
    public const ObjectFlags NoCrouch = (ObjectFlags)0x40000000;
    public const ObjectFlags Waiting = (ObjectFlags)0x80000000u;

    /// <summary>An engine bit every character sets on appearing (101462A0): its box follows the full matrix.</summary>
    public const ObjectFlags BoundsByMatrix = (ObjectFlags)0x4000;

    /// <summary>The bits a physics type sets (Char_SetPhysics clears them first).</summary>
    public const ObjectFlags TypeBits = Crouching | Dead | Noclip | Spectator;

    /// <summary>Ghost, noclip, spectator or a hidden body: the free-flying branch (0x10180000).</summary>
    public const ObjectFlags FreeFlying = Ghost | Noclip | Spectator;

    /// <summary>Ghost or noclip: no media, no normalised input (0x10080000).</summary>
    public const ObjectFlags GhostOrNoclip = Ghost | Noclip;
}

/// <summary>The FLAGS key of a character (this+812, names at GameClasses.dll 10206174).</summary>
[Flags]
public enum CharacterKeyFlags
{
    None = 0,

    /// <summary>A trigger_mount is made on it when it appears.</summary>
    Mountable = 0x1,

    /// <summary>Waits for 0x100B to appear; until then no refresh, no box.</summary>
    WaitSpawn = 0x2,

    /// <summary>Appears dead.</summary>
    SpawnDead = 0x4,

    /// <summary>An NPC's body stays.</summary>
    KeepBody = 0x8,

    /// <summary>Внутренний bit0x10: активная перемотка сцены; 0x140 снимает его.</summary>
    TimeLeap = 0x10,

    NonPushable = 0x20,
    NoCrouch = 0x40,
    NoBlink = 0x80,
    AlwaysVisible = 0x100,

    /// <summary>Damage numbers (the game's option GAME_DAMAGEINDICATION; no name).</summary>
    DamageNumbers = 0x400,

    NoHud = 0x2000,
}

/// <summary>Names of <see cref="CharacterKeyFlags"/> as keys write them: a name's position is its bit.</summary>
public static class CharacterKeyFlagNames
{
    public static readonly ImmutableArray<string> Names =
        ["mountable", "waitspawn", "spawndead", "keepbody", "$$$", "nonpushable", "nocrouch", "noblink", "alwaysvisible", "$$$", "$$$", "$$$", "$$$", "nohud"];
}

/// <summary>
/// An item's FLAGS as names (rpg.md §Предметы, the list at GameClasses.dll 101FA778), the low byte
/// a character keeps of the item in hand (cd+1956).
/// </summary>
[WireFormat]
public static class CharacterItemFlags
{
    /// <summary>noviewmodel: предмет и его вложенные модели не рисуются в руке (1015BB40).</summary>
    public const byte NoViewModel = 0x2;

    /// <summary>
    /// evolveclienttrail: set while a melee attack runs (GC:100C4720 sets it on the item at the start,
    /// 100C4140 clears it when the attack's animation is over); the client records its weapon's trail
    /// only then (0x1041, 10154B20). No data sets it.
    /// </summary>
    public const byte EvolveClientTrail = 0x4;

    /// <summary>The look aims with the waist and the chest (look mode 1, 10139C80).</summary>
    public const byte Aiming = 0x20;
    public const byte CanBlock = 0x40;
    public const byte ForceWalk = 0x80;

    public static readonly ImmutableArray<string> Names =
        ["renderquantity", "noviewmodel", "evolveclienttrail", "__equipped__", "rpgmodelflags", "aiming", "canblock", "forcewalk"];
}

/// <summary>The character's own options (cd+2248).</summary>
[Flags]
public enum CharacterOptions : uint
{
    None = 0,

    /// <summary>CONTROL_CAMERA_ASSIST: the pitch drifts to the horizon on the move.</summary>
    CameraAssist = 0x8,

    /// <summary>CONTROL_TARGET_ASSIST.</summary>
    TargetAssist = 0x10,

    /// <summary>The move vector goes as it comes, not normalised to run or walk (AI, a player under AI).</summary>
    RawInput = 0x20,

    /// <summary>NO_SHADOW=1: GC1015BB40 не создаёт простую тень и проекцию силуэта.</summary>
    NoShadow = 0x40,

    /// <summary>giveall: health never runs out below 2 500 damage at once.</summary>
    GiveAll = 0x200,

    /// <summary>PHYS_FLYER: the body banks with its turns.</summary>
    Flyer = 0x800,
    Hover = 0x1000,

    /// <summary>nonpushable.</summary>
    NonPushable = 0x4000,

    /// <summary>An NPC's pain: it walks until the pain ends.</summary>
    Pain = 0x10000,

    /// <summary>nocrouch: crouching sets no crouch flag.</summary>
    NoCrouch = 0x20000,

    /// <summary>noblink: no blinking and no jaw.</summary>
    NoBlink = 0x40000,

    /// <summary>nohud.</summary>
    NoHud = 0x400000,
}

/// <summary>A character's physics type (+356 bits 12–15, Char_SetPhysics GameClasses.dll 101562C0).</summary>
[WireFormat]
public enum CharacterPhysicsType
{
    None = 0,
    Standing = 1,
    Crouching = 2,
    Dead = 3,
    Noclip = 4,
    Spectator = 5,
    Noclip2 = 6,
}

/// <summary>A character's control mode (+356 bits 8–11).</summary>
[WireFormat]
public enum ControlMode
{
    Normal = 0,
    Ladder = 1,

    /// <summary>A forced move (101573D0) — nothing sets it; kept for the timer's sake.</summary>
    Forced = 2,
}

/// <summary>
/// What goes to clients of a character besides its core (the original's CWO_Character_ClientData
/// autovariables; docs/architecture.md §Что уходит клиенту): its sizes and speeds, which the
/// owner's prediction reads, and what only the owner gets — the buttons and their re-arming, the
/// air and ladder counters, the media of its feet and head (analysis/gameplay/physics.md §Что читает
/// шаг и что приходит с сервера). The control mode and the physics type live in the core's word 3,
/// the view angles in its rotation, the animation state in its animation words.
/// </summary>
[Replicated]
public partial record struct CharacterState
{
    /// <summary>Слот игрока (16 бит), такт воздействия (32) и граница появления/телепорта (16). Одна дельта-позиция из 128.</summary>
    public ulong PlayerPrediction;

    /// <summary>Слот игрока, −1 для NPC (оригинал: cd+2342).</summary>
    public short PlayerNumber
    {
        readonly get => (short)PlayerPrediction;
        set => PlayerPrediction = (PlayerPrediction & ~0xFFFFUL) | (ushort)value;
    }

    /// <summary>Последний такт принятого сервером удара, отброса или оглушения; −1 до первого воздействия.</summary>
    public int ServerImpactTick
    {
        readonly get => (int)(PlayerPrediction >> 16);
        set => PlayerPrediction = (PlayerPrediction & 0xFFFF00000000FFFFUL) | ((ulong)(uint)value << 16);
    }

    /// <summary>Меняется при появлении и телепорте: графическое сглаживание через эту границу запрещено.</summary>
    public ushort PlacementRevision
    {
        readonly get => (ushort)(PlayerPrediction >> 48);
        set => PlayerPrediction = (PlayerPrediction & 0x0000FFFFFFFFFFFFUL) | ((ulong)value << 48);
    }

    public CharacterOptions Options;
    /// <summary>Боевая интенсивность данного игрока, 0 или 255; сервер обновляет её каждый такт.</summary>
    public byte BattleIntensity;

    /// <summary>PHYS_WIDTH: the box's half width, a byte (cd+2315).</summary>
    public byte Width;

    /// <summary>PHYS_HEIGHT: the half height standing (cd+2316).</summary>
    public byte Height;

    /// <summary>PHYS_HEIGHT_CROUCH (cd+2317).</summary>
    public byte CrouchHeight;

    /// <summary>PHYS_DEAD_RADIUS: how much higher a dead body's origin is put (cd+2314).</summary>
    public byte DeadRadius;

    /// <summary>A spectator's half size, 8 (cd+2318).</summary>
    public byte SpectatorSize;

    /// <summary>PHYS_SWIM_HEIGHT: the water point above the box's bottom (cd+2320).</summary>
    public float SwimHeight;

    public float SpeedForward;

    /// <summary>The side speed, 0.875 of the forward one (cd+2328).</summary>
    public float SpeedSide;

    public float SpeedUp;

    public float SpeedJump;

    /// <summary>The plane of the ladder climbed (normal, d; cd+2176…2188).</summary>
    public Vector4 LadderPlane;

    /// <summary>A script's shift of every move axis away from 0 (0x1035, cd+2232).</summary>
    public float MoveOffset;

    /// <summary>A script's factor of the move vector (0x1035, cd+2236), 1 by default.</summary>
    public float MoveScale;

    /// <summary>While positive, no move forward (0x1034, cd+2240).</summary>
    public float NoForward;

    /// <summary>The zoom a script asks for (0x1034, cd+2244), 1 by default.</summary>
    public float Zoom;

    /// <summary>
    /// The direction of the move for the walk animations, a byte of turns (cd+2292): of the input
    /// against the view, or of the velocity when nothing is forward or back.
    /// </summary>
    public byte MoveDirection
    {
        readonly get => (byte)AnimationMovement;
        set => AnimationMovement = (ushort)((AnimationMovement & 0xFF00) | value);
    }

    /// <summary>The walk cycle's own phase (cd+2600).</summary>
    public byte WalkPhase
    {
        readonly get => (byte)(AnimationMovement >> 8);
        set => AnimationMovement = (ushort)((AnimationMovement & 0xFF) | (value << 8));
    }

    /// <summary>Два исходных байта направления/фазы в одной позиции маски дельты из 128.</summary>
    public ushort AnimationMovement;

    /// <summary>Тангаж и крен летуна в оборотах (GC cd+2300/+2304), два float без потери точности.</summary>
    public Vector2 BodyTilt;

    /// <summary>Тангаж сохраняется после снятия NOGRAVITY.</summary>
    public float BodyPitch
    {
        readonly get => BodyTilt.X;
        set => BodyTilt.X = value;
    }

    /// <summary>Крен передаётся вместе с позой серверного такта.</summary>
    public float BodyRoll
    {
        readonly get => BodyTilt.Y;
        set => BodyTilt.Y = value;
    }

    /// <summary>The replacing animation (cd+1762: a jump, a turn on the spot), 0 for none.</summary>
    public short ReplacementAnimation;

    /// <summary>The tick the replacing animation started (cd+1764).</summary>
    public int ReplacementTick;

    /// <summary>The view's far plane (cd+2604), 5 000 by default.</summary>
    public float FarPlane;

    public Vector3 CameraStandHead;

    public Vector3 CameraCrouchHead;

    public Vector3 CameraBehindHead;

    public Vector3 CameraShoulder;

    public float CameraFade;

    /// <summary>
    /// The camera's shake (cd+2216…2228, set by 0x1011 in GC:10152EE0, read by the client's
    /// 1013DE60): its strength, the speed of its noise, how many ticks it lasts — none at 0 — and
    /// the character's own tick (<see cref="Clock"/>) it started at. The start tells two equal shakes
    /// apart; a running one is over when its ticks have passed, so nothing resets the fields. Every
    /// client gets them, as from the original (no owner's filter in 101499F0): they are not one-off
    /// signals, and the cutscene camera shakes by them too.
    /// </summary>
    public float ShakeStrength;

    public float ShakeSpeed;

    public uint ShakeDuration;

    public int ShakeStart;

    /// <summary>RENDER_FIRST_ONLY: MODEL1 and MODEL2 are not drawn.</summary>
    public bool RenderFirstOnly;

    /// <summary>ANIMLIST as the world resource <c>ANL:name</c> (cd+2340); 0 for none.</summary>
    public ushort AnimationList;

    /// <summary>DIALOGUE as the world resource <c>DLG:name</c> (m_Data[0], +344): its lines and the steps of its animations.</summary>
    public ushort Dialogue;

    /// <summary>ANIMTIMESCALE of the item in hand (cd+1968): sequences with flag 0x100 run at it.</summary>
    public float AnimationTimeScale;

    /// <summary>The model of the item in hand (inventory 0), a world resource; 0 for none.</summary>
    public ulong WeaponModels;
    public ushort WeaponModel
    {
        readonly get => (ushort)WeaponModels;
        set => WeaponModels = (WeaponModels & ~0xFFFFUL) | value;
    }
    /// <summary>Модель и число заряженных стрел для всех наблюдателей, отдельно от предмета второй руки.</summary>
    public ushort LoadedArrowModel
    {
        readonly get => (ushort)(WeaponModels >> 16);
        set => WeaponModels = (WeaponModels & ~(0xFFFFUL << 16)) | ((ulong)value << 16);
    }
    public byte LoadedArrowCount
    {
        readonly get => (byte)(WeaponModels >> 32);
        set => WeaponModels = (WeaponModels & ~(0xFFUL << 32)) | ((ulong)value << 32);
    }

    /// <summary>
    /// Ремейк: сторона персонажа для подсветки союзников за стенами, 0 — ничья. Персонажи с одной
    /// ненулевой стороной — союзники. Сервер ставит её только в копию для клиентов
    /// (<c>CharacterObject.StateFor</c>); байт 5 общей позиции дельты: все 128 позиций заняты.
    /// </summary>
    public byte AllySide
    {
        readonly get => (byte)(WeaponModels >> 40);
        set => WeaponModels = (WeaponModels & ~(0xFFUL << 40)) | ((ulong)value << 40);
    }

    /// <summary>Its ATTACHROTTRACK: the node that carries it.</summary>
    public byte WeaponNode;

    /// <summary>Its ATTACHPOINT: the character's attach point its grip goes to.</summary>
    public byte WeaponPoint;

    /// <summary>
    /// The low byte of its FLAGS (cd+1956, rpg.md §Предметы): <see cref="CharacterItemFlags.Aiming"/>
    /// holds the look in mode 1 — the waist and the chest aim, as with a crossbow or a staff;
    /// <see cref="CharacterItemFlags.EvolveClientTrail"/> marks a melee attack under way.
    /// </summary>
    public ushort WeaponVisual;

    public byte WeaponFlags
    {
        readonly get => (byte)WeaponVisual;
        set => WeaponVisual = (ushort)((WeaponVisual & 0xFF00) | value);
    }

    /// <summary>The low byte of the equipped inventory-1 item's FLAGS; blocking prediction reads it.</summary>
    public ushort ShieldVisual;

    public byte ShieldFlags
    {
        readonly get => (byte)ShieldVisual;
        set => ShieldVisual = (ushort)((ShieldVisual & 0xFF00) | value);
    }

    /// <summary>Свет вложенных моделей предмета: cd+1952/2064, 255 у обычного предмета.</summary>
    public byte WeaponLight
    {
        readonly get => (byte)(WeaponVisual >> 8);
        set => WeaponVisual = (ushort)((WeaponVisual & 0xFF) | (value << 8));
    }

    public byte ShieldLight
    {
        readonly get => (byte)(ShieldVisual >> 8);
        set => ShieldVisual = (ushort)((ShieldVisual & 0xFF) | (value << 8));
    }

    /// <summary>Its ATTACHANGLES, y and z in turns.</summary>
    public float WeaponTurnsY;

    public float WeaponTurnsZ;

    /// <summary>
    /// Its SOUND_ANIM1…4 as world sounds (cd+1960…1966, 1014B050): what an animation's events 1–4
    /// play, the character's dialogue line of that number where there is none.
    /// </summary>
    public ushort WeaponSound1;

    public ushort WeaponSound2;

    public ushort WeaponSound3;

    public ushort WeaponSound4;

    /// <summary>
    /// Its ATTACHMODEL, ATTACHMODEL1, ATTACHMODEL2 as world resources (slots 1–3 of cd+1860,
    /// sent by GC:10132340 with their points): models drawn in the item's matrix — a blade's
    /// DoubleTrail between the points of the item's own skeleton; 0 for none.
    /// </summary>
    public ushort WeaponAttachModel0;

    public ushort WeaponAttachModel1;

    public ushort WeaponAttachModel2;

    /// <summary>The attach points of those models ("point#model"), 255 for none.</summary>
    public byte WeaponAttachPoint0;

    public byte WeaponAttachPoint1;

    public byte WeaponAttachPoint2;

    /// <summary>The model of the shield (inventory 1); 0 for none.</summary>
    public ushort ShieldModel;

    public byte ShieldNode;

    public byte ShieldPoint;

    public float ShieldTurnsY;

    public float ShieldTurnsZ;

    /// <summary>The shield's SOUND_ANIM1…4 (cd+2072…2078): events 11–14.</summary>
    public ushort ShieldSound1;

    public ushort ShieldSound2;

    public ushort ShieldSound3;

    public ushort ShieldSound4;

    /// <summary>The shield's ATTACHMODEL, ATTACHMODEL1, ATTACHMODEL2 (cd+1972) and their points.</summary>
    public ushort ShieldAttachModel0;

    public ushort ShieldAttachModel1;

    public ushort ShieldAttachModel2;

    public byte ShieldAttachPoint0;

    public byte ShieldAttachPoint1;

    public byte ShieldAttachPoint2;

    /// <summary>Действующий текстовый пункт; звук без TEXT не меняет его.</summary>
    public short SubtitleLine;
    public int SubtitleTick;
    public sbyte JawBase;
    public sbyte JawScale;

    public short Health;

    public short MaxHealth;

    public short Mana;

    public short MaxMana;

    /// <summary>Проверенная по поколению цель в конусе прицела (cd+1824), −1 если её нет.</summary>
    public short AimTarget;

    /// <summary>Время непрерывного захвата оружием autoaim, до двух секунд (cd+1844).</summary>
    public float AimLock;

    /// <summary>Точность захвата: lock × 127,5; 255 для близкого промаха или без захвата.</summary>
    public byte AimPrecision;

    /// <summary>Флаги cd+1836: 1 — прицел оружия; 2 — близкий промах, 4 — точный автоприцел при разрешённой помощи.</summary>
    public byte AimFlags;

    /// <summary>Часть тела под прямым лучом: hit code | 0x80; ноль при отсутствии попадания (cd+1837).</summary>
    public byte AimHitCode;

    /// <summary>Радиус захвата с учётом скорости игрока (cd+1840).</summary>
    public float AimRadius;

    /// <summary>Дальность подробного луча: усечённая дистанция/дальность оружия × 1,5 (cd+1760).</summary>
    public ushort AimRange;

    /// <summary>Whether the equipped bow currently uses sniper ammunition.</summary>
    public bool SniperMode;

    /// <summary>Параметры экипированного снайперского лука для общего шага зума.</summary>
    public float SniperZoom1;
    public float SniperZoom2;
    /// <summary>Сервер разрешает зум, когда RPG wait равен нулю и нет подсказки USE.</summary>
    public bool SniperZoomReady;
    /// <summary>Предыдущее состояние кнопки для единственного переключения на нажатие.</summary>
    public ControlButtons ZoomButtons;

    public ushort CutsceneTarget;
    public ushort CutsceneGeneration;
    public byte CutsceneMode;
    /// <summary>Такт начала и биты угла в одном поле дельты: CharacterState использует все128 полей.</summary>
    public ulong CutsceneTiming;
    public int CutsceneTick
    {
        readonly get => unchecked((int)CutsceneTiming);
        set => CutsceneTiming = (CutsceneTiming & 0xFFFFFFFF00000000UL) | unchecked((uint)value);
    }
    /// <summary>GC cd+1156: накопленный угол специальной камеры в оборотах.</summary>
    public float CutsceneAngle
    {
        readonly get => BitConverter.UInt32BitsToSingle((uint)(CutsceneTiming >> 32));
        set => CutsceneTiming = (CutsceneTiming & uint.MaxValue) | ((ulong)BitConverter.SingleToUInt32Bits(value) << 32);
    }

    // Только владельцу; HUD читает подтверждённую копию, а не prediction.
    public uint HudHand0;
    public uint HudHand1;
    public uint HudSlot0;
    public uint HudSlot1;
    public uint HudSlot2;
    public uint HudSlot3;
    public byte HudMode;
    public int HudFlash;
    public int HudCoins;
    /// <summary>Две поверхности индикатора боеприпасов и количество в одной дельта-позиции.</summary>
    public ulong HudWeapon;
    public uint HudSurface
    {
        readonly get => (uint)HudWeapon;
        set => HudWeapon = (HudWeapon & 0xFFFFFFFF00000000UL) | value;
    }
    public ushort HudAmmoOverlay
    {
        readonly get => (ushort)(HudWeapon >> 32);
        set => HudWeapon = (HudWeapon & 0xFFFFFFFFUL) | ((ulong)value << 32);
    }
    public ushort PickupIcon;
    public int PickupTick;
    public ushort PickupDialogue;
    public short PickupLine;
    public int PickupParameter;
    public int FleeTick;
    public int FleeLast;
    public ushort FocusTarget;
    public ushort FocusGeneration;
    public int HudReloadUntil;

    /// <summary>
    /// Whole-character opacity, 0 (unseen) … 255 (whole): the low byte of 0x1018's P0 (GC:10152EE0;
    /// the original keeps its complement at cd+1818 and the camera's spring aims at 255 minus that,
    /// research-carriers.md §F). Levels send 0 and 255; siege data uses 0 to hide a rider.
    /// </summary>
    public byte Opacity;

    /// <summary>
    /// The character's own tick (cd+40), which its animations run by: an NPC's is the world's; a
    /// player's counts its refreshes, never ahead of the world's and at most 64 behind. The owner's
    /// only, as its last refresh left it — the prediction counts on from it; the others count from
    /// the core's offset (<see cref="CharacterStep.ClockOffsetOf"/>), which a tick without a refresh
    /// leaves as it was.
    /// </summary>
    public int Clock;

    /// <summary>
    /// Alive, the own tick it appeared at with a SPAWN_ANIM (cd+1768, 101462A0), 0 otherwise: clients
    /// draw it from the sixth tick after, while the spawn's effect plays. Dead, the own tick its body
    /// goes at (cd+1772, 1014FC80), 0 for one that stays: clients fade it over the last 160 ticks
    /// (1015BB40). One field for the two because the original's values are never read at once.
    /// </summary>
    public int LifeTick;

    /// <summary>The buttons held (cd+504); the owner's only.</summary>
    public ControlButtons Buttons;

    /// <summary>
    /// The move vector of the records (cd+468): forward, left, up in [−1, 1]; the owner's only, so its
    /// prediction starts from the server's as the server's step does (the original took it from the
    /// records it predicted, and missed the first ones).
    /// </summary>
    public Vector3 Move;

    /// <summary>The buttons that may act again (cd+512): jump re-arms when released.</summary>
    public ControlButtons Rearm;

    /// <summary>Bit 0 — not on the ground in the last physics step; bits 1–15 — ticks in the air × 2 (cd+536).</summary>
    public uint Air;

    /// <summary>Physics steps left of swimming after surfacing (cd+2264).</summary>
    public byte SwimTicks;

    /// <summary>Ticks on a ladder, up to 200 (cd+2265).</summary>
    public byte LadderTicks;

    /// <summary>Ticks with the head under a liquid (cd+2266).</summary>
    public ushort Drowning;

    /// <summary>The medium of the feet in the last acceleration (cd+2280).</summary>
    public MediumFlags FeetMedium;

    /// <summary>The medium above the head (cd+2272).</summary>
    public MediumFlags HeadMedium;

    /// <summary>The eye's spring target after a hard landing (cd+896), ≤ 0.</summary>
    public float LandingDip;

    /// <summary>The ticks in the air (the counter of <see cref="Air"/>).</summary>
    public readonly int AirTicks => (int)((Air & 0xFFFE) >> 1);

    /// <summary>The fields only the owner's prediction reads; the others get them zero.</summary>
    public readonly CharacterState ForOthers() => this with
    {
        Clock = 0,
        ServerImpactTick = -1,
        Buttons = ControlButtons.None,
        Move = Vector3.Zero,
        Rearm = ControlButtons.None,
        Air = 0,
        SwimTicks = 0,
        LadderTicks = 0,
        Drowning = 0,
        FeetMedium = MediumFlags.None,
        HeadMedium = MediumFlags.None,
        LandingDip = 0,
        Mana = 0,
        MaxMana = 0,
        AimTarget = -1,
        AimLock = 0,
        AimPrecision = 0,
        AimFlags = 0,
        AimHitCode = 0,
        AimRadius = 0,
        AimRange = 0,
        SniperMode = false,
        SniperZoom1 = 0, SniperZoom2 = 0, SniperZoomReady = false, ZoomButtons = ControlButtons.None,
        HudHand0 = 0, HudHand1 = 0, HudSlot0 = 0, HudSlot1 = 0, HudSlot2 = 0, HudSlot3 = 0,
        HudMode = 0, HudFlash = 0, HudCoins = 0, HudWeapon = 0,
        PickupIcon = 0, PickupTick = 0, PickupDialogue = 0, PickupLine = 0, PickupParameter = 0,
        FleeTick = 0, FleeLast = 0, FocusTarget = 0, FocusGeneration = 0,
        HudReloadUntil = 0,
    };

    /// <summary>The defaults a character starts with (OnCreate, GameClasses.dll 10147440).</summary>
    public static CharacterState Default => new()
    {
        PlayerNumber = -1,
        ServerImpactTick = -1,
        SubtitleLine = -1,
        PickupLine = -1,
        JawBase = -5,
        JawScale = 25,
        Width = 10,
        Height = 28,
        CrouchHeight = 16,
        DeadRadius = 8,
        SpectatorSize = 8,
        SwimHeight = 41,
        SpeedForward = 8,
        SpeedSide = 7,
        SpeedUp = 8,
        SpeedJump = 13,
        MoveScale = 1,
        Zoom = 1,
        FarPlane = 5000,
        CameraStandHead = new Vector3(0, 0, 64),
        CameraCrouchHead = new Vector3(0, 0, 32),
        CameraBehindHead = new Vector3(0, -20, -80),
        CameraShoulder = new Vector3(10, -10, 0),
        CameraFade = 50,
        AnimationTimeScale = 1,
        Health = 1,
        MaxHealth = 1,
        AimTarget = -1,
        AimPrecision = 255,
        AimRange = 500,
        Opacity = 255,
    };
}

/// <summary>
/// What a character's step keeps and no client gets (the rest of the client data): the view the
/// records give, the control angles, counters of the step. The server keeps one for
/// each character; the client's prediction keeps its own and brings it up to what the server
/// confirmed (docs/architecture.md, Р12).
/// </summary>
public record struct CharacterMotion
{
    /// <summary>The effective view (cd+480): x, pitch, yaw — the control angles with assists.</summary>
    public Vector3 Look;

    /// <summary>The control angles (cd+492): what the look records turn.</summary>
    public Vector3 Angles;

    /// <summary>Ticks the camera assist waits after the mouse moved the pitch (cd+516).</summary>
    public byte AssistPause;

    /// <summary>The frame's places of records summed, plus 1 a refresh (cd+24).</summary>
    public float Accumulated;

    /// <summary>Still steps of an NPC; above 4 it sleeps (cd+460).</summary>
    public byte Sleep;

    /// <summary>The selection of the objects around for this refresh (cd+456), −1 for none.</summary>
    public int Selection;

    /// <summary>Where the refresh began (the previous matrix, +232): a jump of 128 from it is a teleport.</summary>
    public Vector3 RefreshStart;

    /// <summary>Stairs the prediction's steps climbed since its camera took them (the eye and body springs take it).</summary>
    public float Climbed;

    /// <summary>The ladder ended under the character while it climbed up: the next exit boosts it.</summary>
    public bool OverLadderTop;

    public static CharacterMotion Default => new() { Selection = -1 };
}
