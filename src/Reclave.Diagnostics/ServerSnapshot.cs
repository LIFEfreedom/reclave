using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;

namespace Reclave.Diagnostics;

/// <summary>Снимок сервера без клиентов: ядро, классы, ИИ, RPG, эффекты и очереди сообщений.</summary>
internal static class ServerSnapshot
{
    public static byte[] Capture(ServerWorld world)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(world.WorldName); writer.Write(world.Tick); writer.Write(world.WorldNumber); writer.Write(world.Count);
        writer.Write(world.RandomCalls);
        writer.Write(world.PostedMessages.Count);
        foreach (var (target, message) in world.PostedMessages)
        {
            writer.Write(target); writer.Write(message.Code); writer.Write(message.Param0); writer.Write(message.Param1); writer.Write(message.Sender);
            Point(message.Vector0); Point(message.Vector1);
            switch (message.Data)
            {
                case null: writer.Write((byte)0); break;
                case CutsceneRequest request:
                    writer.Write((byte)1); writer.Write(request.Target); writer.Write(request.Seconds); writer.Write(request.FadeSeconds);
                    writer.Write(request.Client); writer.Write(request.StartObject); break;
                default: throw new NotSupportedException($"Снимок отложенного сообщения: {message.Data.GetType().FullName}");
            }
        }
        foreach (var obj in world.Objects)
        {
            writer.Write(obj.Index); writer.Write(obj.Generation);
            writer.Write(obj.ClassName); writer.Write(obj.Guid); Reference(obj.OwnerReference);
            writer.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref obj.Core, 1)));
            obj.WriteSimulationState(writer);
            if (obj is Reclave.Game.Server.GameObject game)
            { writer.Write(game.LevelResult ?? int.MinValue); writer.Write(game.LevelResultTick); game.WritePossessionDiagnostics(writer); }
            if (obj is CharacterObject c)
            {
                var motion = c.Motion;
                writer.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref motion, 1)));
                writer.Write(c.Brain.PathState); c.Brain.WriteDiagnostics(writer);
                c.Rpg.WriteSimulationState(writer);
            }
            if (obj is ItemObject { Item: { } item }) { item.WriteSimulationState(writer); }
        }
        var ai = AiWorld.Of(world); ai.WriteDiagnostics(writer);
        if (world.Navigation is { } navigation)
        {
            writer.Write(navigation.GridExpansions);
            for (var place = 1; place <= 2; place++)
            {
                writer.Write(navigation.GridUser(place)); var nodes = navigation.GridNodes(place); writer.Write(nodes.Count);
                foreach (var node in nodes) { writer.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in node, 1))); }
            }
            if (navigation.Graph is { } graph)
            {
                foreach (var state in graph.EdgeStates) { writer.Write(state); }
                for (var place = 0; place < 2; place++)
                {
                    writer.Write(graph.User(place)); writer.Write(graph.State(place)); writer.Write(graph.ResultIndex(place));
                    var nodes = graph.Nodes(place); writer.Write(nodes.Count);
                    foreach (var node in nodes) { writer.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in node, 1))); }
                }
            }
        }
        foreach (var queue in new[] { ai.Pursuits, ai.AllyMelee, ai.EnemyMelee })
        {
            foreach (var holder in queue.Holders)
            { Reference(holder.Owner); writer.Write(holder.Priority); writer.Write(holder.Acquired); writer.Write(holder.Confirmed); }
        }
        // Удалённый наблюдатель оставляет пустой слот: это ёмкость таблицы, а не состояние игрока.
        writer.Write(world.Players.Count(player => player is not null));
        foreach (var player in world.Players)
        {
            if (player is null) { continue; }
            writer.Write(player.Slot); writer.Write(player.Client); writer.Write(player.Object);
            writer.Write(player.LastControl); writer.Write(player.LastReceived); writer.Write(player.Credit);
            writer.Write(player.Queue.Count); writer.Write(player.Queue.Remainder);
            for (var i = 0; i < player.Queue.Count; i++)
            {
                var record = player.Queue[i];
                writer.Write((byte)record.Type); writer.Write(record.Number); writer.Write(record.Time); writer.Write(record.Size);
                for (var offset = 0; offset < record.Size; offset++) { writer.Write(record[offset]); }
            }
        }
        writer.Write(world.NetMessages.Count);
        foreach (var message in world.NetMessages)
        { writer.Write(message.Index); writer.Write(message.Generation); writer.Write(message.Data.Length); writer.Write(message.Data); }
        writer.Write(world.ClassMessages.Count);
        foreach (var message in world.ClassMessages)
        {
            writer.Write(message.ClassNumber); writer.Write(message.Point.X); writer.Write(message.Point.Y); writer.Write(message.Point.Z);
            writer.Write(message.Data.Length); writer.Write(message.Data);
        }
        writer.Write(world.Sounds.Count);
        foreach (var sound in world.Sounds)
        { var record = sound.ToRecord(); writer.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref record, 1))); }
        writer.Flush(); return stream.ToArray();
        void Reference(ObjectReference reference) { writer.Write(reference.Index); writer.Write(reference.Generation); }
        void Point(Vector3 point) { writer.Write(point.X); writer.Write(point.Y); writer.Write(point.Z); }
    }
}
