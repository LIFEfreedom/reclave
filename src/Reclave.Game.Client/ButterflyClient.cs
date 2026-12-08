using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;

namespace Reclave.Game.Client;

/// <summary>
/// The client of <c>model_butterfly</c> (GameClasses.dll: refresh 10061190, drawing 100611C0, the flight
/// CButterfly 10060EC0 … 10060100; analysis/work/stage57/research-butterfly-spec.md). The server only
/// places it; every client flies its own copy from there, a step of 0.05 s a tick: flying about with
/// random jerks and noise, holding its height above the ground by a trace every 5 steps, bouncing off
/// what is ahead, landing on a surface it nears once its flight time is over, sitting there until a
/// character comes within 96 or its sitting time is over, and taking off again. The random numbers
/// run from the object's index, so the flight is the same on every client that saw the same ticks.
/// The model is drawn with anim0 10 and the wing phase as time0. Remake choices: the original's first
/// flight time reads its random index before setting it (heap garbage), the remake reads the index;
/// characters near are found by their boxes (SelectBox) rather than by a box-shaped state.
/// </summary>
public sealed class ButterflyClient : ClientClass
{
    /// <summary>The model's size, the anim0 the drawing passes (100611C0).</summary>
    public const short Size = 10;

    /// <summary>#30: its flight decides where it is, so a butterfly out of view keeps flying (the original froze it).</summary>
    public override bool RefreshesOutOfView => true;

    public override void OnRefresh(ClientObject obj, ClientWorld world)
    {
        var butterfly = Of(obj, world);
        butterfly.Step(world, obj, TickTime.Seconds);
    }

    public override bool TryPlace(ClientObject obj, ClientWorld world, out Matrix4x4 matrix)
    {
        if (obj.ClassData is Butterfly butterfly)
        {
            matrix = butterfly.Matrix;
            return true;
        }

        matrix = default;
        return false;
    }

    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (obj.Core.Model0 == 0)
        {
            return;
        }

        var butterfly = Of(obj, world);
        sink.AddModel(obj.Core.Model0, world.InterpolatedMatrix(obj), new ModelAnimation
        {
            Time0 = butterfly.Wing(world.Fraction * TickTime.Seconds),
            Anim0 = Size,
            Anim1 = obj.Core.Anim1,
            Slot = 0,
            Instance = obj.ModelInstance(0),
            ClientData = butterfly,
        });
    }

    private static Butterfly Of(ClientObject obj, ClientWorld world)
    {
        if (obj.ClassData is not Butterfly butterfly)
        {
            butterfly = new Butterfly(obj.CoreMatrix, obj.Index);
            obj.ClassData = butterfly;
        }

        return butterfly;
    }

    /// <summary>A hit of the flight's trace (1005F780): one unit off the surface, its normal, the distance.</summary>
    private readonly record struct Hit(Vector3 Position, Vector3 Normal, float Distance);

    /// <summary>CButterfly (0xB8 bytes).</summary>
    private sealed class Butterfly
    {
        private const int Flying = 1;
        private const int Landing = 2;
        private const int TakingOff = 3;
        private const int Sitting = 4;

        private float _clock;
        private Vector3 _position;
        private Vector3 _velocity;
        private Vector3 _heading;
        private bool _impulsePending;
        private Vector3 _impulse;
        private int _substep;
        private int _heightCountdown;
        private float _wingPhase;
        private float _wingRate;
        private int _state;
        private float _stateTime;
        private float _duration;
        private Vector3 _landing;
        private Vector3 _landingDirection;
        private Vector3 _landingNormal;
        private int _random;

        // 10060EC0.
        public Butterfly(in Matrix4x4 matrix, int index)
        {
            _position = matrix.Translation;
            _velocity = new Vector3(matrix.M11, matrix.M12, matrix.M13);
            _heading = _velocity;
            _state = Flying;
            _duration = (float)((MFloatRandom.GetRand(index) * 25.0) + 5.0);
            _random = index;
            Matrix = matrix;
        }

        /// <summary>Where the last step put the butterfly (1005FB80, the world's SetPosition).</summary>
        public Matrix4x4 Matrix { get; private set; }

        private float Rand() => MFloatRandom.GetRand(_random++);

        /// <summary>1005F410: the wings' phase a fraction of a tick on — a triangle wave of the phase, ×5 (≤ 1) sitting.</summary>
        public float Wing(float fraction)
        {
            var p = (float)((fraction * (double)_wingRate) + _wingPhase);
            var x = p - (double)Cell(p);
            if (x >= 0.5)
            {
                x = 1.0 - x;
            }

            var w = x + x;
            if (_state == Sitting)
            {
                w *= 5;
                if (w > 1)
                {
                    return 1;
                }
            }

            return (float)w;
        }

        // 10060100.
        public void Step(ClientWorld world, ClientObject obj, float dt)
        {
            _clock += dt;
            _stateTime = (float)(dt + (double)_stateTime);
            var draw = _position;
            var length = _velocity.Length();
            var direction = length > 0 ? _velocity * (1 / length) : Vector3.Zero;
            var down = new Vector3(0, 0, -1);
            var alive = _stateTime <= _duration;
            var u = _stateTime / (double)_duration;
            var blend = 0f;
            switch (_state)
            {
                case Flying:
                    _wingRate = 5;
                    if (_substep > 0)
                    {
                        var f = (float)(1.0 - (_substep * 0.16666667));
                        draw = _position + (f * _velocity);
                        _substep--;
                        break;
                    }

                    _substep = 5;
                    var old = _velocity;
                    _position += _velocity;
                    draw = _position;
                    var jerk = Normalize(new Vector3((float)(Rand() - 0.5), (float)(Rand() - 0.5), (float)(Rand() - 0.5)));
                    jerk.Y = (float)(jerk.Y * 0.1);
                    var strength = (Rand() * 5.0) + 15.0;
                    var k = ((length * 0.050000001) + 1.0) * 0.5;
                    _velocity += new Vector3((float)(jerk.X * strength * k), (float)(k * (strength * jerk.Y)), (float)(k * (strength * jerk.Z)));
                    var speed = _velocity.Length();
                    var n = _velocity * (1 / speed);
                    if (_impulsePending)
                    {
                        _velocity += _impulse;
                        _impulse = Vector3.Zero;
                        _impulsePending = false;
                    }
                    else
                    {
                        if (!alive && n.Z > -0.5f)
                        {
                            _velocity.Z -= 0.5f;
                        }
                        else if (_heightCountdown != 0)
                        {
                            _heightCountdown--;
                        }
                        else
                        {
                            _heightCountdown = 4;
                            _velocity.Z += Trace(world, obj, draw, down, 140, out var ground) && ground.Distance < 70 ? 15 : -15;
                        }

                        if (n.Z > 0.5f || n.Z < -0.5f)
                        {
                            _velocity.Z *= 0.80000001f;
                        }
                        else if (speed < 15)
                        {
                            _velocity += n * 10;
                        }
                    }

                    length = _velocity.Length();
                    direction = _velocity * (1 / length);
                    length = Math.Min(length, 20);
                    _velocity = direction * length;
                    var i = 0;
                    for (; i < 3; i++)
                    {
                        if (!Trace(world, obj, draw, direction, 64, out var hit))
                        {
                            break;
                        }

                        if (!alive && hit.Normal.Z >= 0)
                        {
                            if (hit.Distance < 25)
                            {
                                _landing = hit.Position;
                                _landingDirection = direction;
                                _landingNormal = hit.Normal;
                                SetState(Landing);
                            }

                            break;
                        }

                        var scale = length * 0.050000001;
                        if (hit.Distance < length)
                        {
                            // Deflect: aim 15 · speed/20 off the surface.
                            _velocity = new Vector3(
                                (float)(hit.Position.X + (hit.Normal.X * 15 * scale)),
                                (float)(hit.Position.Y + (hit.Normal.Y * 15 * scale)),
                                (float)(hit.Position.Z + (hit.Normal.Z * 15 * scale))) - _position;
                            length = _velocity.Length();
                            direction = _velocity * (1 / length);
                            continue;
                        }

                        _impulsePending = true;
                        var fall = 1.0 - (hit.Distance * 0.015625);
                        _impulse = new Vector3((float)(hit.Normal.X * 10 * scale * fall), (float)(hit.Normal.Y * 10 * scale * fall), (float)(hit.Normal.Z * 10 * scale * fall));
                        break;
                    }

                    if (i >= 3)
                    {
                        _velocity = -old;
                    }

                    break;
                case Landing:
                    _wingRate = 3;
                    blend = (float)u;
                    if (!alive)
                    {
                        _state = Sitting;
                        _stateTime = 0;
                        _substep = 0;
                        _heightCountdown = 0;
                        _duration = (float)((Rand() * 10.0) + 5.0);
                    }

                    break;
                case TakingOff:
                    _wingRate = 3;
                    blend = (float)(1.0 - (float)u);
                    if (!alive)
                    {
                        SetState(Flying);
                    }

                    break;
                case Sitting:
                    blend = 1;
                    _wingRate = 0.2f;
                    if (!Scare(world, obj) && !alive)
                    {
                        SetState(TakingOff);
                    }

                    break;
            }

            // The wings, the bob of flight, the noise of the place and the heading.
            _wingPhase = (float)((dt * (double)_wingRate) + _wingPhase);
            if (_state == Flying)
            {
                draw.Z = (float)(((1.0 - Wing(0)) * 3.0) + draw.Z);
            }

            var a = new Vector3(-direction.Y, direction.X, 0);
            var b = Vector3.Cross(a, direction);
            var n1 = Noise((float)(_clock + 0.5)) - 0.5;
            var n2 = Noise(_clock) - 0.5;
            draw += new Vector3(
                (float)((((b.X + b.X) * n2) + ((a.X + a.X) * n1)) * 3.0),
                (float)((((b.Y + b.Y) * n2) + ((a.Y + a.Y) * n1)) * 3.0),
                (float)((((b.Z + b.Z) * n2) + ((a.Z + a.Z) * n1)) * 3.0));
            var t1 = (float)(_clock + 0.5);
            var d1 = Noise((float)(t1 + 0.0099999998)) - (double)Noise((float)(t1 - 0.0099999998));
            var d2 = Noise((float)(_clock + 0.0099999998)) - (double)Noise((float)(_clock - 0.0099999998));
            var forward = Normalize(direction + new Vector3(
                (float)(((b.X * d2) + (a.X * d1)) * 4.0),
                (float)(((b.Y * d2) + (a.Y * d1)) * 4.0),
                (float)(((b.Z * d2) + (a.Z * d1)) * 4.0)));
            _heading = Normalize(new Vector3(
                (_heading.X * 0.69999999f) + (forward.X * 0.30000001f),
                (_heading.Y * 0.69999999f) + (forward.Y * 0.30000001f),
                (_heading.Z * 0.69999999f) + (forward.Z * 0.30000001f)));
            var front = _heading;
            Blend(blend, ref draw, ref front, ref down);
            if (_state == Flying)
            {
                front.Z = Math.Clamp(front.Z, -0.30000001f, 0.30000001f);
                var s = Math.Sqrt((1.0 - (front.Z * (double)front.Z)) / ((front.Y * (double)front.Y) + (front.X * (double)front.X)));
                front.X = (float)(front.X * s);
                front.Y = (float)(s * front.Y);
            }

            Matrix = Place(draw, front, down);
        }

        // 1005F490.
        private void SetState(int state)
        {
            _state = state;
            _stateTime = 0;
            _substep = 0;
            _heightCountdown = 0;
            switch (state)
            {
                case Flying:
                    _duration = (float)((Rand() * 25.0) + 5.0);
                    break;
                case Landing:
                    _duration = (float)((Rand() + 1.0) * 0.5);
                    break;
                case TakingOff:
                    _duration = (float)((Rand() + 1.0) * 0.5);
                    _position = _landing + (_landingNormal * 4);
                    if (_landingNormal.Z < 0.5f)
                    {
                        _velocity = new Vector3((float)(Rand() - 0.5), (float)(Rand() - 0.5), (float)(Rand() - 0.5));
                        _velocity -= Vector3.Dot(_velocity, _landingNormal) * _landingNormal;
                        _velocity = Normalize(_velocity) + _landingNormal;
                    }

                    _velocity = Normalize(_velocity) * 0.5f;
                    break;
                case Sitting:
                    _duration = (float)((Rand() * 10.0) + 5.0);
                    break;
            }
        }

        // 1005F930: characters within 96 scare it off, away from them.
        private bool Scare(ClientWorld world, ClientObject obj)
        {
            var physics = world.Physics;
            var selection = physics.PushEmptySelection();
            try
            {
                var at = Matrix.Translation;
                physics.SelectBox(selection, new Box3(at - new Vector3(96), at + new Vector3(96)), CollisionFlags.Character);
                var away = Vector3.Zero;
                var count = 0;
                foreach (var index in physics.GetSelection(selection))
                {
                    if (index == obj.Index || world[index] is not { } character)
                    {
                        continue;
                    }

                    away += _landing - character.WorldMatrix.Translation;
                    count++;
                }

                if (count == 0)
                {
                    return false;
                }

                _velocity = Normalize(away) * 20;
                SetState(TakingOff);
                return true;
            }
            finally
            {
                physics.PopSelection();
            }
        }

        // 1005F780: a ray against the world, models and characters (mode 2), excluding the butterfly.
        private static bool Trace(ClientWorld world, ClientObject obj, Vector3 from, Vector3 direction, float length, out Hit hit)
        {
            hit = default;
            var offset = direction * length;
            var to = from + offset;
            var info = CollisionInfo.Create();
            info.TraceMode = 2;
            const CollisionFlags hits = CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject | CollisionFlags.Character;
            if (!world.Physics.IntersectLine(from, to, CollisionFlags.Projectile, hits, (MediumFlags)0x0B, obj.Index, true, ref info) || !info.IsHit)
            {
                return false;
            }

            var normal = info.Plane.Normal;
            hit = new Hit(from + (offset * info.Time) + normal, normal, info.Time * length);
            return true;
        }

        // 1005FCD0: towards the landing point and its surface by b.
        private void Blend(float b, ref Vector3 position, ref Vector3 front, ref Vector3 down)
        {
            if (b == 0)
            {
                return;
            }

            var w = 1 - b;
            if (_landingNormal.Z <= 0.5f)
            {
                // A wall: face along the landing, belly to the wall.
                if (b == 1)
                {
                    position = _landing;
                    front = -down;
                    down = -_landingNormal;
                }
                else
                {
                    position = (w * position) + (b * _landing);
                    front = Normalize((w * _landingDirection) - (b * down));
                    down = Normalize((w * down) - (b * _landingNormal));
                }

                return;
            }

            if (b == 1)
            {
                position = _landing;
                down = -_landingNormal;
            }
            else
            {
                position = (w * position) + (b * _landing);
                down = Normalize((w * down) - (b * _landingNormal));
            }

            var side = Vector3.Cross(down, _landingDirection);
            front = Normalize(Vector3.Cross(side, down));
        }

        // 1005FB80: rows front, side = front × down, up = front × side, the place.
        private static Matrix4x4 Place(Vector3 position, Vector3 front, Vector3 down)
        {
            var side = Vector3.Cross(front, down);
            var up = Vector3.Cross(front, side);
            front = Normalize(front);
            side = Normalize(side);
            up = Normalize(up);
            return new Matrix4x4(
                front.X, front.Y, front.Z, 0,
                side.X, side.Y, side.Z, 0,
                up.X, up.Y, up.Z, 0,
                position.X, position.Y, position.Z, 1);
        }

        private static float Noise(float x) => NoiseTables.ButterflyNoise(x, 0.30000001f);

        private static int Cell(float x) => (int)Math.Round(BitConverter.SingleToInt32Bits(x) < 0 ? x + 0.5 : x - 0.5, MidpointRounding.ToEven);

        private static Vector3 Normalize(Vector3 v)
        {
            var length = v.Length();
            return length == 0 ? Vector3.Zero : v / length;
        }
    }
}
