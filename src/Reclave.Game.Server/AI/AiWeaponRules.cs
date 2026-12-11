using System.Numerics;
using System.Collections.Immutable;

namespace Reclave.Game.Server.AI;

/// <summary>Формулы GC:1008F300/10093140/10090B80; без RPG-побочных эффектов.</summary>
public static class AiWeaponRules
{
    public static int Class(string type)
    {
        // ReviewV4 #242 (#180): the threat checks ask this of the enemy's weapon every tick of a
        // fight - the fields are cut from an upper-cased copy on the stack instead of
        // ToUpperInvariant + Split. Same fields: trimmed, upper-cased, split at '_'.
        var trimmed = type.AsSpan().Trim();
        Span<char> upper = trimmed.Length <= 128 ? stackalloc char[trimmed.Length] : new char[trimmed.Length];
        trimmed.ToUpperInvariant(upper);
        ReadOnlySpan<char> rest = upper;
        var kind = Field(ref rest); var name = Field(ref rest); var detail = Field(ref rest);
        if (kind is "MELEE")
        {
            return name switch
            {
                "DAGGER" => 2, "SWORD" => 3, "HAMMER" => 4, "AXE" => 5, "QUAKEFIST" => 6,
                "WRAITH" => 7, "VATARSTOMP" => 11,
                "UNARMED" => detail switch { "SMALL" => 9, "HUGE" => 10, _ => 8 }, _ => 1,
            };
        }
        if (kind is not "RANGED") { return 0; }
        return name switch
        {
            "CROSSBOW" => 14, "BOW" => 15, "MAGICZAP" => 16, "MAGICBOLT" => 17,
            "DRAGONBREATH" => 18, "DRAGONBALL" => 19, "BOMB" => 34, "MAGICBALL" => 35,
            "MAGICWALL" => 36, "VATARTHROW" => 37, "SPAWNBALL" => 38,
            "MAGICSTAFF" => detail switch
            { "LIGHTNING" => 21, "SPIRIT" => 24, "DOOM" => 25, "POISON" => 28, "COLD" => 29,
                "FIRE" => 32, "MORDESSA" => 33, _ => 20 }, _ => 13,
        };
    }
    // The field up to the next '_' and the rest after it; past the last field - empty, which
    // matches no name, like a missing part of Split.
    private static ReadOnlySpan<char> Field(ref ReadOnlySpan<char> rest)
    {
        var separator = rest.IndexOf('_');
        var field = separator < 0 ? rest : rest[..separator];
        rest = separator < 0 ? [] : rest[(separator + 1)..];
        return field;
    }
    /// <summary>
    /// How long a bow is drawn, in ticks, by the speed the shot needs. The keys of the item may put
    /// the quick shot after the full draw (ReviewV12 W12-2): the lower bound then holds.
    /// </summary>
    public static int BowHold(int quickShot, int chargeStart, int chargeHold, float velocity)
    {
        var least = Math.Max(quickShot + 1, chargeStart);
        return Math.Clamp(chargeStart + (int)(Math.Max(0, velocity) / 150 * (chargeHold - chargeStart)), least, Math.Max(least, chargeHold));
    }
    public static bool Melee(int weaponClass) => weaponClass is >= 1 and <= 11;
    public static bool Ranged(int weaponClass) => weaponClass is >= 13 and <= 38;
    public static int InitialScore(int weaponClass) => weaponClass is 2 or 34 ? 0 : Ranged(weaponClass) ? 10 : Melee(weaponClass) ? 5 : 0;
    public static bool Matches(int weaponClass, int mode) => mode switch { 1 => Ranged(weaponClass), 2 => Melee(weaponClass), _ => true };
    public static int InitialIndex(IReadOnlyList<int> classes)
    {
        var best = -1; var score = -1;
        for (var i = 0; i < classes.Count; i++)
        { var next = InitialScore(classes[i]); if (next > score) { score = next; best = i; } }
        return best;
    }
    /// <summary>Р15: пригодность и рейтинг вместо минимального ITEMTYPE; при равенстве сохраняем экипировку.</summary>
    public static int SelectIndex(IReadOnlyList<(int Class, bool Usable, int Rating)> candidates, int current, int mode)
    {
        var best = -1; var rating = int.MinValue;
        for (var i = 0; i < candidates.Count; i++)
        {
            var next = candidates[i]; if (!next.Usable || !Matches(next.Class, mode)) { continue; }
            if (next.Rating > rating || next.Rating == rating && i == current)
            { rating = next.Rating; best = i; }
        }
        return best;
    }
    public static (float Minimum, float Maximum) MeleeRange(int weaponClass, float targetWidth = 0)
        => weaponClass switch
        {
            2 or 9 => (targetWidth * .5f + 24, targetWidth * .5f + 64),
            10 => (targetWidth * .5f + 256, targetWidth * .5f + 700),
            6 => (targetWidth * .5f + 256, targetWidth * .5f + 600),
            7 => (0, targetWidth * .5f), _ => (targetWidth * .5f + 48, targetWidth * .5f + 88),
        };
    public static int MeleeRating(float distance, float minimum, float maximum, int skill, bool waiting, Func<double> random)
    {
        if (waiting || !(distance < minimum || distance < maximum && skill * skill * .0099999998 > random() * 100)) { return 0; }
        var offset = (float)((double)distance - minimum);
        return maximum > minimum ? (int)((1 - offset / ((double)maximum - minimum)) * 100) : 0;
    }
    public static int BlockRating(bool usable, bool waiting, bool noTarget, bool weapon, int damageType)
        => usable && !waiting && (noTarget || weapon && (damageType & 0x4000) != 0) ? 100 : 0;

    public static double AccuracyDelta(int tick, float accuracy, int skill, double motion1, double motion2, bool waiting)
    {
        if (waiting || tick % 2 != 0) { return 0; }
        var increase = (float)(motion2 * (50 - (double)accuracy) * (skill * .0099999998) * .5);
        return increase - (1 - motion1) * 36;
    }
    public static (float Accuracy, float Bonus, int Counter, bool Armed) AccuracyTick(float accuracy, float bonus,
        int counter, bool armed, bool validTarget, double delta, bool stationary, float aimBonus, bool waiting)
    {
        if (!validTarget || !armed) { accuracy = bonus = 0; }
        else
        {
            accuracy = (float)(delta + accuracy);
            if (stationary)
            { if (accuracy < 100) { accuracy = (float)((double)accuracy + aimBonus); bonus = (float)((double)bonus + aimBonus); } }
            else { accuracy = (float)((double)accuracy - bonus); bonus = 0; }
            accuracy = Math.Clamp(accuracy, 0, 100);
        }
        if (counter != -1) { counter = waiting ? counter + 1 : -1; }
        return (accuracy, bonus, counter, false);
    }
    public static (float Accuracy, int Counter) AccuracyFire(float accuracy, int counter, bool sameTarget, bool ammo)
        => (ammo ? (sameTarget ? accuracy : 0) * .5f : sameTarget ? accuracy : 0, ammo ? 0 : counter);

    // GC использует линейную интерполяцию таблицы из 256 float, а не Sin/Cos на каждый вызов.
    private static readonly ImmutableArray<float> Sines = Enumerable.Range(0, 256).Select(i => (float)Math.Sin(i * .0078125 * Math.PI)).ToImmutableArray();
    private static float Sin(float pitch, int phase)
    {
        var radians = (float)((pitch + (double)pitch) * Math.PI);
        var index = (int)Math.Round(radians * 10430.37835047045);
        var high = (ushort)(index + phase) >> 8;
        var low = (byte)index;
        return (float)((Sines[(high + 1) & 255] - (double)Sines[high]) * low / 256 + Sines[high]);
    }
    public static double BowPitch(Vector3 eye, Vector3 target, ReadOnlySpan<float> elevation, int ammoKind)
    {
        if (ammoKind == 6) { return 0; }
        var difference = target - eye;
        var length = Length(difference);
        if (length == 0) { return 0; }
        var angle = Math.Asin(difference.Z / (double)length) * .1591549430918953;
        if (difference.X < 0) { angle = .5 - angle; }
        if (angle > .5) { angle -= 1; }
        var pitch = (float)angle;
        if (angle > .25) { pitch = (float)(.5 - pitch); }
        else if (pitch < -.25) { pitch = (float)(-.5 - pitch); }
        if (pitch > .125) { return (.25 - pitch) * .5 + pitch; }
        double height = difference.Z;
        if (height > 0) { height *= 2; }
        var index = Math.Clamp((int)(height + length) / 200, 0, 9);
        var correction = elevation[index];
        var sum = pitch + (double)correction;
        return sum > .125 ? correction - (sum - .125) * .5 + pitch : sum;
    }
    public static double BowVelocity(Vector3 eye, Vector3 target, float pitch, float gravity, int ammoKind)
    {
        if (ammoKind == 6) { return 1; }
        var difference = target - eye;
        var horizontal = (float)Math.Sqrt((double)difference.X * difference.X + (double)difference.Y * difference.Y);
        var sine = Sin(pitch, 0); var cosine = Sin(pitch, 0x4000);
        var denominator = (float)(2 * ((difference.Z / (double)horizontal * cosine - sine) * cosine));
        if (ammoKind == 8) { gravity = 1.8f; }
        if (horizontal == 0)
        { if (difference.Z <= 0) { return 0; } if (sine == 1) { return Math.Sqrt(gravity * (double)difference.Z * 2); } }
        else if (denominator < 0) { return Math.Sqrt(-(gravity / (double)denominator * horizontal)); }
        return -1;
    }
    public static (float Pitch, float Velocity, bool Valid) BowAim(Vector3 eye, Vector3 target, ReadOnlySpan<float> elevation,
        float gravity, float maximum, int cap, int ammoKind)
    {
        var pitch = (float)BowPitch(eye, target, elevation, ammoKind);
        var velocity = (float)BowVelocity(eye, target, pitch, gravity, ammoKind);
        if (ammoKind == 6) { return (pitch, velocity, true); }
        var normal = Normalize(target - eye);
        var limit = Math.Min(normal.Z >= .5 ? .25 : .125, (float)(pitch + .125));
        if (velocity > maximum)
        {
            var bound = (float)(limit - .0625);
            while (pitch <= bound && velocity > maximum)
            { pitch = (float)(pitch + .0625); velocity = (float)BowVelocity(eye, target, pitch, gravity, ammoKind); }
        }
        velocity = Math.Min(velocity, cap);
        return (pitch, velocity, velocity != -1);
    }
    public static float Length(Vector3 point) => (float)Math.Sqrt((double)point.X * point.X + (double)point.Y * point.Y + (double)point.Z * point.Z);
    public static Matrix4x4 AimSpread(Vector3 eye, Vector3 aim, Vector3 right, Vector3 up, Vector3 ownerPosition,
        Vector3 targetPosition, Vector3 boxMinimum, Vector3 boxMaximum, int skill, float accuracy,
        int hitRatio, double motion, Func<double> random)
    {
        var direction = Normalize(aim - eye);
        var combined = (float)(Math.Min(100, skill + (int)accuracy) * .0099999998);
        var effective = (float)(combined - (1 - motion) * (1 - combined));
        if (effective < 1)
        {
            var value = Math.Max(0, effective);
            var spread = (float)(1 - value * (double)value);
            var lateral = (float)((random() * 2 - 1) * spread * .16);
            var vertical = (float)((random() * 2 - 1) * spread * .079999998);
            direction = Normalize(direction + right * lateral + up * vertical);
        }
        if (hitRatio < random() * 100)
        {
            var distance = Length(targetPosition - ownerPosition);
            var point = direction * distance + eye;
            var center = (boxMinimum + boxMaximum) * .5f;
            var width = Length(new(boxMaximum.X - boxMinimum.X, boxMaximum.Y - boxMinimum.Y, 0));
            var height = Length(new(boxMaximum.X - boxMinimum.X, 0, boxMaximum.Z - boxMinimum.Z));
            // Оригинальная проверка использует XY и OR, даже у высокой цели.
            if (Math.Abs(point.X - center.X) < width || Math.Abs(point.Y - center.Y) < height)
            {
                float lateral, vertical;
                if (random() >= .75)
                {
                    var v = random();
                    if (v <= .5) { v -= 1; }
                    var r = random();
                    var half = (float)((r + r - 1) * width);
                    lateral = (float)(half + (double)half);
                    vertical = (float)(v * height * 1.5);
                }
                else
                {
                    var r = random(); if (r <= .5) { r -= 1; }
                    lateral = (float)(r * width + r * width);
                    var v = random(); vertical = (float)((v + v - 1) * height * 1.5);
                }
                direction = Normalize(direction * distance + right * lateral + up * vertical);
            }
        }
        var axis = Math.Abs(direction.Z) >= .99000001 ? Vector3.UnitY : Vector3.UnitZ;
        var side = Normalize(Vector3.Cross(axis, direction));
        var verticalAxis = Normalize(Vector3.Cross(direction, side));
        return new(direction.X, direction.Y, direction.Z, 0, side.X, side.Y, side.Z, 0,
            verticalAxis.X, verticalAxis.Y, verticalAxis.Z, 0, eye.X, eye.Y, eye.Z, 1);
    }
    public static Vector3 Normalize(Vector3 point)
    {
        var length = Length(point);
        return length > 0 ? new((float)(point.X / (double)length), (float)(point.Y / (double)length), (float)(point.Z / (double)length)) : Vector3.Zero;
    }
}
