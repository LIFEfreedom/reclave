using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;

namespace Reclave.Engine;

/// <summary>
/// The words of an animation state a procedural model's box may read. Every carrier puts them in
/// the same place of its core: anim0/1 are +332/+334, COLORS3 is ~m_Data[3] (+356, 0x1012 and the
/// COLORS3 key; 0xFFFFFFFF when nothing set it) and time1 is +336 · 0.05 (DURATION of an Ext_Model,
/// ANIM2 of a model; GC:100DC580, 10037A80).
/// </summary>
public readonly record struct ModelBoundsState(short Anim0, short Anim1, uint Colors3, float Duration)
{
    /// <summary>Model_Set's call (GC:10029B60): no animation state — anim words 0, no COLORS3, no duration.</summary>
    public static ModelBoundsState None => new(0, 0, uint.MaxValue, 0);

    /// <summary>The words of an object's core.</summary>
    public static ModelBoundsState Of(in ObjectCore core) =>
        new(core.Anim0, core.Anim1, ~(uint)core.Data3, (ushort)core.Anim2 * TickTime.Seconds);
}

/// <summary>
/// The local box of a procedural model, slot 14 of its class (GC:1003BD50 and the classes' own), from
/// its parameter string and the animation words the box reads: what Model_Set (GC:10029B60) joins
/// to an object's visibility box and the client's culling (1003C860) will test. The box of
/// CXR_Model_Custom is the cube ±radius (+36, 16 by default); Fire, Smoke, Rail, DoubleTrail and the
/// others set their own radius when created, a few at their first frame from the state, which is
/// taken here. Р15, row 10 of part 5.7 (decided): where the original's box is smaller than what the
/// model draws — Particles' acceleration halved, Sprite's quad — the box is the real extent.
/// Unknown classes and those the part does not port with a box of their own give null.
/// </summary>
public sealed class ProceduralModelBounds
{
    // CXR_Model_Custom's radius (1003C260).
    private const float CustomRadius = 16;

    private readonly Func<ModelBoundsState, Box3> _box;

    private ProceduralModelBounds(Func<ModelBoundsState, Box3> box) => _box = box;

    /// <summary>The box with the animation words of <paramref name="state"/>.</summary>
    public Box3 Box(in ModelBoundsState state) => _box(state);

    /// <summary>
    /// The box of a model name, <c>Class:parameters</c> (a CTM resource name without its prefix); null
    /// for a class without a box here.
    /// </summary>
    public static ProceduralModelBounds? Of(string model)
    {
        var (className, parameters) = ProceduralModelParameters.Split(model);
        return className.Trim().ToUpperInvariant() switch
        {
            // 10123C50, 10127480, 101280B0, 101280F0, 10127FE0: radius 128.
            "FIRE" or "FIRETORCH" or "FLAMETOUNGE" or "ICETOUNGE" or "BLIZZARD" => Fixed(128),

            // 10123B90, 10128060, 10123DB0: 256, 512 and 96.
            "SMOKE" => Fixed(256),
            "RAIL" => Fixed(512),
            "DOUBLETRAIL" => Fixed(96),

            // MXR:10071C70 — always ±32.
            "FLARE" => Fixed(32),

            // 100FFF20 sets the radius to 100 when it draws.
            "FUSESPARKS" => Fixed(100),

            // CXR_Model_Custom's default radius: these never set their own on the way to the server.
            "BUTTERFLY" or "DUSTCLOUD" or "DYNLIGHT" or "LIGHTNINGSPHERE" or "FIRESPHERE" or "GLIMMER" or "BLOODSPURT"
                or "DEBRIS" or "SURFACEDEBRIS" or "ROCKETDEBRIS" or "SHOCKWAVE" or "TELEPORTSUCK" or "VOLUMEFIRE"
                or "WIREPATH" or "FLAMES" or "TRACELIGHT2" or "SPRITE2" or "CLOTHTEST" or "DAVIDTEST" or "DEBRISTEST"
                or "PHYSICSPRIM" => Fixed(CustomRadius),

            // 10165320: the ParticleSystem presets give an empty box; 100FEEB0: Fuse's box comes from its path.
            "PARTICLES_BLOOD" or "PARTICLES_EXPLOSION" or "PARTICLES_EXPLOSION2" or "PARTICLES_EXPLOSION2B"
                or "PARTICLES_FIREWALL" or "PARTICLES_INFERNOFLARE" or "PARTICLES_SMALLFIRE" or "PARTICLES_SPARKLES"
                or "PARTICLES_TELEPORTER" or "PARTICLES_TORCHFIRE" or "FUSE" => Fixed(0),

            "WATERTILE" => WaterTile(parameters, sizePart: 0, secondSizePart: -1),
            "WATERTILE2" => WaterTile(parameters, sizePart: 2, secondSizePart: 3),
            "SPRITE" => Sprite(parameters),
            "SPHERE" => Sphere(parameters),
            "EXPANDSPHERE" => ExpandSphere(parameters),
            "SPEEDTRAIL" => SpeedTrail(parameters),
            "INSTANTTRAIL" => InstantTrail(parameters),
            "EXPANDRING" => ExpandRing(parameters),
            "PARTICLES" => Particles(parameters),

            // 101020C0 → 10102110: the radius max(X, Y) + Z from COLORS3 = X(31…21) Y(20…10) Z(9…0).
            "LEAFDRIPPER" => new(static state => Cube(Math.Max((state.Colors3 >> 21) & 0x7FF, (state.Colors3 >> 10) & 0x7FF) + (state.Colors3 & 0x3FF))),

            // 100F8D70: the radius is the bolt's length anim1 · 0.1.
            "ELECTRIC" => new(static state => Cube(MathF.Abs(state.Anim1 * 0.1f))),

            // 100FD0F0: the size anim1 · 0.5, the radius size / 1.1.
            "EXPLOSION" => new(static state => Cube(MathF.Abs(state.Anim1 * 0.5f * 0.90909088f))),
            _ => null,
        };
    }

    private static ProceduralModelBounds Fixed(float radius)
    {
        var box = Cube(radius);
        return new(_ => box);
    }

    private static Box3 Cube(float radius) => new(new Vector3(-radius), new Vector3(radius));

    // 1012B2D0: ±size/2 across, ±48 up and down; WaterTile takes one size for both (10130610),
    // WaterTile2 its parts 2 and 3 (10130940). An empty part keeps the default 512.
    private static ProceduralModelBounds WaterTile(string parameters, int sizePart, int secondSizePart)
    {
        var parts = parameters.Split(',');
        var x = Part(parts, sizePart, 512);
        var y = secondSizePart < 0 ? x : Part(parts, secondSizePart, 512);
        var box = new Box3(new Vector3(-x * 0.5f, -y * 0.5f, -48), new Vector3(x * 0.5f, y * 0.5f, 48));
        return new(_ => box);

        static float Part(string[] parts, int index, float fallback) =>
            index < parts.Length && parts[index].Trim().Length > 0 ? ObjectPlacement.ParseFloat(parts[index]) : fallback;
    }

    // MXR:10072480 "surface[,size]" (size 128). Р15: the quad 10072610 draws is 2·anim0 (the size
    // without anim0) plus anim1 per second, turned in the screen, so the box is its half diagonal
    // at the largest size within the duration — the original's ±(anim0 or size)/2 is 2–4 times less.
    private static ProceduralModelBounds Sprite(string parameters)
    {
        var comma = parameters.IndexOf(',', StringComparison.Ordinal);
        var size = comma >= 0 && parameters[(comma + 1)..].Trim().Length > 0 ? ObjectPlacement.ParseFloat(parameters[(comma + 1)..]) : 128;
        return new(state =>
        {
            var start = state.Anim0 != 0 ? 2f * state.Anim0 : size;
            var end = start + (state.Anim1 * state.Duration);
            return Cube(MathF.Max(MathF.Abs(start), MathF.Abs(end)) * (MathF.Sqrt(2) * 0.5f));
        });
    }

    // 10120B60, 101211F0: RA0/RA1 100, LOF and WOF 0, SCL 1. The radius runs between RA0 and RA1 by
    // the noise, the vertex is (dir · r + LOF) · M + WOF with SCL in M (10120530); the original's
    // frame sets the box to ±RA1 (10121500), which leaves out RA0 > RA1, LOF, WOF and SCL.
    private static ProceduralModelBounds Sphere(string parameters)
    {
        float ra0 = 100, ra1 = 100;
        Vector3 lof = default, wof = default, scale = Vector3.One;
        foreach (var parameter in ProceduralModelParameters.Parse(parameters))
        {
            switch (parameter.Key)
            {
                case "RA0": ra0 = ObjectPlacement.ParseFloat(parameter.Value); break;
                case "RA1": ra1 = ObjectPlacement.ParseFloat(parameter.Value); break;
                case "LOF": lof = ObjectPlacement.ParseVector(parameter.Value); break;
                case "WOF": wof = ObjectPlacement.ParseVector(parameter.Value); break;
                case "SCL": scale = ObjectPlacement.ParseVector(parameter.Value); break;
            }
        }

        var box = Cube(((MathF.Max(MathF.Abs(ra0), MathF.Abs(ra1)) + lof.Length()) * MaxAbs(scale)) + wof.Length());
        return new(_ => box);
    }

    // 100FB800, 100FBE00: RA0 10, RA1 100, SCL 1. The sphere grows from RA0 to RA1 over DU (slot 13,
    // 100FB7B0); slot 14 is Custom's cube of a radius nothing sets, so the box is the largest sphere.
    private static ProceduralModelBounds ExpandSphere(string parameters)
    {
        float ra0 = 10, ra1 = 100;
        var scale = Vector3.One;
        foreach (var parameter in ProceduralModelParameters.Parse(parameters))
        {
            switch (parameter.Key)
            {
                case "RA0": ra0 = ObjectPlacement.ParseFloat(parameter.Value); break;
                case "RA1": ra1 = ObjectPlacement.ParseFloat(parameter.Value); break;
                case "SCL": scale = ObjectPlacement.ParseVector(parameter.Value); break;
            }
        }

        var box = Cube(MathF.Max(MathF.Abs(ra0), MathF.Abs(ra1)) * MaxAbs(scale));
        return new(_ => box);
    }

    // 1011F9B0, 1011FD00: WIDTH (or the part "=…" in place 2), 5 by default; without its history the
    // box is ±WIDTH (1011FE00).
    private static ProceduralModelBounds SpeedTrail(string parameters)
    {
        var width = 5f;
        foreach (var parameter in ProceduralModelParameters.Parse(parameters))
        {
            if (parameter.Key is "WIDTH" or "2")
            {
                width = ObjectPlacement.ParseFloat(parameter.Value);
            }
        }

        var box = Cube(MathF.Abs(width));
        return new(_ => box);
    }

    // 10101A10, 101014A0: WIDTH 20; with the state the box is ±WIDTH stretched back along −X by the
    // trail's length anim1 · 0.1 (10101510).
    private static ProceduralModelBounds InstantTrail(string parameters)
    {
        var width = 20f;
        foreach (var parameter in ProceduralModelParameters.Parse(parameters))
        {
            if (parameter.Key == "WIDTH")
            {
                width = MathF.Abs(ObjectPlacement.ParseFloat(parameter.Value));
            }
        }

        return new(state => new Box3(new Vector3(-width - MathF.Abs(state.Anim1 * 0.1f), -width, -width), new Vector3(width)));
    }

    // 100FA6C0, 100FB4B0, 100FB3D0 and the box without history 100F9620: 1.5·|AX|·L² + (VE + VEN/2)·L
    // + max(SZ1, SZ3) + max(MV1, MV3) + OF + OFN/2, L = DU + DUN/2. The particles are born on the ring
    // of RI1 … RI2 (100F97A0), which the original leaves out; it is added here.
    private static ProceduralModelBounds ExpandRing(string parameters)
    {
        float du = 3, dun = 0, of = 0, ofn = 0, ve = 0, ven = 0, ri1 = 10, ri2 = 100;
        float sz1 = 10, sz3 = 10, mv1 = 0, mv3 = 0;
        var ax = Vector3.Zero;
        foreach (var parameter in ProceduralModelParameters.Parse(parameters))
        {
            var value = parameter.Value;
            switch (parameter.Key)
            {
                case "DU" or "DURATION": du = ObjectPlacement.ParseFloat(value); break;
                case "DUN" or "DURATIONNOISE": dun = ObjectPlacement.ParseFloat(value); break;
                case "OF" or "OFFSET": of = ObjectPlacement.ParseFloat(value); break;
                case "OFN" or "OFFSETNOISE": ofn = ObjectPlacement.ParseFloat(value); break;
                case "VE" or "VELOCITY": ve = ObjectPlacement.ParseFloat(value); break;
                case "VEN" or "VELOCITYNOISE": ven = ObjectPlacement.ParseFloat(value); break;
                case "AX" or "ACCELERATION": ax = ObjectPlacement.ParseVector(value); break;
                case "MOVE": mv1 = mv3 = ObjectPlacement.ParseFloat(value); break;
                case "MV1": mv1 = ObjectPlacement.ParseFloat(value); break;
                case "MV3": mv3 = ObjectPlacement.ParseFloat(value); break;
                case "SIZE": sz1 = sz3 = ObjectPlacement.ParseFloat(value); break;
                case "SZ1": sz1 = ObjectPlacement.ParseFloat(value); break;
                case "SZ3": sz3 = ObjectPlacement.ParseFloat(value); break;
                case "RI1": ri1 = ObjectPlacement.ParseFloat(value); break;
                case "RI2": ri2 = ObjectPlacement.ParseFloat(value); break;
            }
        }

        var life = du + (dun * 0.5f);
        var radius = (1.5f * ax.Length() * life * life) + (((ven * 0.5f) + ve) * life) + MathF.Max(sz1, sz3)
            + MathF.Max(mv1, mv3) + (ofn * 0.5f) + of + MathF.Max(MathF.Abs(ri1), MathF.Abs(ri2));
        var box = Cube(MathF.Abs(radius));
        return new(_ => box);
    }

    // The flag names of Particles' FL (off_10200C58 and off_10200D10); a name is its bit's position.
    private static readonly ImmutableArray<ImmutableArray<string>> ParticleFlagNames =
    [
        ["fadestill", "slowdown", "nohistory", "quads", "primcenter", "worldrot", "hflags", "spline", "align", "ctime", "erl",
            "ihflags", "nolod", "localaxx", "stopmotion", "noclampcolors", "showoverflow", "nochanneledcolornoise", "ets", "asq", "ae", "smo"],
        ["fs", "sd", "nh", "qd", "pc", "wr", "hf", "sp", "al", "ct", "fe", "ihf", "nl", "la", "sm", "ncc", "sof", "nccn", "ets", "asq", "ae", "smo"],
    ];

    private const int Slowdown = 0x2;
    private const int Quads = 0x8;
    private const int Align = 0x100;
    private const int LocalAxes = 0x2000;
    private const int StopMotion = 0x4000;
    private const int AlignSquare = 0x80000;
    private const int AlignExtended = 0x100000;
    private const int SmoothStop = 0x200000;

    /// <summary>
    /// Particles without history, as the server takes it (101169D0 with no state; keys 10117CB0,
    /// defaults 10115420, post-processing 10115040; analysis/work/stage57/research-particles.md §8): the
    /// path of a particle along its direction, the acceleration, then the shape, MV and the particle's
    /// own size on every side, shifted by LO. Р15, row 10: the acceleration moves a particle by a·age²
    /// (the original's box takes a·age²/2), the offset and the speed go by their signs, a particle
    /// reaches out to its triangle's or quad's corners (stretched along its velocity with al), not
    /// half its size; a cone of directions narrower than the full sphere is taken as the full sphere.
    /// </summary>
    private static ProceduralModelBounds Particles(string parameters)
    {
        float du = 3, dun = 0, of = 0, ofn = 0, ve = 0, ven = 0, smt = 0, sd = 0, ls = 1;
        float spa = 1, spb = 1, ofa = 0, ofb = 0, dofa = 0, dofb = 0;
        Vector3 lo = default, ax = default, axn = default, dis = default;
        Span<float> sizes = [10, 10, 10, 10];
        Span<float> moves = [0, 0, 0, 0];
        var flags = 0;
        foreach (var parameter in ProceduralModelParameters.Parse(parameters))
        {
            var value = parameter.Value;
            switch (parameter.Key)
            {
                case "DU": du = ObjectPlacement.ParseFloat(value); break;
                case "DUN": dun = ObjectPlacement.ParseFloat(value); break;
                case "OF": of = ObjectPlacement.ParseFloat(value); break;
                case "OFN": ofn = ObjectPlacement.ParseFloat(value); break;
                case "VE": ve = ObjectPlacement.ParseFloat(value); break;
                case "VEN": ven = ObjectPlacement.ParseFloat(value); break;
                case "SMT": smt = ObjectPlacement.ParseFloat(value); break;
                case "SD": sd = ObjectPlacement.ParseFloat(value); break;
                case "LO": lo = ObjectPlacement.ParseVector(value); break;
                case "AX": ax = ObjectPlacement.ParseVector(value); break;
                case "AXN": axn = ObjectPlacement.ParseVector(value); break;
                case "SPA": spa = ObjectPlacement.ParseFloat(value); break;
                case "SPB": spb = ObjectPlacement.ParseFloat(value); break;
                case "OFA": ofa = ObjectPlacement.ParseFloat(value); break;
                case "OFB": ofb = ObjectPlacement.ParseFloat(value); break;
                case "DOFA": dofa = ObjectPlacement.ParseFloat(value); break;
                case "DOFB": dofb = ObjectPlacement.ParseFloat(value); break;
                case "MV0" or "MV1" or "MV2" or "MV3": moves[parameter.Key[2] - '0'] = ObjectPlacement.ParseFloat(value); break;
                case "SZ0" or "SZ1" or "SZ2" or "SZ3": sizes[parameter.Key[2] - '0'] = ObjectPlacement.ParseFloat(value); break;
                case "DIS": dis = ObjectPlacement.ParseVector(value) * 10; break;
                case "LS": ls = ObjectPlacement.ParseFloat(value); break;
                case "FL": flags = ParticleFlags(value); break;
            }
        }

        // 10115040: ae or asq turn al on; a size over 15 turns the quads on (101179B0).
        if ((flags & (AlignExtended | AlignSquare)) != 0)
        {
            flags |= Align;
        }

        var largest = MathF.Max(MathF.Max(sizes[0], sizes[1]), MathF.Max(sizes[2], sizes[3]));
        if (largest > 15)
        {
            flags |= Quads;
        }

        // The longest life (+412) and what a particle's offset and speed can be.
        var life = du + (dun * 0.5f);
        ReadOnlySpan<float> offsets = [of - (MathF.Abs(ofn) * 0.5f), of + (MathF.Abs(ofn) * 0.5f)];
        ReadOnlySpan<float> speeds = [ve - (MathF.Abs(ven) * 0.5f), ve + (MathF.Abs(ven) * 0.5f)];

        // How far the speed carries (10114800): age without sd and sm; (τ − τ^k/k) at τ = 1 with sd,
        // k = 1/SD + 1; the stop at SMT/2 with sm, and with smo the stretch x − τ²/2 of −½ … 1.
        ReadOnlySpan<float> times = (flags & Slowdown) != 0 ? [1 / (1 + MathF.Max(sd, 0))]
            : (flags & StopMotion) == 0 ? [life]
            : (flags & SmoothStop) != 0 ? [1, -0.5f] : [MathF.Min(life, smt * 0.5f)];
        float nearest = 0, farthest = 0;
        foreach (var offset in offsets)
        {
            nearest = MathF.Min(nearest, offset);
            farthest = MathF.Max(farthest, offset);
            foreach (var speed in speeds)
            {
                foreach (var time in times)
                {
                    nearest = MathF.Min(nearest, offset + (speed * time));
                    farthest = MathF.Max(farthest, offset + (speed * time));
                }
            }
        }

        // Without SPA, SPB, OFA, OFB, DOFA and DOFB the direction is +X (10114F20); with them the
        // directions of a cone, here all of them.
        var directed = spa != 0 || spb != 0 || ofa != 0 || ofb != 0 || dofa != 0 || dofb != 0;
        var path = MathF.Max(-nearest, farthest);
        var min = directed ? new Vector3(-path) : new Vector3(nearest, 0, 0);
        var max = directed ? new Vector3(path) : new Vector3(farthest, 0, 0);

        // a = AX + (r − ½)·AXN, the particle moves a·age²: in the model's axes with la, otherwise in
        // the world's, so as a sphere in the model's (10115750).
        var squared = life * life;
        var lowest = (ax - (axn * 0.5f)) * squared;
        var highest = (ax + (axn * 0.5f)) * squared;
        if ((flags & LocalAxes) != 0)
        {
            min += Vector3.Min(Vector3.Zero, Vector3.Min(lowest, highest));
            max += Vector3.Max(Vector3.Zero, Vector3.Max(lowest, highest));
        }
        else
        {
            var reach = (ax.Length() + (axn.Length() * 0.5f)) * squared;
            min -= new Vector3(reach);
            max += new Vector3(reach);
        }

        // The particle itself (101179B0): a triangle reaches its corner c + 3u − v, a quad c ± u ± v,
        // u and v half its size; al stretches v along the velocity by |v|·LS·0.01.
        var half = MathF.Abs(largest) * 0.5f;
        var stretch = (flags & Align) != 0
            ? (MathF.Max(MathF.Abs(speeds[0]), MathF.Abs(speeds[1])) + (2 * MathF.Max(lowest.Length(), highest.Length()) / MathF.Max(life, 1e-6f))) * ls * 0.01f
            : 1;
        var corner = (flags & Quads) != 0
            ? half * MathF.Max(MathF.Sqrt(2), MathF.Sqrt(1 + (stretch * stretch)))
            : half * MathF.Max(MathF.Sqrt(10), MathF.Max(MathF.Sqrt(9 + (stretch * stretch)), MathF.Sqrt(1 + (9 * stretch * stretch))));
        var around = (MathF.Max(MathF.Max(dis.X, dis.Y), dis.Z) * 0.5f)
            + MathF.Max(MathF.Max(MathF.Abs(moves[0]), MathF.Abs(moves[1])), MathF.Max(MathF.Abs(moves[2]), MathF.Abs(moves[3])))
            + corner;
        var box = new Box3(min - new Vector3(around) + lo, max + new Vector3(around) + lo);
        return new(_ => box);
    }

    // sub_1000936A over both tables: tokens split by ' ', ',' and '+'; a number ORs in as it is, a name
    // matched ignoring case (10002AFA) sets its bit, an unknown one nothing — "CT" and "AL" in the data count.
    private static int ParticleFlags(string value)
    {
        var result = 0;
        foreach (var names in ParticleFlagNames)
        {
            result |= KeyFlags.Parse(value, names);
        }

        return result;
    }

    private static float MaxAbs(Vector3 value) => MathF.Max(MathF.Max(MathF.Abs(value.X), MathF.Abs(value.Y)), MathF.Abs(value.Z));
}
