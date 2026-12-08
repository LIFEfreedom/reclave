using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;

namespace Reclave.Engine.Client;

/// <summary>GC:100F3240: четыре траектории SurfaceDebris с шагом 0,05 с на 80 тиков жизни.</summary>
public sealed class DebrisTrails
{
    // x87: trunc(4 / 0.05f) = 79; конец пути удерживается до удаления объекта.
    public const int Samples = 79;
    private readonly Vector3[] _positions = new Vector3[4 * Samples];
    private readonly Vector3[] _angles = new Vector3[4 * Samples];

    public DebrisTrails(PhysicsWorld physics, in Matrix4x4 matrix, int seed)
    {
        var inverse = PhysicsWorld.RigidInverse(matrix);
        var gravity = -Vector3.TransformNormal(Vector3.UnitZ, inverse);
        for (var piece = 0; piece < 4; piece++)
        {
            // Р15: повторные индексы оригинального генератора сохранены.
            var spread = (MFloatRandom.GetRand(seed) * 2.0 - 1) * 8;
            var velocity = new Vector3((float)(spread + 8), (float)spread, (float)spread);
            seed += 3;
            velocity *= (float)(MFloatRandom.GetRand(seed++) * 0.2 + (double)0.8f);
            var angular = new Vector3((float)(MFloatRandom.GetRand(seed) * 0.1));
            seed += 3;
            var position = Vector3.Zero; var angles = Vector3.Zero; var bounces = 0;
            for (var sample = 0; sample < Samples; sample++)
            {
                _positions[piece * Samples + sample] = position;
                _angles[piece * Samples + sample] = angles;
                if (bounces >= 10) continue;
                angles += angular;
                var next = position + velocity;
                var info = default(CollisionInfo);
                var from = Vector3.Transform(position, matrix); var to = Vector3.Transform(next, matrix);
                var hit = physics.IntersectLine(from, to, CollisionFlags.None, CollisionFlags.PhysModel, (MediumFlags)3, 0, true, ref info);
                var displacement = to - from;
                // Р15: при старте в полосе BSP ±0,01 грань может быть пропущена.
                // Повторить отрезок с началом на единицу позади; конец не продлевать.
                if (!hit && displacement.LengthSquared() > 0)
                { hit = physics.IntersectLine(from - Vector3.Normalize(displacement), to, CollisionFlags.None, CollisionFlags.PhysModel, (MediumFlags)3, 0, true, ref info); }
                if (hit)
                {
                    bounces++;
                    if (info.IsHit)
                    {
                        var normal = Vector3.TransformNormal(info.Plane.Normal, inverse);
                        var square = normal.LengthSquared();
                        if (square > 0) velocity = (velocity - normal * (2 * Vector3.Dot(velocity, normal) / square)) * 0.4f;
                        next = Vector3.Transform(info.Point + info.Plane.Normal * 0.1f, inverse);
                        angular = new Vector3((float)(MFloatRandom.GetRand(seed) * 0.1)); seed += 3;
                    }
                }
                position = next;
                velocity += gravity;
            }
        }
    }

    /// <summary>100F2D40: линейная интерполяция позиций и углов, последний отсчёт удерживается.</summary>
    public void Sample(int piece, float time, out Vector3 position, out Vector3 angles)
    {
        var phase = (float)(time * 20.0);
        var sample = Math.Clamp((int)Math.Round(phase < 0 ? phase + 0.5 : phase - 0.5, MidpointRounding.ToEven), 0, Samples - 1);
        var next = Math.Min(sample + 1, Samples - 1);
        var fraction = sample == next ? 0 : phase - sample;
        position = Vector3.Lerp(_positions[piece * Samples + sample], _positions[piece * Samples + next], fraction);
        angles = Vector3.Lerp(_angles[piece * Samples + sample], _angles[piece * Samples + next], fraction);
    }
}
