using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Models;
using Reclave.Formats.Surfaces;

namespace Reclave.Game.Client;

/// <summary>Коррекция всего факела и его креплений по стенам и полу, общая для refresh и render.</summary>
public static class TorchPlacement
{
    public static Matrix4x4 Constrain(PhysicsWorld physics, XmdModel model, Matrix4x4 matrix, Vector3 origin)
    {
        var min = model.Levels[0].BoundsMin;
        var max = model.Levels[0].BoundsMax;
        if (model.Skeleton is { } skeleton)
        {
            foreach (var point in skeleton.AttachPoints)
            { min = Vector3.Min(min, point); max = Vector3.Max(max, point); }
        }
        // Запас учитывает толщину корпуса и пламя у точки крепления.
        min -= new Vector3(2);
        max += new Vector3(2);
        // ponytail: четыре прохода по углам; для тесных ниш потребуется поворот кисти вместо сдвига.
        for (var pass = 0; pass < 4; pass++)
        {
            var corrected = false;
            for (var corner = 0; corner < 8; corner++)
            {
                var local = new Vector3((corner & 1) == 0 ? min.X : max.X,
                    (corner & 2) == 0 ? min.Y : max.Y, (corner & 4) == 0 ? min.Z : max.Z);
                var point = Vector3.Transform(local, matrix);
                var hit = CollisionInfo.Create();
                if (!physics.IntersectLine(origin, point, CollisionFlags.None, CollisionFlags.World | CollisionFlags.PhysModel,
                    MediumFlags.Solid | MediumFlags.PhysSolid, -1, true, ref hit) || !hit.IsHit) { continue; }
                var depth = 0.1f - Plane.DotCoordinate(hit.Plane, point);
                if (depth <= 0) { continue; }
                matrix.Translation += hit.Plane.Normal * depth;
                corrected = true;
            }
            if (!corrected) { break; }
        }
        return matrix;
    }
}
