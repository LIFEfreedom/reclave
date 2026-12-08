using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Worlds;

namespace Reclave.Game.Server;

/// <summary>The server's world as the attach family's matrix functions see it.</summary>
public static class AttachWorlds
{
    /// <summary>The world's view for <see cref="AttachMotion"/>, one per world.</summary>
    public static IAttachWorld AttachWorld(this ServerWorld world) => world.Service(static w => new ServerAttachWorld(w));

    private sealed class ServerAttachWorld(ServerWorld world) : IAttachWorld
    {
        public bool TryGetObject(int index, out AttachView view)
        {
            switch (world[index])
            {
                case AttachObject attach:
                    view = attach.View;
                    return true;
                case { } obj:
                    view = new AttachView(index, AttachKind.None, obj.Core, default, world.WorldMatrix(index));
                    return true;
                default:
                    view = default;
                    return false;
            }
        }

        public AttachCache? Cache(int index) => (world[index] as AttachObject)?.Cache;

        // ReviewV4 #242 (#151): a moved path object resolves its element on every tick, so
        // the answer is kept (as on the client) - for the current world's resources only:
        // this service outlives ChangeWorld (ReviewV7 D7-2).
        private readonly PathElementCache _paths = new();

        public PathElement? Path(int resource, int element) =>
            _paths.Find(world.Files, world.Resources, resource, element);

        // 0x208 to the owner; only a siege engine answers it (not yet).
        public float OwnerTime(int owner, int index, float now)
        {
            var query = new PathQuery { Time = now };
            return world.Send(owner, new ObjectMessage(GameMessages.OwnerTime, 0, 0, index, Data: query)) != 0 ? query.Time : 0;
        }
    }
}
