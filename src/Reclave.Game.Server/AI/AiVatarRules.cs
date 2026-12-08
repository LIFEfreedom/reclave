namespace Reclave.Game.Server.AI;

internal static class AiVatarRules
{
    // GC:100728E0/10072C70: интервал, а не абсолютный такт мира.
    internal static int TeleportInterval(int minimum, int spread, double fraction)
        => minimum + (int)(fraction * spread);

    // GC:10073E80/10073F80: ближняя ветка строго до190; rand()%3 не заменяется округлением.
    internal static int WeaponType(double distanceSquared, int draw, int wait, bool needed)
        => wait > 0 || !needed ? 0 : distanceSquared < 36100
            ? draw * .000030518509 >= .30000001f ? 4 : 2 : draw % 3 + 1;

    internal static (bool Attack, bool Approaching) Attack(double distanceSquared, bool melee, bool rangedReady,
        bool approaching, int tick, int draw)
    {
        if (approaching && (tick % 13 != 0 || draw * .000030518509 >= .2f)) { return (false, true); }
        return (melee ? distanceSquared < 36100 : rangedReady, false);
    }

    internal static int Recovery(int itemType, bool melee) => itemType == 2 ? 122 : melee ? 52 : 42;

    // GC:10074350. Переходы занимают отдельные такты; нулевой таймер не сокращает фазу.
    internal static (int Phase, int Wait, int Recovery, bool Select, bool Travel, bool Arrive, bool Finish)
        TeleportStep(int phase, int wait, int recovery, int travel, int ending, bool selected)
        => phase switch
        {
            1 when wait <= 0 => (2, selected ? travel : wait, recovery, true, false, false, false),
            1 => (1, wait - 1, recovery, false, false, false, false),
            2 when wait <= 0 => (3, ending, recovery, false, false, true, false),
            2 => (2, wait - 1, recovery, false, true, false, false),
            3 when wait <= 0 => (4, 0, 20, false, false, false, true),
            3 => (3, wait - 1, recovery, false, false, false, false),
            4 => (recovery <= 1 ? 0 : 4, wait, recovery - 1, false, false, false, false),
            _ => (phase, wait, recovery, false, false, false, false),
        };
}
