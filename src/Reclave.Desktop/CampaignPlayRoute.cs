using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server.Navigation;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server.Navigation;

namespace Reclave.Desktop;

/// <summary>Диагностический клиентский ввод: читает реплику и пишет только ControlInput.</summary>
internal sealed class CampaignPlayRoute(string[] step) : IDisposable
{
    private NavigationWorld? _navigation;
    private PathRequest? _request;
    private PathFollow? _follow;
    private int _world = -1, _lastTick = -1, _startedTick = -1;
    private bool _equipped, _seen;
    private short _lastHealth = -1;
    private double _started = -1;
    private Vector3 _goal = new(float.MaxValue);
    private CampaignPlayRoute? _survivalFight;
    private CampaignPlayRoute? _survivalWalk;
    private Vector3? _survivalLastPosition;
    private int _survivalTarget = -1;
    private ushort _survivalGeneration;
    private Vector3 _fightLastPosition;
    private int _fightStuck;
    public int? FightTarget => step[1] == "fight" ? int.Parse(step[2], CultureInfo.InvariantCulture) : null;
    public int? HudLine => step[1] == "await-hud" ? int.Parse(step[2], CultureInfo.InvariantCulture) : null;

    public static bool CheckpointHudVisible(ClientWorld world, int line)
    {
        if (world[world.PlayerObject] is not { } actor || actor.State.Length < Unsafe.SizeOf<CharacterState>()) { return false; }
        var state = MemoryMarshal.Read<CharacterState>(actor.State);
        var age = (world.ServerTick + world.Fraction - state.PickupTick) * 0.05f;
        return state.PickupLine == line && world.Resources.NameOf(state.PickupDialogue).Equals("DLG:checkpoint", StringComparison.OrdinalIgnoreCase)
            && world.TryGetCamera(out var camera) && SubtitlePresentation.Select(world, camera.Matrix.Translation) is { Speaker: var speaker, Parameter: not null } && speaker == actor.Index
            && age is >= 0 and < 3.5f
            && CutscenePresentation.State(world).Color(world.ServerTick + world.Fraction) >> 24 < 128;
    }

    public bool Update(ClientWorld world, ControlInput input, double now, int phase, int client)
    {
        if (_started < 0) { _started = now; }
        if (now - _started > (step[1] == "survive" ? 600 : 90)) { throw new InvalidDataException("Клиентский игровой маршрут превысил срок ожидания."); }
        if (phase != 2) { input.ReleaseAll(); input.SetMove(Vector3.Zero); return true; }
        if (world[world.PlayerObject] is not { } actor || actor.State.Length < Unsafe.SizeOf<CharacterState>()) { return false; }
        if (step[1] == "survive")
        {
            if (MemoryMarshal.Read<CharacterState>(actor.State).Health <= 0 || (actor.Core.Flags & CharacterFlags.Spectator) != 0)
            { input.ReleaseAll(); input.SetMove(Vector3.Zero); return false; }
            var target = Enumerable.Range(1, WorldLimits.Objects - 1).Select(i => world[i])
                .Where(o => o is not null && o.Class is CharacterClient && o.State.Length >= Unsafe.SizeOf<CharacterState>()
                    && MemoryMarshal.Read<CharacterState>(o.State) is { PlayerNumber: < 0, Health: > 0 }
                    && (o.Core.Flags & (CharacterFlags.Spectator | CharacterFlags.WaitSpawn)) == 0)
                .MinBy(o => Vector3.DistanceSquared(o!.CoreMatrix.Translation, actor.CoreMatrix.Translation));
            if (target is null)
            {
                // Выход цели из PVS не означает смерть: идём к последней видимой позиции.
                if (_survivalLastPosition is { } last)
                {
                    _survivalWalk ??= new CampaignPlayRoute(["2", "walk", last.X.ToString(CultureInfo.InvariantCulture), last.Y.ToString(CultureInfo.InvariantCulture), last.Z.ToString(CultureInfo.InvariantCulture)]);
                    _survivalWalk.Update(world, input, now, phase, client);
                }
                else { input.ReleaseAll(); input.SetMove(Vector3.Zero); }
                return false;
            }
            _survivalWalk?.Dispose(); _survivalWalk = null;
            _survivalLastPosition = target.CoreMatrix.Translation;
            if (_survivalTarget != target.Index || _survivalGeneration != target.Generation)
            {
                _survivalFight?.Dispose(); _survivalTarget = target.Index; _survivalGeneration = target.Generation;
                _survivalFight = new CampaignPlayRoute(["2", "fight", target.Index.ToString(CultureInfo.InvariantCulture), step[2]]);
                Console.WriteLine($"Client survival target: client={client}, tick={world.ServerTick}, target={target.Index}/{target.Generation}.");
            }
            _survivalFight!.Update(world, input, now, phase, client);
            var actorState = MemoryMarshal.Read<CharacterState>(actor.State);
            if (actorState.Health < actorState.MaxHealth / 2 && world.ServerTick % 20 == 0)
            { input.ActivateItem(now, "0x106"); }
            return false;
        }
        if (_world < 0) { _world = world.WorldNumber; _startedTick = world.ServerTick; }
        if (_world != world.WorldNumber) { throw new InvalidDataException("Мир изменился до завершения клиентского управления."); }
        var state = MemoryMarshal.Read<CharacterState>(actor.State);
        if (state.Health <= 0) { throw new InvalidDataException("Герой погиб во время клиентского маршрута."); }
        var position = world.Prediction.Core.Position;
        if (step[1] == "await-hud")
        {
            input.ReleaseAll(); input.SetMove(Vector3.Zero);
            var ready = CheckpointHudVisible(world, HudLine!.Value);
            if (!ready && world.ServerTick != _lastTick && world.ServerTick % 10 == 0)
            {
                world.TryGetCamera(out var hudCamera);
                var caption = SubtitlePresentation.Select(world, hudCamera.Matrix.Translation);
                Console.WriteLine(FormattableString.Invariant($"Client play HUD wait: client={client}, tick={world.ServerTick}, line={state.PickupLine}, age={(world.ServerTick + world.Fraction - state.PickupTick) * 0.05f}, fade={CutscenePresentation.State(world).Color(world.ServerTick + world.Fraction):X8}, eye={hudCamera.Matrix.Translation}, actor={actor.CoreMatrix.Translation}, caption={caption?.Speaker}/{caption?.Parameter}/{caption?.Item.Text}."));
                _lastTick = world.ServerTick;
            }
            if (ready) { Console.WriteLine($"Client play visible HUD: client={client}, tick={world.ServerTick}, line={state.PickupLine}."); }
            return ready;
        }
        if (step[1] == "await-model")
        {
            var ready = world[int.Parse(step[2], CultureInfo.InvariantCulture)] is { Core.Model0: > 0 };
            input.ReleaseAll(); input.SetMove(Vector3.Zero);
            if (ready) { Console.WriteLine($"Client play model ready: client={client}, tick={world.ServerTick}, object={step[2]}."); }
            return ready;
        }
        if (world.ServerTick == _lastTick) { return false; }
        _lastTick = world.ServerTick;
        input.ReleaseAll();
        if (step[1] == "fight")
        {
            var ranged = int.Parse(step[3], CultureInfo.InvariantCulture) >= 16;
            if (!_equipped) { _equipped = input.Command(now, ControlCommands.Weapon, [byte.Parse(step[3], CultureInfo.InvariantCulture)]); }
            var target = world[int.Parse(step[2], CultureInfo.InvariantCulture)];
            if (target is null || target.State.Length < Unsafe.SizeOf<CharacterState>())
            { input.SetMove(Vector3.Zero); return _seen; }
            _seen = true;
            var health = MemoryMarshal.Read<CharacterState>(target.State).Health;
            if (health != _lastHealth)
            { Console.WriteLine($"Client play target health: client={client}, tick={world.ServerTick}, target={target.Index}, health={health}."); _lastHealth = health; }
            if (health <= 0) { input.SetMove(Vector3.Zero); Console.WriteLine($"Client play kill seen: client={client}, tick={world.ServerTick}, target={target.Index}, health={health}."); return true; }
            var delta = target.CoreMatrix.Translation - position;
            _fightStuck = Vector3.DistanceSquared(position, _fightLastPosition) < 0.25f ? _fightStuck + 1 : 0;
            _fightLastPosition = position;
            if (delta.Length() > 96)
            {
                var next = WalkNext(world, actor.Index, position, target.CoreMatrix.Translation);
                var valid = next.Position != new Vector3(float.MaxValue);
                if (ranged)
                {
                    Aim(world, input, world.Physics.Bounds(target.Index).Center - (position + state.CameraStandHead), true);
                    var movement = valid && !next.Arrival ? next.Position - position : Vector3.Zero;
                    movement.Z = 0;
                    if (movement.LengthSquared() > 0 && world.TryGetCamera(out var movingCamera))
                    { movement = Vector3.TransformNormal(Vector3.Normalize(movement), Matrix4x4.CreateRotationZ(EngineAngles.FromMatrix(movingCamera.Matrix).Z * MathF.Tau)); }
                    input.SetMove(movement);
                }
                else
                {
                    if (valid) { Aim(world, input, next.Position - position); }
                    input.SetMove(valid && !next.Arrival ? Vector3.UnitX : Vector3.Zero);
                }
                if (next.Code == 2) { input.Press(ControlButtons.Jump); }
                else if ((next.Flags & 1) != 0) { input.Press(ControlButtons.Crouch); }
            }
            else
            {
                Aim(world, input, ranged ? world.Physics.Bounds(target.Index).Center - (position + state.CameraStandHead) : delta, ranged);
                input.SetMove(new Vector2(delta.X, delta.Y).Length() > 34 ? Vector3.UnitX : Vector3.Zero);
            }
            if ((world.ServerTick - _startedTick) % 8 == 0) { input.Press(ControlButtons.Attack); }
            if (_fightStuck > 8 && delta.Length() > 34 && _fightStuck % 12 == 0) { input.Press(ControlButtons.Jump); }
            if ((world.ServerTick - _startedTick) % 20 == 0)
            { Console.WriteLine(FormattableString.Invariant($"Client play fight: client={client}, tick={world.ServerTick}, actor={actor.Index}, position={position}, health={state.Health}, target={target.Index}, targetHealth={health}, delta={delta}, pending={world.Controls.Count}.")); }
            return false;
        }
        var destination = new Vector3(float.Parse(step[2], CultureInfo.InvariantCulture), float.Parse(step[3], CultureInfo.InvariantCulture), float.Parse(step[4], CultureInfo.InvariantCulture));
        var point = WalkNext(world, actor.Index, position, destination);
        var validPoint = point.Position != new Vector3(float.MaxValue);
        if (validPoint) { Aim(world, input, point.Position - position); }
        input.SetMove(validPoint && !point.Arrival ? Vector3.UnitX : Vector3.Zero);
        if (point.Code == 2) { input.Press(ControlButtons.Jump); }
        else if ((point.Flags & 1) != 0) { input.Press(ControlButtons.Crouch); }
        if ((world.ServerTick - _startedTick) % 10 == 0 || point.Arrival)
        { Console.WriteLine(FormattableString.Invariant($"Client play walk: client={client}, tick={world.ServerTick}, position={position}, nav={_request!.State}, next={point.Position}, arrival={point.Arrival}, health={state.Health}.")); }
        return point.Arrival;
    }

    private NextPathPoint WalkNext(ClientWorld world, int actor, Vector3 position, Vector3 target)
    {
        if (_navigation is null)
        {
            var file = world.Files!.GetWorld(world.WorldName)!;
            _navigation = new NavigationWorld(file.NavigationGrid ?? throw new InvalidDataException("Нет исходной сетки навигации."), file.NavigationGraph);
        }
        if (_request is null || Vector3.DistanceSquared(target, _goal) > 4096)
        {
            _follow?.Dispose(); _follow = null; _request?.Dispose();
            _request = new PathRequest(new PathfindingWorld(_navigation), actor);
            _goal = target;
            _request.New(_navigation.Queries.Snap(position, 8, 1), _navigation.Queries.Snap(target, 8, 1));
            Console.WriteLine(FormattableString.Invariant($"Client play path: actor={actor}, tick={world.ServerTick}, position={position}, target={target}, goal={_request.Goal}."));
        }
        _navigation.Tick = world.ServerTick;
        if (_request.State is 1 or 2) { _request.Update(); }
        if (_follow is null && _request.State == 3) { _follow = _request.Follow(); }
        return _follow?.Next(position) ?? new NextPathPoint(0, 0, false, new Vector3(float.MaxValue));
    }

    private static void Aim(ClientWorld world, ControlInput input, Vector3 delta, bool pitch = false)
    {
        if (world.ServerTick % 2 != 0 || !world.TryGetCamera(out var camera)) { return; }
        var look = EngineAngles.FromMatrix(camera.Matrix).Z;
        var desired = -EngineAngles.Turns(delta.X, delta.Y);
        var turn = desired - look;
        turn -= MathF.Floor(turn + 0.5f);
        var vertical = pitch ? (float)(Math.Atan2(delta.Z, new Vector2(delta.X, delta.Y).Length()) / Math.Tau) - EngineAngles.FromMatrix(camera.Matrix).Y : 0;
        input.Look(turn / input.MouseSpeedX, -vertical / input.MouseSpeedY);
    }

    public void Dispose() { _survivalWalk?.Dispose(); _survivalFight?.Dispose(); _follow?.Dispose(); _request?.Dispose(); }
}
