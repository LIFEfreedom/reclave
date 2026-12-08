using System.Numerics;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    // GC:100A7980 создаёт только Dragon; Flyer — его базовый класс, отдельного AI_TYPE=Flyer нет.
    private bool FlyerCore => Config.CoreType == "DRAGON";
    private Vector3 _flyerSide = Invalid;
    private void FlyerMoveTowards(Vector3 point, float speed)
    {
        if (Devices.LookFree)
        {
            var motion = Position - PreviousPosition;
            if (motion == Vector3.Zero) { motion = point - Position; }
            LookAt(Knowledge.Eye(Owner) + motion * 100);
        }
        var look = Owner.Motion.Look + new Vector3(0, Devices.Pitch, Devices.Yaw);
        Devices.Move(AiFlyerRules.Movement(Position, point, look, speed, FlightSpeedLimit));
    }
    private bool FlyerMoveTo(Vector3 point, float speed)
    {
        if (!Devices.MoveFree) { Idle(); ResetPath(); return false; }
        if (speed == -1) { speed = FlightSpeedLimit; }
        if (speed != _flightSpeed) { ResetPath(); _flightSpeed = speed; }
        // Как у Wraith, новая цель сбрасывает сохранённую скорость после её записи.
        if (point != Invalid && point != Goal) { ResetPath(); Goal = point; }
        if (Goal == Invalid) { Idle(); return false; }
        var steering = AiFlyerRules.MovePoint(Position, PreviousPosition, FlightForward, Goal,
            speed, FlightTurn, Tick, ref _flightTurns, ref _flyerSide);
        // GC:10085160 всегда передаёт -1: заданная скорость влияет на окружность, но не на Move.
        FlyerMoveTowards(steering, -1);
        return true;
    }
}
