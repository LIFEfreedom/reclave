using System.Numerics;
using Reclave.Formats.Navigation;

namespace Reclave.Engine.Server.Navigation;

/// <summary>Примитивы CWorld_BlockNav_Impl, GW:1007D990–1007F870.</summary>
public sealed class GridQueries(NavCell size, Vector3 origin, Func<NavCell, byte> value)
{
    public NavCell Size { get; } = size;
    public Vector3 Origin { get; } = origin;

    public byte Value(NavCell c) => value(new NavCell(Math.Clamp(c.X, 0, Size.X - 1),
        Math.Clamp(c.Y, 0, Size.Y - 1), Math.Clamp(c.Z, 0, Size.Z - 1)));

    public static int Radius(float width) => Round((float)(Math.Max(0, (double)width - 8) / 16 - 1.1920928955078125e-7 + 0.5));
    public static int Height(float height) => Round((float)((double)(float)((double)height / 8 - 1.1920928955078125e-7) + 0.5));
    private static int Round(float x) => (int)MathF.Round(x, MidpointRounding.ToEven);
    private static int Coordinate(float x)
    {
        var f = (double)x;
        return double.IsFinite(f) && f < int.MaxValue && f > int.MinValue
            ? unchecked((short)Round((float)(f >= 0 ? f - 0.5 : f + 0.5))) : 0;
    }

    /// <summary>Преобразование Start: исходное округление с хранением координаты в int16.</summary>
    public NavCell RawCell(Vector3 p) => new(Coordinate((p.X - Origin.X) * 0.125f),
        Coordinate((p.Y - Origin.Y) * 0.125f), Coordinate((p.Z - Origin.Z) * 0.125f));
    public NavCell Cell(Vector3 p)
    {
        if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) { return new(-1, -1, -1); }
        // Слот 0x19 округляет в double, Start предварительно сохраняет значение во float.
        static int SlotCoordinate(float f) => unchecked((short)(int)Math.Round((double)f + (float.IsNegative(f) ? 0.5 : -0.5), MidpointRounding.ToEven));
        var c = new NavCell(SlotCoordinate((p.X - Origin.X) * 0.125f), SlotCoordinate((p.Y - Origin.Y) * 0.125f), SlotCoordinate((p.Z - Origin.Z) * 0.125f));
        return Outside(c, 0, 1) ? new(-1, -1, -1) : c;
    }
    public Vector3 Center(NavCell c) => Outside(c, 0, 1) ? new(float.MaxValue)
        : new((float)((double)c.X * 8 + 4 + Origin.X), (float)((double)c.Y * 8 + 4 + Origin.Y), (float)((double)c.Z * 8 + 4 + Origin.Z));
    public bool Outside(NavCell c, int r, int h) => c.X < r || c.Y < r || c.Z < 0
        || c.X > Size.X - r - 1 || c.Y > Size.Y - r - 1 || c.Z > Size.Z - h;

    private bool Scan(int x0, int x1, int y0, int y1, int z0, int z1)
    {
        for (var x = x0; x <= x1; x++)
        for (var y = y0; y <= y1; y++)
        for (var z = z0; z < z1; z++)
        {
            var v = Value(new(x, y, z));
            if ((v & 1) == 0 || (v & 8) != 0) { return false; }
        }
        return true;
    }
    private bool SmallBox(int x, int y, int z) => (Value(new(x, y, z)) & 2) != 0
        || Scan(x - 1, x + 1, y - 1, y + 1, z, z + 4);
    private bool Vertical(int x, int y, int z, int dz)
    {
        for (var i = 0; i < Math.Abs(dz); i += 4)
        { if (!SmallBox(x, y, z + Math.Sign(dz) * i)) { return false; } }
        return true;
    }
    private bool Horizontal(int x, int y, int z, int dx, int dy)
    {
        var ax = Math.Abs(dx); var ay = Math.Abs(dy);
        if (ax <= 3 && ay <= 3)
        { return SmallBox(x, y, z) && (dx == 0 || SmallBox(x + dx, y, z)) && (dy == 0 || SmallBox(x, y + dy, z)); }
        for (var i = 0; i <= ax; i += Math.Min(3, Math.Max(1, ax - i)))
        for (var j = 0; j <= ay; j += Math.Min(3, Math.Max(1, ay - j)))
        { if (!SmallBox(x + Math.Sign(dx) * i, y + Math.Sign(dy) * j, z)) { return false; } }
        return true;
    }

    /// <summary>Свободна коробка или объём сдвига от c к c+delta без самой конечной коробки.</summary>
    public bool BoxFree(NavCell c, int r, int h, int dx = 0, int dy = 0, int dz = 0)
    {
        var (x, y, z) = c;
        if (r == 1 && h == 4)
        {
            if ((dx | dy | dz) == 0) { return SmallBox(x, y, z); }
            if (dz < 0) { return Vertical(x + dx, y + dy, z, dz) && ((dx | dy) == 0 || Horizontal(x, y, z, dx, dy)); }
            if (dz == 0) { return Horizontal(x, y, z, dx, dy); }
            return ((dx | dy) == 0 || Horizontal(x, y, z + dz, dx, dy)) && Vertical(x, y, z, dz);
        }
        if ((dx | dy | dz) == 0)
        {
            if (r < 1 || h < 4) { return Scan(x - r, x + r, y - r, y + r, z, z + h); }
            var xe = x + r; var ye = y + r; var ze = z + h - 1;
            for (var i = x - r + 1; i <= xe - 1; i += Math.Min(3, Math.Max(1, xe - i - 1)))
            for (var j = y - r + 1; j <= ye - 1; j += Math.Min(3, Math.Max(1, ye - j - 1)))
            for (var k = z; k < ze - 2; k += Math.Min(4, Math.Max(1, ze - k - 3)))
            { if (!SmallBox(i, j, k)) { return false; } }
            return true;
        }
        var zl = dz <= 0 ? z : z + dz;
        if (dx != 0 && !Scan(dx <= 0 ? x + r + dx + 1 : x - r, dx <= 0 ? x + r : x - r + dx - 1,
                dy <= 0 ? y + dy - r : y - r, dy <= 0 ? y + r : y + dy + r, zl, zl + h)) { return false; }
        if (dy != 0 && !Scan(x + dx - r, x + dx + r,
                dy <= 0 ? y + r + dy + 1 : y - r, dy <= 0 ? y + r : y - r + dy - 1, zl, zl + h)) { return false; }
        if (dz < 0) { return Scan(x + dx - r, x + dx + r, y + dy - r, y + dy + r, z + h + dz, z + h); }
        return dz == 0 || Scan(x - r, x + r, y - r, y + r, z, z + dz);
    }

    public bool Ground(NavCell c, int r)
    {
        if (r == 1 && (Value(new(c.X, c.Y, c.Z - 1)) & 2) != 0) { return false; }
        for (var x = c.X - r; x <= c.X + r; x++)
        for (var y = c.Y - r; y <= c.Y + r; y++)
        { if ((Value(new(x, y, c.Z - 1)) & 5) == 0) { return true; } }
        return false;
    }

    /// <summary>Р15: остаток второго слоя инициализирован нулём; порядок исходного обхода сохранён.</summary>
    public (bool Ground, int Cliff) GroundCliff(NavCell c, int r)
    {
        var count = 0;
        var fast = r == 1 && (Value(new(c.X, c.Y, c.Z - 1)) & 2) != 0;
        if (fast && (Value(new(c.X, c.Y, c.Z - 2)) & 2) != 0) { return (false, 9); }
        var ground = false; var v2 = 0;
        for (var x = c.X - r; x <= c.X + r; x++)
        for (var y = c.Y - r; y <= c.Y + r; y++)
        {
            var v1 = Value(new(x, y, c.Z - 1));
            if (!fast && (v1 & 5) == 0) { ground = true; }
            else { v2 = Value(new(x, y, c.Z - 2)); }
            if ((v1 & 4) != 0 || (v2 & 5) != 0) { count++; }
        }
        return (ground, count);
    }

    public bool Straight(NavCell a, NavCell b, int r, int h, int up, int down, out NavCell reached)
    {
        reached = a;
        if (Outside(a, r, h) || Outside(b, r, h) || !Ground(a, r) || !Ground(b, r)
            || !BoxFree(a, r, h) || !BoxFree(b, r, h)) { return false; }
        if (a.X == b.X && a.Y == b.Y) { return a.Z == b.Z; }
        var lines = new[] { a, a };
        var n = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
        var sx = (float)((double)(b.X - a.X) / n); var sy = (float)((double)(b.Y - a.Y) / n);
        for (var t = 1; t <= n; t++)
        {
            var fx = (float)((double)sx * t + a.X); var fy = (float)((double)sy * t + a.Y);
            for (var k = 0; k < 2; k++)
            {
                var previous = lines[k];
                var c = new NavCell(unchecked((short)Round(fx + (k == 0 ? 0.5f : -0.5f))),
                    unchecked((short)Round(fy + (k == 0 ? 0.5f : -0.5f))), previous.Z);
                reached = previous;
                if (Outside(c, r, h)) { return false; }
                if (Ground(c, r))
                {
                    var count = 0;
                    while (!BoxFree(c, r, h, previous.X - c.X, previous.Y - c.Y, previous.Z - c.Z))
                    {
                        if (++count > up) { return false; }
                        c = c with { Z = c.Z + 1 };
                        if (Outside(c, r, h)) { return false; }
                    }
                }
                else
                {
                    if (down == 0) { return false; }
                    var count = 0;
                    do
                    {
                        if (++count > down) { return false; }
                        c = c with { Z = c.Z - 1 };
                        if (Outside(c, r, h)) { return false; }
                    } while (!Ground(c, r));
                    if (!BoxFree(c, r, h, previous.X - c.X, previous.Y - c.Y, previous.Z - c.Z)) { return false; }
                }
                lines[k] = c;
            }
        }
        reached = lines[0].Z == b.Z ? b : lines[0];
        return lines[0].Z == b.Z;
    }

    public bool Straight(Vector3 from, Vector3 to, NavBody body, out Vector3 reached)
    {
        var a = Cell(from); var b = Cell(to);
        var ok = Straight(a, b, Radius(body.Width), Height(body.SittingHeight), (int)(body.Step / 8), (int)(body.Descent / 8), out var cell);
        reached = ok ? to : cell == a ? from : Center(cell);
        return ok;
    }

    public bool BoxFreeUnits(NavCell c, float width, float height, int dx = 0, int dy = 0, int dz = 0)
    {
        var shift = Math.Max(Math.Abs(dx), Math.Abs(dy)); var r = Radius(width); var h = Height(height);
        return !Outside(c, Radius(shift * 8 + width), h) && !Outside(c, r + shift, h + Math.Abs(dz))
            && BoxFree(c, r, h, dx, dy, dz);
    }
    private bool GroundUnits(NavCell c) => !Outside(c, Radius(24), Height(1)) && Ground(c, Radius(24));

    /// <summary>GC:100A1990: поиск свободной опорной точки стандартного тела.</summary>
    public Vector3 Snap(Vector3 position, int radius = 8, int horizontal = 1)
    {
        var invalid = new Vector3(float.MaxValue);
        if (position == invalid) { return position; }
        var c = Cell(position);
        bool Fits(NavCell p) => GroundUnits(p) && BoxFreeUnits(p, 24, 32);
        if (c != new NavCell(-1, -1, -1) && Fits(c)) { return position; }
        var limit = radius == -1 ? 10000 : radius;
        var upper = limit; var upperBand = limit; var lower = limit;
        ReadOnlySpan<int> directions = [1, 0, 0, 1, 0, -1, -1, 0, 1, 1, 1, -1, -1, 1, -1, -1];
        for (var distance = 1; distance <= limit; distance++)
        {
            if (distance <= lower)
            {
                var down = c with { Z = unchecked((short)(c.Z - distance)) };
                if (Outside(down, Radius(1), Height(1))) { lower = distance; }
                else if (Fits(down)) { return Center(down); }
            }
            if (distance <= upper)
            {
                var up = c with { Z = unchecked((short)(c.Z + distance)) };
                if (Outside(up, Radius(1), Height(1))) { upperBand = upper = distance; }
                else if (Fits(up)) { return Center(up); }
            }
            if (horizontal >= 1)
            {
                var band = distance - 1; var ring = 1; var above = band > lower;
                while (true)
                {
                    if (!above || (band != 0 && band <= upperBand))
                    {
                        for (var i = 0; i < directions.Length; i += 2)
                        {
                            var p = new NavCell(unchecked((short)(c.X + ring * directions[i])), unchecked((short)(c.Y + ring * directions[i + 1])),
                                unchecked((short)(c.Z + (above ? band : -band))));
                            if (Fits(p)) { return Center(p); }
                        }
                    }
                    if (!above) { above = true; continue; }
                    ring++; band--;
                    if (ring > distance || ring > horizontal) { upper = upperBand; break; }
                    above = band > lower;
                }
            }
            if (distance >= Math.Max(lower, upper)) { break; }
        }
        return invalid;
    }
}

/// <summary>Размеры запроса ИИ; phys_* персонажа их не заменяют.</summary>
public readonly record struct NavBody(float Width = 24, float SittingHeight = 32, float StandingHeight = 64, float Step = 12, float Descent = 48)
{
    public static NavBody Standard => new(24, 32, 64, 12, 48);
}
