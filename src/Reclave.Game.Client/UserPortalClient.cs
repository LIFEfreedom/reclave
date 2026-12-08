using System.Numerics;
using Reclave.Engine.Client;

namespace Reclave.Game.Client;

/// <summary>GC1002A140: состояние портала для камеры текущего вида, до обхода BSP.</summary>
public sealed class UserPortalClient : ClientClass
{
    public override void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
        if (obj.Core.Anim0 <= 0) return;
        var open = obj.Core.Anim2 != 0;
        var distance = obj.Core.Anim1;
        if (open && distance != short.MaxValue && Vector3.DistanceSquared(world.Eye, obj.WorldMatrix.Translation) > (float)distance * distance)
            open = false;
        sink.SetUserPortal(obj.Core.Anim0, open);
    }
}
