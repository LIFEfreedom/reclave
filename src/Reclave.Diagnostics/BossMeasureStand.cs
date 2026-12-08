using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Characters;

namespace Reclave.Diagnostics;

/// <summary>Явный ресурсный стенд замера кадра. Это активация арены, а не прохождение уровня.</summary>
internal sealed class BossMeasureStand
{
    private readonly ServerWorld _world;
    private readonly CharacterObject _boss;
    private readonly CharacterObject _player;
    private readonly bool _follow;
    private bool _dragonRoutesStarted;
    private bool _dragonIntroStarted;

    public BossMeasureStand(ServerWorld world)
    {
        _world = world;
        var type = world.WorldName.ToUpperInvariant() switch
        {
            "THE_GUARDIAN" => "DRAGON", "OUTLAND_WASTES" => "DURZU", "VATAR" => "VATAR", "UNDERWORLD_II" => "ZURANA",
            _ => throw new InvalidDataException("--measure-boss требует арену одного из четырёх боссов"),
        };
        _boss = world.Objects.OfType<CharacterObject>().First(c => c.Ai.CoreType == type && !string.Equals(c.Name, "Zurana_Copy", StringComparison.OrdinalIgnoreCase));
        _player = world.Objects.OfType<CharacterObject>().Single(c => c.Index == world.PlayerObjects.First(i => i > 0));
        world.Send(_player.Index, new ObjectMessage(GameMessages.Immortal, 1));
        _boss.Brain.Knowledge.SetRelation(_player, -1);
        _follow = type is "DRAGON" or "DURZU" or "VATAR";
        if (_follow)
        {
            _player.Core.Flags |= CharacterFlags.NoGravity;
            world.Send(_player.Index, new ObjectMessage(GameMessages.Ghost, 1));
        }
        if (type == "ZURANA")
        {
            var lever = world.Objects.OfType<TriggerExtObject>().Single(t => Vector3.DistanceSquared(world.WorldMatrix(t.Index).Translation, new(0, -640, -208)) < 1);
            var at = world.WorldMatrix(_player.Index); at.Translation = new(0, -640, -208); world.Physics.Place(_player.Index, at);
            world.Send(lever.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: _player.Index));
        }
        else
        {
            world.Send(_boss.Index, new ObjectMessage(GameMessages.WaitSpawn, 0));
            world.Send(_boss.Index, new ObjectMessage(GameMessages.AiImpulse, 0));
            if (type == "DRAGON")
            {
                Command("PATHS;sur_ep"); Command("RUNDONE");
            }
            if (type == "DURZU") { world.Send(_boss.Index, new ObjectMessage(GameMessages.AiImpulse, 78)); }
            if (type == "VATAR") { Command("CLEARPOINTS"); Command("TELEPORTTO;tele11"); }
        }
    }

    public bool Active => !_boss.IsWaitingToSpawn && !_boss.IsDead && (_boss.Ai.CoreType switch
    {
        "DRAGON" => _boss.Brain.DragonFlying,
        "ZURANA" => _boss.Brain.ZuranaMode != 0,
        _ => _boss.Brain.Active && !_boss.Brain.ScriptBusy,
    });

    public bool Attacking => _world.Objects.Any(o => o.Owner == _boss.Index && o is DamageObject);

    public void WriteDiagnostics(TextWriter writer)
    {
        _boss.Brain.WriteDiagnostics(writer);
        writer.WriteLine($"measure target: boss={_world.WorldMatrix(_boss.Index).Translation}, player={_world.WorldMatrix(_player.Index).Translation}, valid={AiWorld.Valid(_player)}, enemy={_boss.Brain.Knowledge.Enemy(_player)}, LOS={_boss.Brain.Knowledge.Los(_player)}");
    }

    public void BeforeTick()
    {
        if (_boss.Ai.CoreType == "DRAGON")
        {
            _dragonIntroStarted |= _boss.Brain.DragonFlying;
            if (_dragonIntroStarted && !_dragonRoutesStarted && !_boss.Brain.DragonFlying)
            {
                Command("PATHS;run1;run2;run3;run4;run5;run6;run7;run8;run9;run10;run11"); Command("RUNDONE");
                _dragonRoutesStarted = true;
            }
            // Ручной стенд не запускает всю цепочку вступления, которая снимает затемнение.
            if (_dragonRoutesStarted && _world[ServerWorld.GameObjectIndex] is GameObject game && game.State.Color(_world.Tick) >> 24 != 0)
            { _world.Send(game.Index, new ObjectMessage(GameMessages.Fade, -1)); }
        }
        if (!_follow) { return; }
        // Вступление уровня не должно удерживать стенд в режиме только сценариев.
        AiWorld.Of(_world).ScriptOnly = false;
        var at = _world.WorldMatrix(_boss.Index);
        var forward = HorizontalForward(at);
        at.Translation += _boss.Ai.CoreType switch
        {
            "DRAGON" => forward * 600 - Vector3.UnitZ * 100,
            "DURZU" => forward * 400,
            _ => new Vector3(0, 400, 80),
        };
        if (!_world.Physics.Place(_player.Index, at)) { throw new InvalidDataException("Цель стенда не размещается возле босса"); }
        _boss.Brain.Knowledge.Entry(_player).Set(AiFact.Spotted, true);
    }

    internal static Vector3 HorizontalForward(in Matrix4x4 at)
    {
        var forward = new Vector3(at.M11, at.M12, 0);
        return forward.LengthSquared() > 1e-12f ? Vector3.Normalize(forward) : Vector3.UnitX;
    }

    private void Command(string command) => _world.Send(_boss.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: command));
}
