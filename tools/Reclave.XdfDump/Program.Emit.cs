using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int EmitRider(ServerWorld world) => world.PlayerObjects.FirstOrDefault(index =>
        index > 0 && world[index] is CharacterObject);

    /// <summary>One bounded pulse of every level emitter, used by both chain checks.</summary>
    private sealed class EmitCheck
    {
        private readonly ServerWorld _world;
        private readonly ObjectReference[] _targets;
        private readonly ObjectReference[] _sieges;
        private int _rider;
        private int _next;
        private int _nextSiege;
        private int _siegePhase;
        private int _siegeDeadline;
        private int _shotsBefore;
        private string? _mountFailure;

        public EmitCheck(ServerWorld world, int rider)
        {
            _world = world;
            _rider = rider;
            _targets = world.Objects.OfType<EmitterObject>().Select(emitter => world.Reference(emitter.Index)).ToArray();
            _sieges = world.Objects.OfType<SiegeObject>().Select(siege => world.Reference(siege.Index)).ToArray();
            if (world[rider] is CharacterObject)
            {
                world.Send(rider, new ObjectMessage(GameMessages.WaitSpawn));
                world.Send(rider, new ObjectMessage(GameMessages.Immortal, 1));
            }
        }

        public int Targets => _targets.Length;

        public int Pulsed { get; private set; }

        public int Emitted { get; private set; }

        public int Empty { get; private set; }

        public int SiegeTargets => _sieges.Length;

        public int SiegeFired { get; private set; }

        public int SiegeFailed { get; private set; }

        public int SiegeMissingEmitter { get; private set; }

        public int SiegeMountFailed { get; private set; }

        public int SiegeTimedOut { get; private set; }

        public int RequiredTicks => 20 + _sieges.Sum(reference => _world[_world.Resolve(reference)] is SiegeObject siege
            ? Math.Max(0, siege.State.SiegeChargeDuration) + Math.Max(1, siege.State.SiegeReleaseDuration) + 8 : 8);

        public string? Failure => SiegeFailed > 0 || _nextSiege != _sieges.Length
            ? Summary() + (_mountFailure is null ? "" : "; " + _mountFailure) : null;

        public void BeforeSimulate()
        {
            StepSiege();
        }

        public void AfterSimulate()
        {
            if (_nextSiege < _sieges.Length)
            {
                return;
            }

            while (_next < _targets.Length)
            {
                var index = _world.Resolve(_targets[_next++]);
                if (_world[index] is not EmitterObject emitter)
                {
                    Empty++;
                    continue;
                }

                var before = emitter.TotalEmitted;
                _world.Send(index, new ObjectMessage(ObjectMessages.Impulse, Sender: index));
                var created = emitter.TotalEmitted - before;
                Pulsed++;
                Emitted += created;
                Empty += created == 0 ? 1 : 0;
            }
        }

        public string Summary() => Invariant($"emit {Pulsed}/{Targets} pulsed, {Emitted} created, {Empty} empty; siege {SiegeFired}/{SiegeTargets} fired, {SiegeFailed} failed ({SiegeMissingEmitter} emitter, {SiegeMountFailed} mount, {SiegeTimedOut} timeout)");

        private void StepSiege()
        {
            if (_nextSiege >= _sieges.Length)
            {
                return;
            }

            if (_world[_rider] is not CharacterObject)
            {
                _rider = EmitRider(_world);
            }

            if (_world[_rider] is not CharacterObject rider)
            {
                var remaining = _sieges.Length - _nextSiege;
                _mountFailure ??= "no current player character";
                SiegeMountFailed += remaining;
                SiegeFailed += remaining;
                _nextSiege = _sieges.Length;
                return;
            }

            var index = _world.Resolve(_sieges[_nextSiege]);
            if (_world[index] is not SiegeObject siege)
            {
                SiegeMissingEmitter++;
                FinishSiege(rider, index, failed: true);
                return;
            }

            switch (_siegePhase)
            {
                case 0:
                    _shotsBefore = ShotCount();
                    _world.Send(index, new ObjectMessage(GameMessages.WaitSpawn, Sender: rider.Index));
                    if (_world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, index)) == 0)
                    {
                        _mountFailure ??= Invariant($"rider {rider.Index}: dead {rider.IsDead}, waitspawn {rider.IsWaitingToSpawn}, waiting-place {rider.IsWaitingForPlace}, flags {rider.Core.Flags}; siege rider {siege.Rider}");
                        SiegeMountFailed++;
                        FinishSiege(rider, index, failed: true);
                        return;
                    }

                    ControlSiege(index, rider.Index, ControlRecord.Look(0, 256, 512));
                    ControlSiege(index, rider.Index, ControlRecord.Buttons(ControlButtons.Attack));
                    _siegeDeadline = _world.Tick + Math.Max(0, siege.State.SiegeChargeDuration)
                        + Math.Max(1, siege.State.SiegeReleaseDuration) + 5;
                    _siegePhase = 1;
                    break;
                case 1:
                    // AutoCharge ждёт нажатия после зарядки; короткий отпуск оставлял машину в фазе 1.
                    ControlSiege(index, rider.Index, ControlRecord.Buttons(siege.State.SiegePhase == 1
                        ? ControlButtons.Attack : ControlButtons.None));
                    if (siege.State.SiegePhase != 1) { _siegePhase = 2; }
                    else if (_world.Tick >= _siegeDeadline) { SiegeTimedOut++; FinishSiege(rider, index, failed: true); }
                    break;
                default:
                    if (ShotCount() > _shotsBefore)
                    {
                        FinishSiege(rider, index, failed: false);
                    }
                    else if (_world.Tick >= _siegeDeadline)
                    {
                        if (_world[siege.Emitter] is EmitterObject)
                        {
                            SiegeTimedOut++;
                        }
                        else
                        {
                            SiegeMissingEmitter++;
                        }

                        FinishSiege(rider, index, failed: true);
                    }

                    break;
            }
        }

        private void FinishSiege(CharacterObject rider, int siege, bool failed)
        {
            if (failed)
            {
                SiegeFailed++;
            }
            else
            {
                SiegeFired++;
            }

            ControlSiege(siege, rider.Index, ControlRecord.Buttons(ControlButtons.Attack2));
            _nextSiege++;
            _siegePhase = 0;
        }

        private void ControlSiege(int siege, int rider, in ControlRecord record) =>
            _world.Send(siege, new ObjectMessage(GameMessages.SiegeControl, Sender: rider, Data: record));

        private int ShotCount() => _targets.Sum(reference =>
            _world[_world.Resolve(reference)] is EmitterObject emitter ? emitter.TotalEmitted : 0);
    }
}
