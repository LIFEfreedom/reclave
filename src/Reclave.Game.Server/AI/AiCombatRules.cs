namespace Reclave.Game.Server.AI;

public enum AiPersonalityKind { Normal = 96, Coward = 97, Berserker = 98, Sneaker = 99, Passive = 100 }
public enum AiManeuver { Wait, Charge, Flank, Riposte, StandFast, Dodge, Shield }

/// <summary>Веса слота 15 личности и GC:1009C9F0, с исходным переполнением байта.</summary>
public static class AiCombatRules
{
    public static int Threshold(AiPersonalityKind personality, bool ranged, Func<double> random)
    {
        var (minimum, count) = (personality, ranged) switch
        {
            (AiPersonalityKind.Passive, _) => (0, 0),
            (AiPersonalityKind.Coward, false) => (1, 50), (AiPersonalityKind.Coward, true) => (1, 100),
            (AiPersonalityKind.Berserker, false) => (50, 26), (AiPersonalityKind.Berserker, true) => (50, 51),
            (AiPersonalityKind.Sneaker, false) => (20, 41), (AiPersonalityKind.Sneaker, true) => (50, 51),
            (_, false) => (40, 21), _ => (25, 51),
        };
        return count == 0 ? 0 : minimum + (int)(random() * count);
    }
    public static int Patience(AiPersonalityKind personality, Func<double> random) => personality switch
    {
        AiPersonalityKind.Coward => (int)(random() * 76), AiPersonalityKind.Berserker => (int)(random() * 50),
        AiPersonalityKind.Sneaker => 50 + (int)(random() * 51), AiPersonalityKind.Passive => 100,
        _ => 25 + (int)(random() * 76),
    };
    // Слот 13 личности: GC:1009D010/1009D7E0, 1009D530 и 1009D990.
    public static bool RangedEvade(AiPersonalityKind personality, bool evading, bool meleeThreat, bool rangedThreat,
        int wait, int counter, Func<double> random)
    {
        if (personality == AiPersonalityKind.Passive) { return false; }
        if (personality == AiPersonalityKind.Coward) { return true; }
        if (personality == AiPersonalityKind.Berserker) { return rangedThreat; }
        if (meleeThreat || rangedThreat) { return true; }
        if (evading) { return wait > 30 && counter != -1 || random() < 0.89999998; }
        return wait > 30 && counter > 10 || counter is >= 0 and <= 10 && random() < 0.2;
    }
    public static AiManeuver Riposte(int attackCounter) => attackCounter >= 10 ? AiManeuver.Dodge : AiManeuver.Charge;
    public static int DecisionPeriod(int skill, bool waiting)
    { var f = (int)(2d * skill - skill * skill * (double).01f); return Math.Max(1, (50 - f / 2) / (waiting ? 2 : 1)); }
    public static ReadOnlySpan<byte> Multipliers(AiPersonalityKind personality, int movement, int facing)
    {
        if (personality == AiPersonalityKind.Coward)
        { return facing == 1 ? [2, 0, 0, 0, 2, 1] : movement switch { 0 => [2, 0, 0, 0, 1, 1], 1 => [1, 0, 0, 0, 1, 10], 2 => [1, 0, 0, 0, 1, 4], _ => [1, 0, 0, 0, 1, 2] }; }
        if (personality == AiPersonalityKind.Berserker)
        {
            return (facing, movement) switch
            {
                (1, _) => [1, 10, 1, 0, 1, 0], (2, 1) => [1, 4, 2, 0, 1, 0],
                (2, 2) => [1, 8, 3, 0, 1, 0], (2, _) => [1, 8, 2, 0, 2, 0],
                (3, 1) => [1, 4, 4, 0, 2, 0], (3, _) => [2, 4, 2, 0, 3, 0],
                (4, 2) => [1, 2, 2, 0, 3, 0], (4, _) => [1, 2, 4, 0, 4, 0],
                (_, 0) => [2, 4, 2, 0, 3, 0], (_, 1) => [1, 2, 2, 0, 3, 0],
                (_, 2) => [1, 4, 2, 0, 1, 0], _ => [2, 4, 2, 0, 3, 0],
            };
        }
        if (personality == AiPersonalityKind.Sneaker)
        {
            return (facing, movement) switch
            {
                (1, _) => [1, 10, 1, 1, 0, 1], (2, 1) => [1, 1, 3, 4, 0, 2],
                (2, 2) => [1, 1, 3, 3, 0, 2], (2, _) => [2, 2, 4, 4, 0, 1],
                (3, 0) => [4, 1, 4, 2, 0, 1], (3, 1) => [1, 1, 6, 3, 0, 1],
                (3, 2) => [2, 1, 4, 4, 0, 1], (3, _) => [4, 1, 2, 4, 0, 1],
                (4, 1) => [1, 1, 6, 4, 0, 6], (4, 2) => [1, 1, 4, 4, 0, 4],
                (4, _) => [1, 1, 6, 6, 0, 4], (_, 0) => [4, 1, 4, 3, 0, 1],
                (_, 1) => [1, 1, 4, 4, 0, 4], (_, 2) => [2, 1, 2, 3, 0, 2],
                _ => [4, 1, 3, 4, 0, 1],
            };
        }
        return (facing, movement) switch
        {
            (1, _) => [1, 10, 1, 1, 1, 1], (2, 1) => [1, 2, 2, 3, 2, 1],
            (2, 2) => [1, 4, 2, 2, 2, 1], (2, _) => [2, 8, 2, 2, 2, 1],
            (3, 0) => [4, 2, 2, 2, 4, 1], (3, 1) => [1, 2, 5, 3, 4, 1],
            (3, 2) => [2, 2, 2, 2, 3, 1], (3, _) => [4, 4, 2, 2, 4, 1],
            (4, 1) => [1, 1, 4, 4, 4, 4], (4, 2) => [1, 1, 2, 2, 2, 2],
            (4, _) => [1, 1, 4, 4, 4, 2], (_, 0) => [4, 2, 2, 2, 4, 1],
            (_, 1) => [1, 1, 2, 4, 4, 4], (_, 2) => [2, 2, 1, 2, 2, 1],
            _ => [4, 4, 2, 2, 4, 1],
        };
    }
    public static AiManeuver Choose(AiPersonalityKind personality, AiManeuver current, int movement, int facing,
        IReadOnlyList<int> configured, Func<double> random)
    {
        // ReviewV4 #242 (#180): the table rows are static data; the weights are a copy on the stack.
        Span<byte> weights = stackalloc byte[6];
        Multipliers(personality, movement, facing).CopyTo(weights);
        for (var i = 0; i < 6; i++) { weights[i] = unchecked((byte)(weights[i] * configured[i])); }
        var index = (int)current;
        if (index is >= 0 and < 6)
        { weights[index] = unchecked((byte)(weights[index] * (index == 1 ? 10 : index is 0 or 4 ? 1.5 : 3))); }
        var sum = 0; for (var i = 0; i < weights.Length; i++) { sum += weights[i]; }
        if (sum == 0) { return current; }
        var value = (int)(random() * sum);
        for (var i = 0; i < 6; i++) { if (value < weights[i]) { return (AiManeuver)i; } value -= weights[i]; }
        return current;
    }
    /// <summary>Р15: вес расстояния использует всю величину d², без усечения до ushort.</summary>
    public static int ThreatWeight(double distanceSquared)
    {
        var distance = (ulong)Math.Max(0, distanceSquared); var shifts = 0;
        while (distance > 2304 && shifts < 16) { distance >>= 1; shifts++; }
        return 16 - shifts;
    }
    public static (int Movement, int Facing) Situation(double bearing, double motionSquared, double movementBearing, bool attacking, bool threatening)
    {
        bearing = Math.Abs(bearing); movementBearing = Math.Abs(movementBearing);
        if (bearing > .375) { return (0, 1); }
        var moving = motionSquared > .010000001;
        if (attacking) { return (!moving || movementBearing > .375 ? 3 : movementBearing <= .125 ? 1 : 2, 4); }
        var facing = threatening || bearing <= .15000001 ? 3 : 2;
        return (!moving ? 0 : movementBearing > .375 ? 5 : facing == 3 && movementBearing <= .125 ? 1 : 2, facing);
    }
    public static int RefugeSector(Span<int> sectors)
    {
        if (sectors.Length != 16) { throw new ArgumentException("Нужно 16 секторов.", nameof(sectors)); }
        if (!sectors.ContainsAnyExcept(0)) { return 0; }
        for (var i = 0; i < 16; i++)
        {
            if (sectors[i] != 0) { continue; }
            var distance = 1;
            while (sectors[(i + distance) & 15] <= 0 && sectors[(i - distance + 16) & 15] <= 0) { distance++; }
            sectors[i] = 1 - distance;
        }
        var safest = 0;
        for (var i = 1; i < 16; i++) { if (sectors[i] < sectors[safest]) { safest = i; } }
        return safest;
    }
}
