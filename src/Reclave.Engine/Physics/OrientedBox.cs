using System.Numerics;

namespace Reclave.Engine.Physics;

/// <summary>An axis-aligned box.</summary>
public readonly record struct Box3(Vector3 Min, Vector3 Max)
{
    public Vector3 Center => (Min + Max) * 0.5f;

    public static Box3 Union(in Box3 a, in Box3 b) => new(Vector3.Min(a.Min, b.Min), Vector3.Max(a.Max, b.Max));

    public Box3 Grow(float amount) => new(Min - new Vector3(amount), Max + new Vector3(amount));

    /// <summary>Overlap with the edges counted in.</summary>
    public bool Overlaps(in Box3 other) =>
        Max.X >= other.Min.X && Min.X <= other.Max.X &&
        Max.Y >= other.Min.Y && Min.Y <= other.Max.Y &&
        Max.Z >= other.Min.Z && Min.Z <= other.Max.Z;
}

/// <summary>
/// A box turned in space (the engine's 60-byte OBB, MXR.dll 100EEC10 / 100EDC90): a centre, three
/// unit axes and the half sizes along them.
/// </summary>
public readonly record struct OrientedBox(Vector3 Center, Vector3 AxisX, Vector3 AxisY, Vector3 AxisZ, Vector3 Extents)
{
    public Vector3 Axis(int i) => i switch
    {
        0 => AxisX,
        1 => AxisY,
        _ => AxisZ,
    };

    public float Extent(int i) => i switch
    {
        0 => Extents.X,
        1 => Extents.Y,
        _ => Extents.Z,
    };

    /// <summary>A box of half sizes <paramref name="extents"/> around <paramref name="offset"/>, placed by <paramref name="matrix"/>.</summary>
    public static OrientedBox FromMatrix(in Matrix4x4 matrix, Vector3 offset, Vector3 extents) => new(
        Vector3.Transform(offset, matrix),
        Vector3.Normalize(new Vector3(matrix.M11, matrix.M12, matrix.M13)),
        Vector3.Normalize(new Vector3(matrix.M21, matrix.M22, matrix.M23)),
        Vector3.Normalize(new Vector3(matrix.M31, matrix.M32, matrix.M33)),
        extents);

    /// <summary>
    /// A box of half sizes <paramref name="extents"/> at a matrix's translation with its rows as axes,
    /// not normalized (GameWorld.dll 100A63B0): the built-in box and the boxes the world tests.
    /// </summary>
    public static OrientedBox FromRows(in Matrix4x4 matrix, Vector3 extents) => new(
        matrix.Translation,
        new Vector3(matrix.M11, matrix.M12, matrix.M13),
        new Vector3(matrix.M21, matrix.M22, matrix.M23),
        new Vector3(matrix.M31, matrix.M32, matrix.M33),
        extents);

    /// <summary>The box moved by a matrix: axes turned, centre transformed (100EEC10).</summary>
    public OrientedBox Transform(in Matrix4x4 matrix) => new(
        Vector3.Transform(Center, matrix),
        Vector3.TransformNormal(AxisX, matrix),
        Vector3.TransformNormal(AxisY, matrix),
        Vector3.TransformNormal(AxisZ, matrix),
        Extents);

    /// <summary>The axis-aligned box around it (100EDC90).</summary>
    public Box3 Bounds()
    {
        var reach = new Vector3(
            MathF.Abs(AxisZ.X * Extents.Z) + MathF.Abs(AxisY.X * Extents.Y) + MathF.Abs(AxisX.X * Extents.X),
            MathF.Abs(AxisZ.Y * Extents.Z) + MathF.Abs(AxisY.Y * Extents.Y) + MathF.Abs(AxisX.Y * Extents.X),
            MathF.Abs(AxisZ.Z * Extents.Z) + MathF.Abs(AxisY.Z * Extents.Y) + MathF.Abs(AxisX.Z * Extents.X));
        return new Box3(Center - reach, Center + reach);
    }

    /// <summary>
    /// The signed distance of the box's deepest corner to a plane (100EDE60, 100EDF20):
    /// n·c + d − Σ half size · |axis · n|; below 0 — the box is that deep behind it.
    /// </summary>
    public double DeepestDistance(Vector3 normal, double d) =>
        (double)Vector3.Dot(Center, normal) + d
        - (Math.Abs(Vector3.Dot(AxisX, normal)) * Extents.X)
        - (Math.Abs(Vector3.Dot(AxisY, normal)) * Extents.Y)
        - (Math.Abs(Vector3.Dot(AxisZ, normal)) * Extents.Z);
}
