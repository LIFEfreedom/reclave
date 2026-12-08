using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server;

[Flags]
internal enum GroundItemFlags
{
    None = 0,
    Rotate = 1,
    NoFall = 2,
}

/// <summary>An RPG item on the ground: falls, offers itself to touching characters and can hold an exchanged weapon.</summary>
public sealed class ItemObject : ServerObject
{
    private static readonly ImmutableArray<string> FlagNames = ["rotate", "nofall"];

    private RpgFactory? _factory;
    private RpgItem? _item;
    private GroundItemFlags _flags;
    private SimpleMessage? _onPickup;
    private int _pickupDelay;
    private int _restTicks;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_pickupDelay);
        writer.Write(_restTicks);
    }

    public ItemObject()
    {
        IntersectNotify = CollisionFlags.Player;
    }

    private RpgFactory Factory => _factory ??= new RpgFactory(World.Files.RpgTemplates, World.Log);

    public RpgItem? Item => _item;

    protected override void OnCreate()
    {
        base.OnCreate();
        // GC10162B40: штатное свечение лежащего предмета перед чтением его ключей.
        Core.Model1 = (ushort)World.Resources.Model("Glimmer2");
    }

    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        if (_item is RpgCoin coin) { World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(0x139, coin.Coins, Sender: Index)); }
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "RPGOBJECT":
                _item = Factory.Create(node) as RpgItem;
                return true;
            case "FLAGS":
                _flags = (GroundItemFlags)KeyFlags.Parse(node.Value, FlagNames);
                return true;
            case "MSG_ONPICKUP":
                _onPickup = SimpleMessage.Parse(node.Value, World.NamePrefix);
                return true;
            default:
                return ModelKeys.Evaluate(this, key, node) || base.OnEvalKey(key, node);
        }
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        Configure();
    }

    protected override void OnRefresh()
    {
        StepPhysics();

        if (_pickupDelay > 0)
        {
            _pickupDelay--;
            return;
        }

        var selection = World.Physics.PushEmptySelection();
        try
        {
            var state = Core.Physics with { Intersection = CollisionFlags.Player };
            World.Physics.SelectIntersecting(selection, World.WorldMatrix(Index), state);
            foreach (var other in World.Physics.GetSelection(selection))
            {
                if (other != Index && World[other] is CharacterObject { PlayerNumber: >= 0 })
                {
                    Offer(other);
                    break;
                }
            }
        }
        finally
        {
            World.Physics.PopSelection();
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        switch (message.Code)
        {
            case PhysicsMessages.Intersection when message.Param0 != Index:
                Offer(message.Param0);
                return 1;
            case GameMessages.GroundExchange:
                if (message.Param1 != 0)
                {
                    _onPickup?.Send(World, Index, message.Sender);
                }

                if (message.Data is not RpgItem item)
                {
                    World.Destroy(Index);
                    return 1;
                }

                _item = item;
                _pickupDelay = Math.Max(0, message.Param0);
                Configure();
                return 1;
            default:
                return base.OnMessage(message);
        }
    }

    private void Offer(int character)
    {
        if (!IsDestroyed && _pickupDelay == 0 && _item is not null
            && World[character] is CharacterObject { PlayerNumber: >= 0 })
        {
            World.Send(character, new ObjectMessage(GameMessages.GroundPickup, Sender: Index, Data: _item));
        }
    }

    // 10163740: the step runs only from rest (|v|^2 < 1e-4), at most five resting ticks in a row,
    // with velocity (0.95x, 0.95y, z - 1), small components zeroed, and no acceleration. With the
    // PHYSPRIM intersection mask of 0 nothing holds the item, so a falling item dips one unit
    // and hangs where it was placed; nofall (10164050 clears the bit) never steps at all.
    private void StepPhysics()
    {
        if (_flags.HasFlag(GroundItemFlags.NoFall) || _restTicks > 4
            || Core.Velocity.LengthSquared() >= 1e-4f)
        {
            return;
        }

        var velocity = Core.Velocity;
        velocity.X = MathF.Abs(velocity.X *= 0.95f) < 0.1f ? 0 : velocity.X;
        velocity.Y = MathF.Abs(velocity.Y *= 0.95f) < 0.1f ? 0 : velocity.Y;
        velocity.Z -= 1;
        World.Physics.SetVelocity(Index, velocity);
        var move = new MoveParameters();
        World.Physics.Move(Index, 1, ref move);
        _restTicks = Core.Velocity.LengthSquared() < 1e-4f ? _restTicks + 1 : 0;
    }

    private void Configure()
    {
        if (_item is { } item)
        {
            Core.Model0 = item.Model is { Length: > 0 } model ? (ushort)World.Resources.Model(model) : (ushort)0;
        }

        var state = Core.Physics;
        if (state.Primitive == PrimitiveType.None)
        {
            state.SetPrimitive(PrimitiveType.Box, new Vector3(8));
        }

        state.Collision |= CollisionFlags.Pickup;
        state.ExcludeObject = Owner >= 0 ? (short)Owner : (short)-1;

        World.Physics.SetPhysics(Index, state);
        if (_flags.HasFlag(GroundItemFlags.Rotate))
        {
            World.Physics.SetRotationVelocity(Index, Vector3.UnitZ, 0.01f);
        }
    }
}
