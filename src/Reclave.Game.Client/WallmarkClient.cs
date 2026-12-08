using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;

namespace Reclave.Game.Client;

/// <summary>
/// Клиент <c>wallmark</c> уровня (GameClasses.dll 10062790 → 10062730): локально потребляет
/// бит Project и один раз проецирует поверхность anim0 квадратом размера anim1.
/// Глубина равна ширине; направление вдоль −X объекта: Z = −X, Y = normalize(Z × Y), X = Y × Z.
/// Сервер бит не снимает, поэтому последующие импульсы не дают новую проекцию.
/// SPAWNONCE завершает копию после проекции; сама отметина принадлежит миру и остаётся.
/// </summary>
public sealed class WallmarkClient : ClientClass
{
    public override void OnUpdated(ClientObject obj, ClientWorld world)
    {
        if (((ushort)obj.Core.Anim1 & WallmarkWords.Project) == 0)
        {
            obj.ClassData = null;
            world.ReleaseOnce(obj); // ReviewV9 C9-1: the cleared bit re-arms the mark for its next setting
        }
    }

    /// <summary>#30: the mark goes on the world once, whichever leaf it is seen from later.</summary>
    public override bool RefreshesOutOfView => true;

    public override void OnRefresh(ClientObject obj, ClientWorld world)
    {
        var word = (ushort)obj.Core.Anim1;
        if ((word & WallmarkWords.Project) == 0 || obj.ClassData is true)
        {
            return;
        }

        // Сетевое ядро остаётся зеркалом сервера; потребление бита — состояние клиента.
        obj.ClassData = true;
        // ReviewV9 C9-1: the copy that comes back into the area of interest after its predecessor
        // projected is the same mark; projecting again stacked the decal and filled the ring.
        if (!world.TakeOnce(obj))
        {
            return;
        }
        var resource = obj.Core.Anim0;
        if (resource <= 0 || resource >= world.Resources.Count)
        {
            return;
        }

        var m = obj.WorldMatrix;
        var z = Normalize(-new Vector3(m.M11, m.M12, m.M13));
        var y = Normalize(Vector3.Cross(z, new Vector3(m.M21, m.M22, m.M23)));
        var x = Vector3.Cross(y, z);
        var matrix = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, m.M41, m.M42, m.M43, 1);
        var size = (float)(word & WallmarkWords.SizeMask);
        var time = (float)((world.ServerTick * (double)TickTime.Seconds) + (world.Fraction * TickTime.Seconds));
        world.AddWallmark(new WallmarkRequest(ResourceNames.Rest(world.Resources.NameOf(resource)), matrix, size, size, 0, time));
        if ((word & WallmarkWords.SpawnOnce) != 0) { world.DestroyReplica(obj); }
    }

    private static Vector3 Normalize(Vector3 v)
    {
        var length = v.Length();
        return length == 0 ? Vector3.Zero : v / length;
    }
}
