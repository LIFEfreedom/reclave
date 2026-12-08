using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>Creates rows or cones of objects when pulsed by a script or a siege weapon.</summary>
public sealed class EmitterObject : ServerObject
{
    private string? _spawn;
    private int _quantity = 1;
    private float _width;
    private Vector3 _velocity;
    private float _distortion;

    // Ссылки живых объектов на момент последнего импульса, не история всех выстрелов.
    public List<ObjectReference> Emitted { get; } = [];

    public int TotalEmitted { get; private set; }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "SPAWN":
                _spawn = node.Value.Trim();
                return true;
            case "QUANTITY":
                _quantity = Math.Max(1, KeyFlags.Number(node.Value));
                return true;
            case "WIDTH":
                _width = ObjectPlacement.ParseFloat(node.Value);
                return true;
            case "VELOCITY":
                _velocity = node.Value.Contains(',') ? ObjectPlacement.ParseVector(node.Value)
                    : new Vector3(ObjectPlacement.ParseFloat(node.Value), 0, 0);
                return true;
            case "DISTORTION":
                _distortion = ObjectPlacement.ParseFloat(node.Value);
                return true;
            default:
                return base.OnEvalKey(key, node);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        switch (message.Code)
        {
            case ObjectMessages.Impulse:
                // ReviewV7 W7-2 (decisions.md item 29, as the original): the
                // sender is not read (sub_10065E20 passes it to sub_10065A10, which
                // ignores it) - the emitter owns its shots, whoever pulsed it.
                Emit(_velocity, Index);
                return 1;
            case GameMessages.EmitVelocity:
                var velocity = message.Data is Vector3 vector ? vector : new Vector3(message.Param0, 0, 0);
                Emit(velocity, Index);
                return 1;
            default:
                return base.OnMessage(message);
        }
    }

    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        if (Core.Parent != 0)
        {
            Core.Flags &= ~ObjectFlags.NoUpdate;
        }
    }

    private void Emit(Vector3 velocity, int owner)
    {
        Emitted.RemoveAll(reference => World.Resolve(reference) < 0);
        if (string.IsNullOrEmpty(_spawn))
        {
            return;
        }

        var source = World.WorldMatrix(Index);
        var forward = Vector3.Normalize(new Vector3(source.M11, source.M12, source.M13));
        var side = Vector3.Normalize(new Vector3(source.M21, source.M22, source.M23));
        var up = Vector3.Normalize(new Vector3(source.M31, source.M32, source.M33));
        for (var i = 0; i < _quantity; i++)
        {
            var across = _quantity <= 1 ? 0 : ((i / (float)(_quantity - 1)) - 0.5f) * _width;
            var matrix = source;
            matrix.Translation += side * across;
            var created = World.Create(_spawn, matrix, owner);
            if (created < 0)
            {
                continue;
            }

            var direction = forward;
            if (_distortion != 0)
            {
                var scale = MathF.Tan(_distortion * MathF.Tau);
                direction = Vector3.Normalize(forward + (side * RandomSigned() * scale) + (up * RandomSigned() * scale));
            }

            var speed = velocity.Length();
            var emittedVelocity = speed > 0 && velocity.Y == 0 && velocity.Z == 0
                ? direction * velocity.X
                : Vector3.TransformNormal(velocity, source);
            World.Physics.SetVelocity(created, emittedVelocity);
            Emitted.Add(World.Reference(created));
            TotalEmitted++;
        }
    }

    private float RandomSigned() => ((float)World.RandomFraction() * 2) - 1;
}
