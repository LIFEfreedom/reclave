using System.Numerics;
using Reclave.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;

namespace Reclave.XdfDump;

internal static partial class Program
{
    /// <summary>
    /// The data-wide fight pass: one NPC per tick is spawned if necessary, put by the host's
    /// character, damaged, killed when its script makes it immune or friendly, and its drop is
    /// offered to the character. Unit tests and --character exercise the actual swing; this pass
    /// makes every level's death, drop, pickup and replication paths deterministic and bounded.
    /// </summary>
    private sealed class FightCheck
    {
        private readonly ServerWorld _world;
        private readonly int _player;
        private readonly int[] _targets;
        private readonly List<int> _pendingPickups = [];
        private int _next;

        public FightCheck(ServerWorld world, int player)
        {
            _world = world;
            _player = player;
            _targets = world.Objects.OfType<CharacterObject>()
                .Where(character => character.PlayerNumber < 0 && (!character.IsDead || character.IsWaitingToSpawn))
                .Select(character => character.Index)
                .ToArray();
            Ranged = new RangedFightCheck(world, player);
        }

        public RangedFightCheck Ranged { get; }

        public int RequiredTicks => Math.Max(Targets + 20, Ranged.RequiredTicks);

        public void BeforeSimulate() => Ranged.BeforeSimulate();

        public int Targets => _targets.Length;

        public int Killed { get; private set; }

        public int Unavailable { get; private set; }

        public int Dropped { get; private set; }

        public int PickedUp { get; private set; }

        public int Hits { get; private set; }

        public int Blocks { get; private set; }

        public void Step()
        {
            Ranged.AfterSimulate();
            if (_world[_player] is not CharacterObject player)
            {
                return;
            }

            foreach (var pendingIndex in _pendingPickups)
            {
                if (_world[pendingIndex] is not ItemObject { Item: not null } item)
                {
                    continue;
                }

                if (item.Item is RpgPotion
                    && player.Rpg.Attribute("health").Current >= player.Rpg.Attribute("maxhealth").Current)
                {
                    player.Rpg.Attribute("health").Current--;
                }

                if (_world.Send(player.Index, new ObjectMessage(GameMessages.GroundPickup,
                    Sender: item.Index, Data: item.Item)) != 0)
                {
                    PickedUp++;
                }
            }

            _pendingPickups.Clear();
            if (_next >= _targets.Length)
            {
                return;
            }

            var index = _targets[_next++];
            if (_world[index] is not CharacterObject target)
            {
                return;
            }

            if (target.IsWaitingToSpawn)
            {
                _world.Send(index, new ObjectMessage(GameMessages.WaitSpawn));
            }

            if (_world[index] != target || target.IsDead)
            {
                Unavailable++;
                return;
            }

            var playerAt = _world.WorldMatrix(player.Index).Translation;
            _world.Physics.PlaceAt(index, playerAt + new Vector3(40, 0, 0));
            var targetAt = _world.WorldMatrix(index).Translation;
            var beforeHealth = target.State.Health;
            var beforeWait = target.Rpg.Attribute("wait").Current;
            var oldItems = _world.Objects.OfType<ItemObject>().Select(item => item.Index).ToHashSet();
            var damage = new DamageInfo(3000, DamageType.Slash | DamageType.Blockable, 0, 10)
            {
                Point = targetAt + new Vector3(0, 0, target.State.Height),
                Direction = -Vector3.UnitX,
                Force = Vector3.UnitX,
            };
            _world.Send(index, new ObjectMessage(GameMessages.Damage, Sender: player.Index, Data: damage));
            Hits++;
            if (!target.IsDead && target.State.Health == beforeHealth && target.Rpg.Attribute("wait").Current > beforeWait)
            {
                Blocks++;
            }

            // Scripted immunity and team rules may reject the diagnostic hit. The pass still has to
            // cover this NPC's death/drop replication, so it finishes that bounded case directly.
            if (!target.IsDead)
            {
                target.Die(player.Index, DamageType.Slash);
            }

            if (!target.IsDead)
            {
                Unavailable++;
                return;
            }

            Killed++;
            foreach (var item in _world.Objects.OfType<ItemObject>()
                .Where(item => !oldItems.Contains(item.Index) && item.Owner == index && item.Item is not null)
                .ToList())
            {
                Dropped++;
                _pendingPickups.Add(item.Index);
            }
        }

        public string Summary() => Invariant($"fight {Killed}/{Targets} killed, {Unavailable} unavailable, {Dropped} dropped, {PickedUp} picked, {Hits} hits, {Blocks} blocks; ") + Ranged.Summary();
    }

    /// <summary>Прогон оружия из инвентарей уровня через обычные записи управления, без прямого урона.</summary>
    private sealed class RangedFightCheck : IDisposable
    {
        private sealed record WeaponCase(string Weapon, string? Ammo, int Hold, int Loads, int Budget, bool Shield = false);

        private readonly ServerWorld _world;
        private readonly RpgFactory _factory;
        private readonly WeaponCase[] _cases;
        private Vector3 _origin;
        private readonly float _minimumTargetDistance;
        private readonly int _settleTicks;
        private readonly Dictionary<int, ExtModelObject> _effects = [];
        private readonly StandEffects _actors = new();
        private Player? _slot;
        private CharacterObject? _actor;
        private CharacterObject? _target;
        private int _next;
        private int _phase;
        private int _until;
        private int _deadline;
        private int _activationTicks;
        private int _loads;
        private int _health;
        private bool _produced;
        private int _hitsBefore;
        private int _record;

        public RangedFightCheck(ServerWorld world, int player, float minimumTargetDistance = 0, int settleTicks = 25)
        {
            _world = world;
            _minimumTargetDistance = minimumTargetDistance;
            _settleTicks = settleTicks;
            _factory = new RpgFactory(world.Files.RpgTemplates);
            _origin = world[player] is { } own ? world.WorldMatrix(own.Index).Translation + new Vector3(0, 64, 0) : Vector3.Zero;
            var items = world.Objects.OfType<CharacterObject>().SelectMany(character => character.Rpg.Inventories)
                .SelectMany(inventory => inventory.Items).ToArray();
            var ammo = items.OfType<RpgAmmo>().DistinctBy(item => item.Name).OrderBy(item => item.Name, StringComparer.Ordinal).ToArray();
            var cases = new List<WeaponCase>();
            foreach (var weapon in items.OfType<RpgWeapon>().Where(weapon => WeaponClasses.Contains(weapon.ClassName)
                && !KnownUnportedRpgClasses.Contains(weapon.ClassName)).DistinctBy(weapon => weapon.Name).OrderBy(weapon => weapon.Name, StringComparer.Ordinal))
            {
                var linked = ammo.Where(item => weapon.LinkedItemTypes.Contains(item.ItemType)
                    || item.LinkedItemTypes.Contains(weapon.ItemType))
                    .Where(item => !item.Flags.HasFlag(RpgItemFlags.NeedEquippedLink)
                        || item.LinkedItemTypes.Contains(weapon.ItemType)).ToArray();
                if (linked.Length == 0)
                {
                    Add(weapon, null);
                }
                else
                {
                    foreach (var item in linked)
                    {
                        Add(weapon, item);
                    }
                }
            }

            Skipped = world[player] is CharacterObject { IsWaitingForPlace: false } ? 0 : cases.Count;
            _cases = Skipped == 0 ? cases.ToArray() : [];

            void Add(RpgWeapon weapon, RpgAmmo? item)
            {
                var burst = weapon.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
                    && item?.ClassName.Equals("burstammo", StringComparison.OrdinalIgnoreCase) == true;
                var staff = weapon.ClassName.Equals("staffsummon", StringComparison.OrdinalIgnoreCase);
                var bomb = weapon.ClassName.Equals("thresholdsummon", StringComparison.OrdinalIgnoreCase);
                var loads = burst ? Math.Min(3, weapon.MaximumLoadedArrows) : 0;
                cases.Add(new WeaponCase(weapon.Name, item?.Name, 1, loads, Budget(1)));
                if (weapon.ClassName.ToLowerInvariant() is "stafffire" or "staffsummon"
                    && item?.ClassName.Equals("staffsecondary", StringComparison.OrdinalIgnoreCase) == true)
                {
                    cases.Add(new WeaponCase(weapon.Name, item.Name, 1, 0,
                        Budget(1) + weapon.ShieldReloadTime + weapon.ShockwaveDelay, Shield: true));
                }
                if (burst || staff || bomb)
                {
                    var hold = burst ? Math.Max(weapon.QuickShotReleaseTime + 1, weapon.ChargeHold)
                        : staff ? weapon.SummonThreshold + 1 : weapon.LongThrowThreshold + 1;
                    cases.Add(new WeaponCase(weapon.Name, item?.Name, hold, loads, Budget(hold)));
                }

                int Budget(int hold) => 40 + (_settleTicks - 25) + weapon.EquipAnimationMidTime + hold
                    + Math.Max(0, weapon.ReloadTime) * (loads + 1) + weapon.SummonDelay + weapon.SummonDelayTicks;
            }
        }

        public int RequiredTicks => _cases.Sum(item => item.Budget) + 650;
        public int Cases => _cases.Length;
        public int Skipped { get; }
        public int Completed { get; private set; }
        public int Shots { get; private set; }
        public int Hits { get; private set; }
        public int Explosions { get; private set; }
        public int Created { get; private set; }
        public int Removed { get; private set; }
        public int Moves { get; private set; }
        public float FarthestFlight { get; private set; }
        public float LongestFlightTicks { get; private set; }
        public string? Failure { get; private set; }
        public string RemainingEffects => string.Join("; ", _effects.Values.Where(effect => !effect.IsDestroyed)
            .Select(effect => Invariant($"{effect.ClassName}/{effect.Index}, duration {effect.DurationTicks}, age {_world.Tick - effect.Core.AnimationTick}, weapon {effect.Passport?.Weapon?.Name}")));

        public void BeforeSimulate()
        {
            if (_next >= _cases.Length || Failure is not null)
            {
                return;
            }

            var item = _cases[_next];
            if (_actor is null)
            {
                _slot = _world.AddPlayer(int.MaxValue);
                var actorKeys = new RegistryNode("ranged_actor", "");
                actorKeys.SetValue("CLASSNAME", "template_paladin");
                actorKeys.SetValue("ORIGIN", Invariant($"{_origin.X},{_origin.Y},{_origin.Z}"));
                actorKeys.SetValue("PHYS_GHOST", "1");
                actorKeys.SetValue("PHYS_NOGRAVITY", "1");
                var rpg = new RegistryNode("RPGOBJECT", "char");
                foreach (var skill in new[] { "unarmed", "sword", "axe", "hammer", "crossbow", "bow", "dagger", "magic", "summon", "bomb" })
                {
                    rpg.SetValue("SKILL_" + skill, "1");
                }

                actorKeys.Add(rpg);
                _actor = _world[_world.Create(actorKeys, parameters: [_slot.Slot])] as CharacterObject;
                var targetKeys = new RegistryNode("ranged_target", "");
                targetKeys.SetValue("CLASSNAME", "Character");
                targetKeys.SetValue("MODEL", "players\\knight\\knight");
                targetKeys.SetValue("PHYS_GHOST", "1");
                targetKeys.SetValue("PHYS_NOGRAVITY", "1");
                targetKeys.SetValue("PHYS_WIDTH", "13");
                targetKeys.SetValue("PHYS_HEIGHT", "28");
                targetKeys.SetValue("AI_ACTIVATED", "1");
                foreach (var material in new[] { "SKIN", "CLOTH", "LEATHER", "CHAIN", "PLATE", "OTHER" })
                {
                    targetKeys.SetValue("PROTECTION_FACTOR_" + material, "0, All=0");
                }

                _target = _world[_world.Create(targetKeys, Matrix4x4.CreateTranslation(_origin + new Vector3(128, 0, 0)))] as CharacterObject;
                if (_actor is null || _target is null || _factory.Create(item.Weapon) is not RpgWeapon weapon)
                {
                    Failure = "could not create ranged fight actors or " + item.Weapon;
                    return;
                }

                _world.SetPlayerObject(_slot.Slot, _actor.Index);
                _actors.Add(_actor);
                var idle = ControlRecord.Buttons(ControlButtons.None);
                idle.Time = 1;
                idle.Number = (ushort)_record++;
                _slot.Receive(idle);
                _world.Send(_actor.Index, new ObjectMessage(GameMessages.Immortal, 1));
                _world.Send(_actor.Index, new ObjectMessage(GameMessages.Flight, 1));
                _world.Send(_target.Index, new ObjectMessage(GameMessages.SetTeam, _actor.Team + 1));
                _world.Send(_target.Index, new ObjectMessage(GameMessages.Immortal, 0));
                // Волны выбирают PhysObject; ghost оставлен только для безопасного размещения стенда.
                var targetPhysics = _target.Core.Physics;
                targetPhysics.Collision |= CollisionFlags.PhysObject;
                _world.Physics.SetPhysics(_target.Index, targetPhysics);
                foreach (var old in _actor.Rpg.Inventories.SelectMany(inventory => inventory.Items).ToArray())
                {
                    _actor.Rpg.RemoveItem(old);
                }

                _actor.Rpg.GiveItem(weapon);
                if (item.Ammo is { } name && _factory.Create(name) is RpgAmmo ammo)
                {
                    _actor.Rpg.GiveItem(ammo);
                    _actor.Rpg.Select(1, ammo.ItemType, forced: true);
                }

                if (!_actor.Rpg.Select(0, weapon.ItemType, forced: true))
                {
                    Failure = Invariant($"cannot select {weapon.Name}, type {weapon.ItemType}, flags {weapon.Flags}");
                }
                _actor.Rpg.Attribute("maxmana").Current = _actor.Rpg.Attribute("mana").Current = 10000;
                _target.Rpg.Attribute("maxhealth").Current = _target.Rpg.Attribute("health").Current = 20000;
                _target.State.Health = 20000;
                _health = 20000;
                _activationTicks = 0;
                _deadline = _world.Tick + item.Budget;
                _phase = _loads = 0;
                _produced = false;
                _hitsBefore = Hits;
            }

            // Проверка маршрута оружия задаёт клиентский ввод; сценарный захват
            // стендового игрока проверяется отдельно в ai-check --combat.
            if (!_actor.UsesClientControlFrames)
            { _world.Send(_actor.Index, new ObjectMessage(GameMessages.AiControl, 0)); }
            // Камера уровня тоже перехватывает ввод стендового игрока (Csd01).
            if (_actor.CutsceneStartTick >= 0
                || (_actor.Core.Flags & Reclave.Game.Characters.CharacterFlags.CutsceneCamera) != 0)
            { _world.Send(_actor.Index, new ObjectMessage(GameMessages.CutsceneCamera)); }
            var equipped = _actor.Rpg.Inventories[0].Equipped as RpgWeapon;
            var secondary = _actor.Rpg.Inventories[1];
            if (equipped is not null && item.Ammo is { } selectedAmmo && secondary.Equipped?.Name != selectedAmmo
                && secondary.Items.FirstOrDefault(ammo => ammo.Name == selectedAmmo) is { } wanted)
            {
                _actor.Rpg.Select(1, wanted.ItemType, forced: true);
            }
            var distance = equipped?.ClassName.Equals("spheredamage", StringComparison.OrdinalIgnoreCase) == true
                ? WeaponStand.ContactDistance(_target!.Core.Physics, equipped.SphereRadius) : Math.Max(_minimumTargetDistance, Math.Max(128, (equipped?.StartOffset ?? 0) + 64));
            // Мгновенный луч летит от головы горизонтально; низкая цель у ног его не пересекает.
            var targetHeight = equipped?.ClassName.Equals("spheredamage", StringComparison.OrdinalIgnoreCase) == true
                ? 0 : _actor.State.CameraStandHead.Z - _target!.Core.Physics.OffsetZ;
            var muzzle = _actor.State.CameraStandHead + new Vector3(equipped?.StartOffset ?? 0, 0, 0);
            var muzzleRadius = equipped?.ClassName.Equals("thresholdsummon", StringComparison.OrdinalIgnoreCase) == true
                ? WeaponStand.BombRadius(_world.Templates, (secondary.Equipped as RpgAmmo)?.Spawn ?? equipped.Spawn) : 0;
            // Подъём контактного случая не меняет исходную точку остальных случаев.
            var standOrigin = _origin + (equipped?.ClassName.Equals("spheredamage", StringComparison.OrdinalIgnoreCase) == true
                ? Vector3.UnitZ * (equipped.SphereRadius + 16) : Vector3.Zero);
            if (WeaponStand.Place(_world.Physics, _actor.Index, _target!.IsDead ? -1 : _target.Index, standOrigin, distance, targetHeight, muzzle, muzzleRadius) is not { } stand)
            {
                Failure = Invariant($"{item.Weapon}: no free stand around {_origin} for distance {distance}");
                return;
            }

            if (stand != standOrigin)
            {
                _origin += stand - standOrigin;
                Moves++;
            }

            var buttons = ControlButtons.None;
            switch (_phase)
            {
                case 0 when _actor.Rpg.Attribute("wait").Current == 0 && equipped is not null
                    && (item.Ammo is null || secondary.Equipped?.Name == item.Ammo):
                    // Масштаб времени и режим лука устанавливаются при фактическом Equip,
                    // поэтому длительность берётся после переключения инвентаря.
                    if (_actor.State.SniperMode)
                    {
                        var animation = Reclave.Game.Characters.AnimationReferences.Parse(_world.Resources, equipped.BowAnimation("RAISECHARGE", false));
                        if (_actor.Animations.Find(animation) is { } sequence)
                        { _activationTicks = Math.Max(1, (int)(sequence.Duration * TickTime.PerSecond / Math.Max(0.01f, _actor.State.AnimationTimeScale))); }
                        _deadline = Math.Max(_deadline, _world.Tick + item.Budget + _activationTicks);
                    }
                    if (item.Shield && _loads == 0)
                    {
                        buttons = ControlButtons.Attack2;
                        _loads = 1;
                        _phase = 4;
                    }
                    else if (_loads < item.Loads)
                    {
                        buttons = ControlButtons.Attack2;
                        _loads++;
                        _phase = 1;
                    }
                    else
                    {
                        buttons = ControlButtons.Attack;
                        _until = _world.Tick + item.Hold;
                        _phase = 2;
                    }

                    break;
                case 4:
                    buttons = ControlButtons.Attack2;
                    if (_actor.Rpg.Attribute("wait").Current == 0)
                    {
                        buttons |= ControlButtons.Attack;
                        _until = _world.Tick + item.Hold;
                        _phase = 2;
                    }

                    break;
                case 1:
                    _phase = 0;
                    break;
                case 2 when _world.Tick < _until:
                    buttons = ControlButtons.Attack;
                    break;
                case 2:
                    _phase = 3;
                    // У снайперского лука подъём, зарядка пустого магазина и полёт идут последовательно.
                    _until = _world.Tick + Math.Max(Math.Max(equipped?.SummonDelay ?? 0, equipped?.SummonDelayTicks ?? 0),
                        item.Shield ? equipped?.ShockwaveDelay ?? 0 : 0) + _settleTicks + _activationTicks
                        + (_actor.State.SniperMode ? Math.Max(0, equipped?.ReloadTime ?? 0) : 0);
                    break;
                case 3 when _world.Tick >= _until:
                    if (!_produced && Hits == _hitsBefore)
                    {
                        var ammo = _actor.Rpg.Inventories[1].Equipped as RpgAmmo;
                        Failure = Invariant($"{item.Weapon}/{item.Ammo} hold {item.Hold}: neither effect nor damage; loaded {ammo?.Loaded}, items {ammo?.NumItems}, wait {_actor.Rpg.Attribute("wait").Current}, buttons {_actor.State.Buttons}, waiting {_actor.IsWaitingForPlace}, dead {_actor.IsDead}, clientInput {_actor.UsesClientControlFrames}, capture {_actor.Core.Flags & Reclave.Game.Characters.CharacterFlags.AiControlled}, sniper {_actor.State.SniperMode}, animation {_actor.Core.Anim2}; actor {_world.WorldMatrix(_actor.Index).Translation}, target {_world.WorldMatrix(_target.Index).Translation}, target health {_target.State.Health}, damage {equipped?.Damage}, skill {_actor.Rpg.Skill(equipped?.Skill ?? "unarmed")}");
                    }

                    FinishCase();
                    return;
            }

            if (item.Shield && _phase is 2 or 3 or 4)
            {
                buttons |= ControlButtons.Attack2;
            }

            if (_world.Tick > _deadline)
            {
                Failure = item.Weapon + " timed out";
                return;
            }

            var record = ControlRecord.Buttons(buttons);
            record.Time = ControlQueue.FrameMs;
            record.Number = (ushort)_record++;
            _slot!.Receive(record);
        }

        public void AfterSimulate()
        {
            // Проверяем бросок оружия, а не Bomb-фазу взрыва на поверхности (у неё нет паспорта).
            if (_world.Objects.OfType<BouncerObject>().FirstOrDefault(obj => obj.ClassName.Equals("bomb", StringComparison.OrdinalIgnoreCase)
                && obj.Passport is not null && !obj.IsStopped && obj.Core.Physics.Primitive == PrimitiveType.None) is { } failedBomb)
            {
                Failure ??= Invariant($"bomb {failedBomb.Index} has no physics; position {_world.WorldMatrix(failedBomb.Index).Translation}, velocity {failedBomb.Core.Velocity}, owner {failedBomb.Owner}; test actor {_actor?.Index}, origin {_origin}, weapon {_cases.ElementAtOrDefault(_next)?.Weapon}");
            }

            if (_actor is not null && _world.Objects.Any(obj => obj.OwnerReference == _world.Reference(_actor.Index)))
            {
                _produced = true;
            }

            if (_target is not null && _target.State.Health < _health)
            {
                Hits++;
                _health = _target.State.Health;
            }

            foreach (var (guid, effect) in _effects.ToArray())
            {
                if (_world.Resolve(new ObjectReference(effect.Index, effect.Generation)) < 0)
                {
                    _effects.Remove(guid);
                    Removed++;
                }
            }

            foreach (var effect in _world.Objects.OfType<ExtModelObject>())
            {
                if (effect is ProjectileObject { IsStopped: false } && _actor is not null
                    && effect.OwnerReference == _world.Reference(_actor.Index))
                {
                    FarthestFlight = Math.Max(FarthestFlight, Vector3.Distance(_world.WorldMatrix(effect.Index).Translation, _origin));
                    LongestFlightTicks = Math.Max(LongestFlightTicks, _world.Tick - effect.Core.AnimationTick);
                }

                // Взрывы и эффекты атаки могут не иметь паспорта, но сохраняют владельца с поколением.
                if (_actors.Owns(effect) && _effects.TryAdd(effect.Guid, effect))
                {
                    Created++;
                    Shots += effect is ProjectileObject ? 1 : 0;
                    Explosions += effect is ExplosionObject ? 1 : 0;
                }

                var lifetime = effect.DurationTicks >= 0 ? effect.DurationTicks
                    : effect is BurstArrowObject ? 400 : effect is InstantObject ? 0 : -1;
                if (lifetime >= 0 && _world.Tick - effect.Core.AnimationTick > lifetime + effect.DestroyDelayTicks + 2)
                {
                    Failure ??= Invariant($"{effect.ClassName} {effect.Guid} outlived {lifetime} + {effect.DestroyDelayTicks} ticks");
                }
            }
        }

        public string Summary() => Invariant($"ranged {Completed}/{Cases} cases, {Skipped} without player placement, {Shots} shots, {Hits} hits, {Explosions} explosions, {Created} effects created, {Removed} removed, {Moves} stand moves");

        private void FinishCase()
        {
            Dispose();
            _next++;
            Completed++;
        }

        public void Dispose()
        {
            if (_actor is not null) _world.Destroy(_actor.Index);
            if (_target is not null) _world.Destroy(_target.Index);
            if (_slot is not null) _world.RemovePlayer(_slot);
            _actor = _target = null;
            _slot = null;
        }
    }
}
