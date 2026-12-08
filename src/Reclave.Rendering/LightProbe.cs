using Reclave.Formats.Worlds;
using Microsoft.Xna.Framework;

namespace Reclave.Rendering;

/// <summary>Запечённое освещение моделей из LIGHTOCTTREE основного BSP мира.</summary>
public sealed class LightProbe(BspModel? model)
{
    public BspLightSample SampleLight(Vector3 point) => model?.ShadowLight?.Sample(new System.Numerics.Vector3(point.X, point.Y, point.Z))
        ?? new BspLightSample(new System.Numerics.Vector3(0.5f), System.Numerics.Vector3.Zero, 255f / 512);

    /// <summary>Цвет в точке, включая исходный обход вне дерева; без дерева — нейтральный свет.</summary>
    public Vector3 Sample(Vector3 point)
    {
        var light = SampleLight(point);
        // Light_Point без нормалей (GC1016C2B0): длина направления + ambient.
        var color = light.Color * ((light.Direction.Length() + light.Intensity) * 512f / 255);
        return new Vector3(color.X, color.Y, color.Z);
    }

    public static System.Numerics.Vector3 Diffuse(in BspLightSample light, System.Numerics.Vector3 normal) =>
        light.Color * (Math.Max(0, System.Numerics.Vector3.Dot(normal, light.Direction) + light.Intensity) * (512f / 255));
}
