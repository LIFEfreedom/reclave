using Microsoft.Xna.Framework;
using Reclave.Formats.Models;
using Num = System.Numerics;

namespace Reclave.Rendering;

/// <summary>CRC_Util2D10023870/100243F0: FOV20, подгонка по XY/Z и центрирование модели.</summary>
internal readonly record struct GuiModelView(Matrix World, Matrix View, Matrix Projection, Vector3 Eye)
{
    public static GuiModelView Create(Num.Vector3 min, Num.Vector3 max, int width, int height,
        float time, string itemType = "", bool animated = false)
    {
        var aspect = (double)width / height;
        // MS1002F6D0: FOVAspect=4/3, scale=2*cot(FOV/2), ограничение широкой области.
        var cosine = Math.Cos(20 * 0.5 * 0.0055555557f * Math.PI);
        var scale = 2 / Math.Sqrt(1 / cosine * (1 / cosine) - 1);
        if (aspect >= 1.3333334f) { scale = scale * 1.3333334f / aspect; }
        var focal = (float)scale;
        var size = max - min;
        var horizontal = (float)(focal * Math.Sqrt((double)size.X * size.X + (double)size.Y * size.Y) * 0.33);
        var vertical = (float)(focal * (double)size.Z * 0.33);
        if (width <= height)
        {
            if ((double)horizontal / width < (double)vertical / height)
            { horizontal = (float)((double)vertical / height * width); }
        }
        else if ((double)horizontal / width > (double)vertical / height)
        { vertical = (float)((double)horizontal / width * height); }
        var eye = new Vector3(Math.Max(horizontal, vertical), 0, 0);
        var world = Matrix.Identity;
        if (!animated)
        {
            if (itemType.StartsWith("MELEE", StringComparison.OrdinalIgnoreCase))
            { world = Rotate(Rotate(world, -0.05f, 1), -0.01f, 0); }
            else if (itemType.StartsWith("RANGED", StringComparison.OrdinalIgnoreCase))
            { world = Rotate(world, 0.05f, 1); }
            world = Rotate(world, (float)(-time * 0.1), 2);
        }
        var center = (min + max) * 0.5f;
        world = Matrix.CreateTranslation(-center.X, -center.Y, -center.Z) * world;
        var yScale = (float)(focal * aspect * 0.5);
        // Та же правая проекция near=4/far=2048, без округления scale через atan/tan.
        var projection = new Matrix(focal*0.5f,0,0,0, 0,yScale,0,0,
            0,0,2048f/(4-2048),-1, 0,0,4f*2048/(4-2048),0);
        return new GuiModelView(world, Matrix.CreateLookAt(eye, Vector3.Zero, Vector3.UnitZ), projection, eye);
    }

    /// <summary>MXR10042CC0: границы в системе корня через матрицу первого дочернего узла.</summary>
    public static (Num.Vector3 Min, Num.Vector3 Max) PoseBounds(XmdMesh mesh, ReadOnlySpan<Num.Matrix4x4> nodes)
    {
        if (nodes.Length < 2 || !Num.Matrix4x4.Invert(nodes[0], out var root)) { return (mesh.BoundsMin, mesh.BoundsMax); }
        var relative = nodes[1] * root;
        var center = Num.Vector3.Transform((mesh.BoundsMin + mesh.BoundsMax) * 0.5f, relative);
        var half = (mesh.BoundsMax - mesh.BoundsMin) * 0.5f;
        var extents = new Num.Vector3(
            MathF.Abs(half.X * relative.M11) + MathF.Abs(half.Y * relative.M21) + MathF.Abs(half.Z * relative.M31),
            MathF.Abs(half.X * relative.M12) + MathF.Abs(half.Y * relative.M22) + MathF.Abs(half.Z * relative.M32),
            MathF.Abs(half.X * relative.M13) + MathF.Abs(half.Y * relative.M23) + MathF.Abs(half.Z * relative.M33));
        return (center - extents, center + extents);
    }

    // GW10025100/190/220 перемножают строки слева; функции EngineAngles вращают столбцы.
    private static Matrix Rotate(Matrix matrix, float turns, int axis)
    {
        var (a, b) = axis switch
        {
            0 => (new Vector3(matrix.M21,matrix.M22,matrix.M23), new Vector3(matrix.M31,matrix.M32,matrix.M33)),
            1 => (new Vector3(matrix.M11,matrix.M12,matrix.M13), new Vector3(matrix.M31,matrix.M32,matrix.M33)),
            _ => (new Vector3(matrix.M11,matrix.M12,matrix.M13), new Vector3(matrix.M21,matrix.M22,matrix.M23))
        };
        var angle = (double)turns * 6.2831855f;
        var c = Math.Cos(angle); var s = (float)Math.Sin(angle);
        if (axis == 1) { s = -s; }
        // x87 хранит sin как float, а cos и суммы — с двойной точностью до записи строки.
        var first = new Vector3((float)(c*a.X + (double)s*b.X), (float)(c*a.Y + (double)s*b.Y), (float)(c*a.Z + (double)s*b.Z));
        var second = new Vector3((float)(c*b.X - (double)s*a.X), (float)(c*b.Y - (double)s*a.Y), (float)(c*b.Z - (double)s*a.Z));
        if (axis == 0)
        { matrix.M21=first.X; matrix.M22=first.Y; matrix.M23=first.Z; matrix.M31=second.X; matrix.M32=second.Y; matrix.M33=second.Z; }
        else if (axis == 1)
        { matrix.M11=first.X; matrix.M12=first.Y; matrix.M13=first.Z; matrix.M31=second.X; matrix.M32=second.Y; matrix.M33=second.Z; }
        else
        { matrix.M11=first.X; matrix.M12=first.Y; matrix.M13=first.Z; matrix.M21=second.X; matrix.M22=second.Y; matrix.M23=second.Z; }
        return matrix;
    }
}
