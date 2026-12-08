using System.Numerics;
using Reclave.Engine;

namespace Reclave.Rendering;

/// <summary>
/// The stages of a batch, GameClasses.dll 10118740 and the functions it calls, in the original's order:
/// the order of the random numbers each stage takes decides the picture. A stage that takes them one
/// at a time steps a particle's seed by one; the SSE paths step only its low byte (100EBBC0, 100EB720,
/// 100EC2E0). analysis/work/stage57/research-particles.md §2.4.
/// </summary>
public sealed partial class ParticlesModel
{
    // 101179B0: the sine table index of an angle in radians, 65536 / 2π.
    private const double AngleToIndex = 10430.37835047045;

    // 1011E060 / 101179B0: the screen sizes of the four level-of-detail groups (× the viewport's scale).
    private static ReadOnlySpan<float> ScreenRates => [0.03125f, 0.0078125f, 0.0034722222f, 0.001953125f];

    private bool Batch(ParticleWorkspace w)
    {
        var p = Parameters;
        var history = w.History;

        // The history must reach back a life and up to now, or nothing of the system is drawn.
        if (history is not null)
        {
            if (history.Count == 0)
            {
                return false;
            }

            var floor = Math.Max(w.Time - (double)p.LifeAverage, 0);
            if (history[history.Tail].Time > floor || history[history.Head].Time < w.Time)
            {
                return false;
            }
        }

        Cull(w);
        if ((p.Flags & ParticleFlags.NoHistory) == 0 && history is not null)
        {
            HistoryFlags(w, history);
        }

        if (w.Count + w.Total >= p.MaxParticles)
        {
            w.Count = Math.Max(p.MaxParticles - w.Total, 0);
            w.Overflow = true;
        }

        var state = BatchState.None;
        if ((p.Setup & ParticleSetup.Offset) != 0)
        {
            RandomBytes(w, p.Offset, p.OffsetNoise, w.Path);
            state |= BatchState.Path;
        }

        if ((p.Setup & ParticleSetup.Speed) != 0)
        {
            Speeds(w, state);
            state |= BatchState.Path;
        }

        if (p.Shape == ParticleShape.Point || (p.Flags & ParticleFlags.PrimitiveCenter) == 0)
        {
            Directions(w);
        }

        if (p.Shape != ParticleShape.Point)
        {
            Shapes(w);
            state |= BatchState.Position;
        }

        if ((p.Setup & ParticleSetup.LocalOffset) != 0)
        {
            var offset = p.LocalOffset;
            for (var i = 0; i < w.Count; i++)
            {
                ref var position = ref w.Position[i];
                position = (state & BatchState.Position) != 0
                    ? position + new Vector4(offset, 0)
                    : new Vector4(offset, position.W);
            }

            state |= BatchState.Position;
        }

        Move(w, ref state);
        if ((p.Flags & ParticleFlags.Align) != 0 && (p.Setup & ParticleSetup.Speed) != 0)
        {
            for (var i = 0; i < w.Count; i++)
            {
                w.Velocity[i] = w.Velocity[i].X * w.Direction[i];
            }

            state |= BatchState.Velocity;
        }

        Transform(w, ref state);
        state |= BatchState.Position;
        Sizes(w);
        if ((p.Flags & ParticleFlags.NoLod) == 0)
        {
            ScreenLod(w);
        }

        if ((p.Rotation.Mode & ParticleBlockMode.None) == 0)
        {
            Rotations(w);
        }

        Colors(w);
        w.Output?.Invoke(w, state);
        Vertices(w, state);
        w.Total += w.Count;
        return true;
    }

    // 10117310: the particles that are not drawn go, and the alpha of the rest.
    private void Cull(ParticleWorkspace w)
    {
        var p = Parameters;
        if (w.Count == 0)
        {
            return;
        }

        // EP: a share of the births by the noise of the time of birth.
        if (p.EmitProbability < 1)
        {
            var a = (float)(p.EmitProbabilityFrequency * (double)0.60000002f);
            var b = (float)(p.EmitProbabilityFrequency * 1.5);
            var c = (float)(p.EmitProbabilityFrequency * (double)2.1000001f);
            for (var i = 0; i < w.Count;)
            {
                var birth = w.Birth[i];
                var sum = (float)((NoiseTables.Effect(a * birth) - 0.5) * 0.5);
                sum = (float)(((NoiseTables.Effect(b * birth) - 0.5) * 0.25) + sum);
                var n = ((((NoiseTables.Effect(c * birth) - 0.5) * 0.125) + sum) * (double)1.3714286f) + 0.5;
                if (Clamp01(n) <= p.EmitProbability)
                {
                    i++;
                }
                else
                {
                    w.Remove(i);
                }
            }
        }

        for (var i = 0; i < w.Count;)
        {
            if (w.Age[i] >= 0)
            {
                i++;
            }
            else
            {
                w.Remove(i);
            }
        }

        if (w.Count == 0)
        {
            return;
        }

        // A particle's life by its first random number; past it, it is gone.
        RandomBytes(w, p.Duration, p.DurationNoise, w.Tau);
        for (var i = 0; i < w.Count;)
        {
            if (w.Age[i] <= w.Tau[i])
            {
                i++;
            }
            else
            {
                w.Remove(i);
            }
        }

        if (w.Count == 0)
        {
            return;
        }

        for (var i = 0; i < w.Count; i++)
        {
            // Р15 row 9: the exact reciprocal of the life, not rcpps.
            w.Tau[i] = (float)(w.Age[i] * (double)(1f / w.Tau[i]));
            w.Alpha[i] = w.Fade;
            if (w.Age[i] < p.FadeIn)
            {
                w.Alpha[i] = (float)(p.FadeInInverse * (double)w.Alpha[i] * w.Age[i]);
            }
        }

        if (p.EmitStop > 0)
        {
            for (var i = 0; i < w.Count;)
            {
                if (w.Birth[i] < 0 || w.Birth[i] > p.EmitStop)
                {
                    w.Remove(i);
                }
                else
                {
                    i++;
                }
            }
        }

        if (w.Count == 0)
        {
            return;
        }

        if ((p.Flags & ParticleFlags.NoLod) == 0)
        {
            for (var i = 0; i < w.Count; i++)
            {
                w.Alpha[i] = (float)(w.Lod[Group(w.Id[i])] * (double)w.Alpha[i]);
            }
        }

        var alpha = p.Alpha;
        if ((alpha.Mode & ParticleBlockMode.Linear) != 0)
        {
            for (var i = 0; i < w.Count;)
            {
                w.Alpha[i] = (float)(((((double)alpha.V2 - alpha.V0) * w.Tau[i]) + alpha.V0) * w.Alpha[i]);
                if (w.Alpha[i] > 0)
                {
                    i++;
                }
                else
                {
                    w.Remove(i);
                }
            }
        }
        else if ((alpha.Mode & ParticleBlockMode.Constant) != 0)
        {
            for (var i = 0; i < w.Count;)
            {
                w.Alpha[i] = alpha.V0 * w.Alpha[i];
                if (w.Alpha[i] > 0)
                {
                    i++;
                }
                else
                {
                    w.Remove(i);
                }
            }
        }

        // fs: the emitter's speed at birth; without a history (the original reads none there) no fade.
        if ((p.Flags & ParticleFlags.FadeStill) != 0 && w.History is { } history)
        {
            for (var i = 0; i < w.Count;)
            {
                var speed = history.VelocityAt(w.Birth[i]).Length() / (double)p.FadeStillSpeed;
                w.Alpha[i] = (float)(Clamp01(speed) * (double)w.Alpha[i]);
                if (w.Alpha[i] > 0)
                {
                    i++;
                }
                else
                {
                    w.Remove(i);
                }
            }
        }
    }

    // 10112F50: hf keeps the particles born while the carrier's flag was not 0, ihf those born while it was.
    private void HistoryFlags(ParticleWorkspace w, ParticleHistory history)
    {
        var flags = Parameters.Flags;
        for (var i = 0; i < w.Count;)
        {
            var flag = history.FlagAt(w.Birth[i]);
            if (((flags & ParticleFlags.HistoryFlags) != 0 && flag == 0) || ((flags & ParticleFlags.InverseHistoryFlags) != 0 && flag != 0))
            {
                w.Remove(i);
            }
            else
            {
                i++;
            }
        }
    }

    // 10114800: the speed of VE and the path it makes — with sm the motion stops (by the smooth
    // formula with smo), with sd it slows down; the speed goes to the velocity's x.
    private void Speeds(ParticleWorkspace w, BatchState state)
    {
        var p = Parameters;
        var add = (state & BatchState.Path) != 0;
        if ((p.Flags & ParticleFlags.StopMotion) != 0)
        {
            RandomBytes(w, p.Speed, p.SpeedNoise, w.Speed);
            for (var i = 0; i < w.Count; i++)
            {
                var speed = w.Speed[i];
                var x = Clamp01(p.StopTimeInverse * (double)w.Age[i]);
                double path;
                if ((p.Flags & ParticleFlags.SmoothStop) != 0)
                {
                    // smo with τ where the stop's own x would be — the original's.
                    path = (x - (w.Tau[i] * (double)w.Tau[i] * 0.5)) * speed;
                    w.Velocity[i].X = (float)((1.0 - x) * speed);
                }
                else
                {
                    var half = p.StopTime * 0.5;
                    var travelled = w.Age[i] - (x * (double)x * p.StopTime * 0.5);
                    travelled = Math.Max(Math.Min(travelled, half), 0);
                    path = travelled * speed;
                    w.Velocity[i].X = (float)((1.0 - ((p.StopTimeInverse + (double)p.StopTimeInverse) * travelled)) * speed);
                }

                w.Path[i] = (float)(add ? path + w.Path[i] : path);
            }
        }
        else if ((p.Flags & ParticleFlags.Slowdown) == 0)
        {
            RandomBytes(w, p.Speed, p.SpeedNoise, w.Speed);
            for (var i = 0; i < w.Count; i++)
            {
                w.Path[i] = add ? (w.Speed[i] * w.Age[i]) + w.Path[i] : (float)(w.Age[i] * (double)w.Speed[i]);
                w.Velocity[i].X = w.Speed[i];
            }
        }
        else
        {
            for (var i = 0; i < w.Count; i++)
            {
                var speed = (float)(((Rand(w.Seed[i]++) - 0.5) * p.SpeedNoise) + p.Speed);
                var tau = (double)w.Tau[i];
                var velocity = (tau - (Math.Pow(tau, p.SlowdownPower) * p.SlowdownPowerInverse)) / w.Age[i] * speed;
                var path = velocity * w.Age[i];
                w.Path[i] = (float)(add ? path + w.Path[i] : path);
                w.Velocity[i].X = (float)velocity;
            }
        }
    }

    // 10114F20: a direction per particle in the cone of SPA/OFA/DOFA and SPB/OFB/DOFB (in turns), or +X.
    private void Directions(ParticleWorkspace w)
    {
        var p = Parameters;
        if ((p.Setup & ParticleSetup.Directions) == 0)
        {
            for (var i = 0; i < w.Count; i++)
            {
                w.Direction[i] = new Vector4(1, 0, 0, 1);
            }

            return;
        }

        for (var i = 0; i < w.Count; i++)
        {
            var birth = (float)(w.Time - (double)w.Age[i]);
            var seed = w.Seed[i];
            w.Seed[i] = seed + 2;
            var a = (float)(((Rand(seed) - 0.5) * p.SpreadA) + (birth * (double)p.DriftA) + p.OffsetA);
            var b = (float)(((Rand(seed + 1) - 0.5) * p.SpreadB) + (birth * (double)p.DriftB) + p.OffsetB);
            var direction = DirectionOf(a, b);
            w.Direction[i] = new Vector4(direction, w.Direction[i].W);
        }
    }

    // 101185A0: the shape's point, scaled by DIS, is the place; with pc also the direction, as
    // normalize(point, 1) — not of unit length.
    private void Shapes(ParticleWorkspace w)
    {
        var p = Parameters;
        var scaled = (p.Setup & ParticleSetup.ShapeScale) != 0;
        var center = (p.Flags & ParticleFlags.PrimitiveCenter) != 0;
        for (var i = 0; i < w.Count; i++)
        {
            ShapePoint(w, ref w.Seed[i]);
            var point = scaled ? w.ShapePoint * p.ShapeSize : w.ShapePoint;
            if (scaled)
            {
                w.ShapePoint = point;
            }

            w.Position[i] = new Vector4(point, 1);
            if (center)
            {
                var length = Math.Sqrt((1.0 * 1) + (point.Z * (double)point.Z) + (point.Y * (double)point.Y) + (point.X * (double)point.X));
                w.Direction[i] = length == 0 ? Vector4.Zero : new Vector4(point, 1) * (float)(1.0 / length);
            }
        }
    }

    // 10113BA0 for the system's shape into the workspace's point.
    private void ShapePoint(ParticleWorkspace w, ref int seed) =>
        w.ShapePoint = ShapePointOf(Parameters.Shape, Parameters.Hollow, ref seed, w.ShapePoint);

    /// <summary>
    /// 10113BA0: a point of a shape in the cube −½…½ from the MFloat table at <paramref name="seed"/>,
    /// which it steps; tetraid and unknown shapes write none and give <paramref name="previous"/>.
    /// </summary>
    internal static Vector3 ShapePointOf(ParticleShape shape, bool hollow, ref int seed, Vector3 previous)
    {
        switch (shape, hollow)
        {
            case (ParticleShape.Cube, false):
                {
                    var point = new Vector3(Rand(seed) - 0.5f, Rand(seed + 1) - 0.5f, Rand(seed + 2) - 0.5f);
                    seed += 3;
                    return point;
                }

            case (ParticleShape.Cube, true):
                {
                    var u = Rand(seed) - 0.5f;
                    var v = Rand(seed + 1) - 0.5f;
                    var face = CellOf((float)(Rand(seed + 2) * (double)5.9899998f));
                    seed += 3;
                    return face switch
                    {
                        0 => new Vector3(0.5f, u, v),
                        1 => new Vector3(-0.5f, u, v),
                        2 => new Vector3(u, 0.5f, v),
                        3 => new Vector3(u, -0.5f, v),
                        4 => new Vector3(u, v, 0.5f),
                        5 => new Vector3(u, v, -0.5f),
                        _ => previous,
                    };
                }

            case (ParticleShape.Sphere, false):
                {
                    var direction = DirectionOf(Rand(seed + 1) - 0.5f, Rand(seed) - 0.5f);
                    var r = Rand(seed + 2);
                    seed += 3;
                    var k = Math.Sqrt(1.0 - ((1.0 - r) * (1.0 - r))) * 0.5;
                    return new Vector3((float)(k * direction.X), (float)(k * direction.Y), (float)(k * direction.Z));
                }

            case (ParticleShape.Sphere, true):
                {
                    var direction = DirectionOf(Rand(seed + 1) - 0.5f, Rand(seed) - 0.5f);
                    seed += 2;
                    return direction * 0.5f;
                }

            case (ParticleShape.Tube, _):
                return Tube(ref seed);
            case (ParticleShape.Cylinder, false):
                {
                    var z = Rand(seed) - 0.5f;
                    seed++;
                    return Disc(ref seed, z);
                }

            case (ParticleShape.Cylinder, true):
                {
                    var face = CellOf((float)(Rand(seed) * (double)3.99f));
                    seed++;
                    return face switch
                    {
                        0 => Disc(ref seed, 0.5f),
                        1 => Disc(ref seed, -0.5f),
                        _ => Tube(ref seed),
                    };
                }

            case (ParticleShape.Pyramid, _):
                return Vector3.Zero;
            default:
                return previous;
        }
    }

    // 10113A10: a point of the tube's wall.
    private static Vector3 Tube(ref int seed)
    {
        var a = Rand(seed) - 0.5f;
        var direction = DirectionOf(a, 0) * 0.5f;
        var z = Rand(seed + 1) - 0.5f;
        seed += 2;
        return direction with { Z = z };
    }

    // 101136D0: a point of a disc at height z.
    private static Vector3 Disc(ref int seed, float z)
    {
        var direction = DirectionOf(Rand(seed) - 0.5f, 0);
        var r = Rand(seed + 1);
        seed += 2;
        var k = Math.Sqrt(1.0 - ((1.0 - r) * (1.0 - r))) * 0.5;
        return new Vector3((float)(k * direction.X), (float)(k * direction.Y), z);
    }

    // MV: the path along the direction makes the place, then the offset of the MV block — by the noise
    // at MV4 or by three random numbers — between the lines MV0 → MV2 and MV1 → MV3 over the life.
    private void Move(ParticleWorkspace w, ref BatchState state)
    {
        var p = Parameters;
        var move = p.Move;
        if ((state & BatchState.Path) != 0)
        {
            for (var i = 0; i < w.Count; i++)
            {
                var along = w.Direction[i] * w.Path[i];
                w.Position[i] = (state & BatchState.Position) != 0 ? w.Position[i] + along : along;
            }

            state |= BatchState.Position;
            if ((move.Mode & ParticleBlockMode.None) != 0)
            {
                return;
            }
        }
        else if ((move.Mode & ParticleBlockMode.None) != 0)
        {
            return;
        }

        var noise = (move.Mode & ParticleBlockMode.Noise) != 0;
        for (var i = 0; i < w.Count; i++)
        {
            ref var seed = ref w.Seed[i];
            var tau = w.Tau[i];
            Vector3 offset;
            if (noise)
            {
                var shift = (float)((Rand(seed++) * (double)p.NoiseShift) + w.Time);
                var x = NoiseTables.Effect((float)(((Rand(seed++) * (double)move.Scale) + shift) * move.Frequency));
                var y = NoiseTables.Effect((float)(((Rand(seed++) * (double)move.Scale) + shift) * move.Frequency));
                var z = NoiseTables.Effect((float)(((Rand(seed++) * (double)move.Scale) + shift) * move.Frequency));
                offset = new Vector3(move.At(tau, x), move.At(tau, y), move.At(tau, z));
            }
            else
            {
                seed++;
                var x = Rand(seed++);
                var y = Rand(seed++);
                var z = Rand(seed++);
                offset = new Vector3(move.At(tau, x), move.At(tau, y), move.At(tau, z));
            }

            ref var position = ref w.Position[i];
            position = (state & BatchState.Position) != 0 ? position + new Vector4(offset, 0) : new Vector4(offset, 1);
        }

        state |= BatchState.Position;
    }

    // The emitter's matrix on every particle, with the acceleration AX + (r − ½)·AXN as a·age² and its
    // velocity 2·a·age: the current matrix with nh, otherwise the history's at the particle's birth;
    // with ae the emitter's speed then · (0.5 − LS). Velocity is only ever there with a place (VE makes
    // a path), so the original's branches for a velocity without a place are not reached.
    private void Transform(ParticleWorkspace w, ref BatchState state)
    {
        var p = Parameters;
        var flags = p.Flags;
        var placed = (state & BatchState.Position) != 0;
        var moving = (state & BatchState.Velocity) != 0;
        var noHistory = (flags & ParticleFlags.NoHistory) != 0;
        var align = (flags & ParticleFlags.Align) != 0;
        var extended = (flags & ParticleFlags.AlignExtended) != 0 && align;
        var history = w.History;
        ref readonly var emitter = ref w.Emitter;
        var emitterAt = emitter.Translation;
        var factor = p.EmitterSpeedFactor;

        if ((p.Setup & ParticleSetup.Acceleration) == 0)
        {
            for (var i = 0; i < w.Count; i++)
            {
                ref var position = ref w.Position[i];
                ref var velocity = ref w.Velocity[i];
                if (noHistory || history is null)
                {
                    position = new Vector4(placed ? Vector3.Transform(Xyz(position), emitter) : emitterAt, 1);
                }
                else if (extended)
                {
                    Vector3 speed;
                    if (placed)
                    {
                        (var matrix, speed) = history.MatrixAt(w.Birth[i]);
                        position = new Vector4(Vector3.Transform(Xyz(position), matrix), 1);
                        velocity = new Vector4((moving ? Vector3.TransformNormal(Xyz(velocity), matrix) : Vector3.Zero) + (speed * factor), moving ? velocity.W : 1);
                    }
                    else
                    {
                        (var at, speed) = history.PositionAt(w.Birth[i]);
                        position = new Vector4(at, position.W);
                        velocity = new Vector4(speed * factor, 1);
                    }
                }
                else if (align && moving)
                {
                    var (matrix, _) = history.MatrixAt(w.Birth[i]);
                    position = new Vector4(Vector3.Transform(Xyz(position), matrix), 1);
                    velocity = new Vector4(Vector3.TransformNormal(Xyz(velocity), matrix), velocity.W);
                }
                else
                {
                    position = placed
                        ? new Vector4(Vector3.Transform(Xyz(position), history.MatrixAt(w.Birth[i]).Matrix), 1)
                        : new Vector4(history.PositionAt(w.Birth[i]).Position, position.W);
                }
            }

            if (extended && !noHistory && history is not null)
            {
                state |= BatchState.Velocity;
            }

            return;
        }

        var local = (flags & ParticleFlags.LocalAxes) != 0;
        for (var i = 0; i < w.Count; i++)
        {
            ref var position = ref w.Position[i];
            ref var velocity = ref w.Velocity[i];
            var r = Rand(w.Seed[i]++) - 0.5f;
            var acceleration = new Vector3(
                (float)((r * (double)p.AccelerationNoise.X) + p.Acceleration.X),
                (float)((r * (double)p.AccelerationNoise.Y) + p.Acceleration.Y),
                (float)((r * (double)p.AccelerationNoise.Z) + p.Acceleration.Z));
            var age = w.Age[i];
            var age2 = age * age;
            var useHistory = !noHistory && history is not null;

            // The matrix of the particle: the current one, or the history's at its birth — which, with
            // la and no place, only turns al's acceleration; the place is then the current emitter's.
            var matrix = emitter;
            var speed = Vector3.Zero;
            if (useHistory && (placed || (local && align)))
            {
                (matrix, speed) = history!.MatrixAt(w.Birth[i]);
            }

            Vector3 velocityAcceleration;
            if (local)
            {
                // The acceleration in the emitter's axes: added before the matrix, or turned by it.
                var turned = Vector3.TransformNormal(acceleration, align ? matrix : emitter);
                position = placed
                    ? new Vector4(Vector3.Transform(Xyz(position) + (acceleration * age2), matrix), 1)
                    : new Vector4(emitterAt + (turned * age2), 1);
                velocityAcceleration = turned;
            }
            else
            {
                // The acceleration in the world's axes, after the matrix.
                Vector3 at;
                if (placed)
                {
                    at = Vector3.Transform(Xyz(position), matrix);
                }
                else if (useHistory)
                {
                    (at, speed) = history!.PositionAt(w.Birth[i]);
                }
                else
                {
                    at = emitterAt;
                }

                position = new Vector4(at + (acceleration * age2), 1);
                velocityAcceleration = acceleration;
            }

            if (align)
            {
                var result = (moving ? Vector3.TransformNormal(Xyz(velocity), matrix) : Vector3.Zero) + (velocityAcceleration * age * 2);
                if (extended && useHistory)
                {
                    result += speed * factor;
                }

                velocity = new Vector4(result, moving ? velocity.W : 1);
            }
        }

        if (align)
        {
            state |= BatchState.Velocity;
        }
    }

    // 10112FE0: the size by the SZ block over the life — or, with ets in an effect of a duration, by
    // the moment of birth within it.
    private void Sizes(ParticleWorkspace w)
    {
        var p = Parameters;
        var size = p.Size;
        var byBirth = (p.Flags & ParticleFlags.EffectTimeSize) != 0 && w.Duration > 0;
        for (var i = 0; i < w.Count; i++)
        {
            var t = byBirth ? (float)((w.Time - (double)w.Age[i]) * w.DurationInverse) : w.Tau[i];
            if ((size.Mode & ParticleBlockMode.Constant) != 0)
            {
                w.Size[i] = size.V0;
            }
            else if ((size.Mode & ParticleBlockMode.Linear) != 0)
            {
                w.Size[i] = (float)((((double)size.V2 - size.V0) * t) + size.V0);
            }
            else if ((size.Mode & ParticleBlockMode.Random) != 0)
            {
                w.Size[i] = size.At(t, Rand(w.Seed[i]++));
            }
            else if (byBirth)
            {
                // 100FA280: the shift stored, then times the frequency.
                var shift = (float)((Rand(w.Seed[i]++) * (double)p.NoiseShift) + w.Time);
                w.Size[i] = size.At(t, NoiseTables.Effect(shift * size.Frequency));
            }
            else
            {
                var x = (float)(((Rand(w.Seed[i]++) * (double)p.NoiseShift) + w.Time) * size.Frequency);
                w.Size[i] = size.At(t, NoiseTables.Effect(x));
            }
        }
    }

    // 10118740 after the sizes: particles too large on the screen for their group go, or fade, so
    // that big ones thin out close up; those behind the camera's plane go.
    private void ScreenLod(ParticleWorkspace w)
    {
        var align = (Parameters.Flags & ParticleFlags.Align) != 0;
        for (var i = 0; i < w.Count;)
        {
            var depth = Vector3.Dot(Xyz(w.Position[i]) - w.Eye, w.CameraZ);
            if (depth < 1)
            {
                w.Remove(i);
                continue;
            }

            var group = Group(w.Id[i]);
            if (group < 4)
            {
                var size = w.Size[i] * (double)w.Size[i];
                if (align)
                {
                    size *= Xyz(w.Velocity[i]).Length() * (double)Parameters.Stretch;
                }

                var inverse = 1.0 / depth;
                var m = inverse * (w.ViewportScale * ScreenRates[group]) * inverse * size;
                if (m > 2.53125)
                {
                    w.Remove(i);
                    continue;
                }

                if (m > 1.53125)
                {
                    w.Alpha[i] = (float)((1 - Clamp01(m - 1.53125)) * w.Alpha[i]);
                }
            }

            i++;
        }
    }

    // 10118740: the rotation between the lines RT0 → RT2 and RT1 → RT3 by the noise — whatever the
    // block's mode; at RT4 = 0 the noise is the table's first value.
    private void Rotations(ParticleWorkspace w)
    {
        var p = Parameters;
        var rotation = p.Rotation;
        for (var i = 0; i < w.Count; i++)
        {
            var shift = (float)(((Rand(w.Seed[i]++) * (double)p.NoiseShift) + w.Time) * rotation.Frequency);
            w.Rotation[i] = rotation.At(w.Tau[i], NoiseTables.Effect(shift));
        }
    }

    // 10114DC0: the colour with its noise — per channel by four random numbers, or one for all with
    // nccn — the alpha times the colour's, packed as ARGB; ncc makes every particle white and opaque.
    private void Colors(ParticleWorkspace w)
    {
        var p = Parameters;
        if ((p.Setup & ParticleSetup.ColorNoise) != 0)
        {
            var single = (p.Flags & ParticleFlags.NoChanneledColorNoise) != 0;
            var table = MFloatRandom.Table;
            for (var i = 0; i < w.Count; i++)
            {
                var seed = w.Seed[i];
                var index = seed & (MFloatRandom.Count - 1);
                var r = single
                    ? new Vector4(table[index])
                    : new Vector4(table[index], table[index + 1], table[index + 2], table[index + 3]);
                w.ColorF[i] = ((r + new Vector4(-0.5f)) * p.ColorNoise) + p.Color;
                w.Seed[i] = (seed & ~0xFF) | ((seed + (single ? 1 : 4)) & 0xFF);
            }
        }
        else
        {
            for (var i = 0; i < w.Count; i++)
            {
                w.ColorF[i] = p.Color;
            }
        }

        if ((p.Flags & ParticleFlags.NoClampColors) != 0)
        {
            for (var i = 0; i < w.Count; i++)
            {
                w.Color[i] = uint.MaxValue;
            }

            return;
        }

        for (var i = 0; i < w.Count; i++)
        {
            ref var color = ref w.ColorF[i];
            color.W = (float)(w.Alpha[i] * (double)color.W);
            w.Color[i] = PackArgb(color);
        }
    }

    // 101179B0: the corners of every particle — a triangle (0,0) (2,0) (0,2) or with quads a quad —
    // facing the camera, turned by the rotation; with al stretched along the velocity (· LS), with
    // asq turning to a square as the velocity points at the camera.
    private void Vertices(ParticleWorkspace w, BatchState state)
    {
        var p = Parameters;
        if (w.Count == 0)
        {
            return;
        }

        var quads = (p.Flags & ParticleFlags.Quads) != 0;
        var turned = (p.Rotation.Mode & ParticleBlockMode.None) == 0;
        var corners = w.AddBatch(w.Count, quads ? 4 : 3);
        var stride = quads ? 4 : 3;
        if ((p.Flags & ParticleFlags.Align) == 0 || (state & BatchState.Velocity) == 0)
        {
            for (var i = 0; i < w.Count; i++)
            {
                var c = corners.Slice(i * stride, stride);
                if (quads && !turned)
                {
                    // 100EC6D0: the axes halved first, then by the size (SSE).
                    var u = w.Size[i] * (w.CameraX * 0.5f);
                    var v = w.Size[i] * (w.CameraY * 0.5f);
                    QuadCorners(c, Xyz(w.Position[i]), u, v);
                }
                else
                {
                    Corners(w, i, c, quads, turned, w.CameraX, w.CameraY);
                }
            }

            return;
        }

        var square = (p.Flags & ParticleFlags.AlignSquare) != 0;
        for (var i = 0; i < w.Count; i++)
        {
            w.Velocity[i] *= p.Stretch;
            var velocity = Xyz(w.Velocity[i]);
            var along = Normalize(velocity);
            var side = Normalize(Vector3.Cross(along, w.CameraZ));
            if (square)
            {
                var view = Normalize(Xyz(w.Position[i]) - w.Eye);
                var k = Math.Abs(Vector3.Dot(view, along));
                var across = Vector3.Cross(view, side);
                velocity = ((across - velocity) * k) + velocity;
            }

            Corners(w, i, corners.Slice(i * stride, stride), quads, turned, side, velocity);
        }
    }

    // 10113C70 / 10113DA0 (triangles) and 10113FD0 / 10114100 (quads): u and v half the size along
    // the two axes, turned by the rotation by the sine table.
    private static void Corners(ParticleWorkspace w, int i, Span<Vector3> c, bool quads, bool turned, Vector3 a, Vector3 b)
    {
        var half = w.Size[i] * 0.5f;
        Vector3 u, v;
        if (turned)
        {
            var (sin, cos) = RotationSinCos(w.Rotation[i]);
            u = ((cos * a) - (sin * b)) * half;
            v = ((sin * a) + (cos * b)) * half;
        }
        else
        {
            u = half * a;
            v = half * b;
        }

        var center = Xyz(w.Position[i]);
        if (quads)
        {
            QuadCorners(c, center, u, v);
            return;
        }

        c[0] = center - u - v;
        c[1] = (u * 3) + center - v;
        c[2] = center - u + (v * 3);
    }

    private static void QuadCorners(Span<Vector3> c, Vector3 center, Vector3 u, Vector3 v)
    {
        c[0] = center - u - v;
        c[1] = center + u - v;
        c[2] = center + u + v;
        c[3] = center - u + v;
    }

    /// <summary>
    /// The sine and cosine of a rotation in radians as 101179B0's corner functions read them: the
    /// angle in 16-bit steps of a turn by fistp, the high byte an entry of the MFloat sine table,
    /// the low byte blending to the next; the cosine a quarter turn on.
    /// </summary>
    internal static (float Sin, float Cos) RotationSinCos(float radians) => TableSinCos(Fistp(radians * AngleToIndex));

    /// <summary>
    /// 101133C0: the direction of the angles <paramref name="a"/> (about Z) and <paramref name="b"/>
    /// (up from the XY plane) in turns, by the MFloat sine table: (cos a·cos b, sin a·cos b, sin b).
    /// </summary>
    internal static Vector3 DirectionOf(float a, float b)
    {
        var (sinA, cosA) = TableSinCos(Fistp((float)((a + (double)a) * Math.PI) * AngleToIndex));
        var (sinB, cosB) = TableSinCos(Fistp((float)((b + (double)b) * Math.PI) * AngleToIndex));
        return new Vector3((float)(cosA * (double)cosB), (float)(sinA * (double)cosB), sinB);
    }

    private static (float Sin, float Cos) TableSinCos(int index)
    {
        var high = (index & 0xFFFF) >> 8;
        var low = (double)(index & 0xFF);
        var table = MFloatRandom.Sine;
        var sin = (float)(((table[(high + 1) & 0xFF] - (double)table[high]) * low * 0.00390625) + table[high]);
        var cosBase = (double)table[(high + 64) & 0xFF];
        var cos = (float)(((table[(high + 65) & 0xFF] - cosBase) * low * 0.00390625) + cosBase);
        return (sin, cos);
    }

    // 100EBBC0 (SSE): base + (r − ½)·scale from each particle's seed, stepping only its low byte.
    private static void RandomBytes(ParticleWorkspace w, float baseValue, float scale, float[] output)
    {
        for (var i = 0; i < w.Count; i++)
        {
            var seed = w.Seed[i];
            output[i] = ((Rand(seed) + -0.5f) * scale) + baseValue;
            w.Seed[i] = (seed & ~0xFF) | ((seed + 1) & 0xFF);
        }
    }

    /// <summary>SIMD_ConvertRGBA (SSE): each channel rounded to the nearest even integer and saturated to 0…255, as ARGB.</summary>
    internal static uint PackArgb(Vector4 rgba)
    {
        static uint Channel(float value)
        {
            var rounded = Math.Round((double)value, MidpointRounding.ToEven);
            return (uint)Math.Clamp(rounded, 0, 255);
        }

        return (Channel(rgba.W) << 24) | (Channel(rgba.X) << 16) | (Channel(rgba.Y) << 8) | Channel(rgba.Z);
    }

    // The group of a particle's id: its lowest set bit of 0…3, else 4.
    private static int Group(int id) => (id & 1) != 0 ? 0 : (id & 2) != 0 ? 1 : (id & 4) != 0 ? 2 : (id & 8) != 0 ? 3 : 4;

    private static float Rand(int index) => MFloatRandom.GetRand(index);

    private static Vector3 Xyz(Vector4 v) => new(v.X, v.Y, v.Z);

    // 100161C0.
    private static Vector3 Normalize(Vector3 v)
    {
        var length = Math.Sqrt((v.Z * (double)v.Z) + (v.Y * (double)v.Y) + (v.X * (double)v.X));
        return length == 0 ? Vector3.Zero : v * (float)(1.0 / length);
    }
}
