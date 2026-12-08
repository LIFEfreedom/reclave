using System.Numerics;
using Reclave.Engine.Server;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private ObjectReference _scriptSender = ObjectReference.None, _scriptActivator = ObjectReference.None;
    private ObjectReference ObjectTarget(string? name, Func<ServerObject, bool>? eligible = null, bool allowSpecialNames = true)
    {
        eligible ??= static o => o is not CharacterObject c || AiWorld.Valid(c);
        IEnumerable<int> candidates;
        if (!allowSpecialNames)
        {
            // GW:100AF000 (SetBehaviour, ключи): только простое имя; пустое и $-имена цели не дают (#144).
            if (string.IsNullOrEmpty(name) || name.StartsWith('$')) { return ObjectReference.None; }
            candidates = World.FindAll(name).Select(o => o.Index);
        }
        else
        {
            // ReviewV3 #178: литеральный режим никогда не входит в switch спец-имён.
            candidates = name switch
            {
                null or "" or "$activator" => [World.Resolve(_scriptActivator)],
                "$this" => [World.Resolve(_scriptSender)],
                "$game" => [ServerWorld.GameObjectIndex],
                "$player" or "$allplayers" => AiWorld.Of(World).Players.Select(c => c.Index),
                _ => World.FindAll(name).Select(o => o.Index),
            };
        }
        var objects = candidates.Select(i => World[i]).Where(o => o is not null && !o.IsDestroyed && eligible(o)).OfType<ServerObject>().ToArray();
        if (name is "$player" or "$allplayers")
        { return objects.OrderBy(o => Vector3.DistanceSquared(Position, World.WorldMatrix(o.Index).Translation)).ThenBy(o => o.Index)
            .Select(o => World.Reference(o.Index)).FirstOrDefault(ObjectReference.None); }
        if (objects.Length == 1) { return World.Reference(objects[0].Index); }
        objects = objects.Where(o => o != Owner).ToArray();
        return objects.Length == 0 ? ObjectReference.None : World.Reference(objects[Math.Min(objects.Length - 1, (int)(World.RandomFraction("AiCore.ObjectTarget.1", Owner.Index) * objects.Length))].Index);
    }
    private CharacterObject[] RelationTargets(string? name)
    {
        if (name == "$allplayers") { return AiWorld.Of(World).Players.ToArray(); }
        var r = ObjectTarget(name, static o => o is CharacterObject c && AiWorld.Valid(c));
        return Resolve(r) is { } c ? [c] : [];
    }
}
