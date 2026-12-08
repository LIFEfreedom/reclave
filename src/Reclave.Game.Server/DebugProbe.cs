using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;

namespace Reclave.Game.Server;

/// <summary>
/// The host's stand-in for a player until one plays (not a class of the original; the host registers
/// it): a box of the player's size and flags (analysis/engine/physics.md, GC:101562C0) that the host
/// puts in player slot 0 and leads under its free camera. Each tick it moves from where it stands to
/// <see cref="Goal"/> the way a character's step does, so triggers on the way hear it (0x03) and
/// doors, platforms and teleports react. It bumps into nothing and passes through characters; where
/// something else that stops players is in the way, it is set down at the goal without notices. When
/// something else moves it — a teleport — it stays there for a tick and reports it in
/// <see cref="Moved"/>.
/// </summary>
public sealed class DebugProbe : ServerObject
{
    public const string ClassId = "OE_DebugProbe";

    /// <summary>PHYS_WIDTH of the player's template: the box's half width.</summary>
    public const float HalfWidth = 13;

    /// <summary>PHYS_HEIGHT: the box's half height; the box stands on the origin.</summary>
    public const float HalfHeight = 28;

    private const CollisionFlags AnyFlag = (CollisionFlags)0xFFFF;

    private Vector3? _left;

    /// <summary>Where the probe's feet go at its next tick.</summary>
    public Vector3 Goal { get; set; }

    /// <summary>The world matrix something else put the probe at since the host last looked; the host clears it.</summary>
    public Matrix4x4? Moved { get; set; }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        Core.Flags |= ObjectFlags.NoUpdate;
        var state = PhysicsState.Default with
        {
            Flags = PhysicsFlags.Offset,
            Collision = CollisionFlags.Character | CollisionFlags.Player | CollisionFlags.PhysObject | CollisionFlags.WorldTeleport,
            Intersection = CollisionFlags.None,
        };
        state.SetPrimitive(PrimitiveType.Box, new Vector3(HalfWidth, HalfWidth, HalfHeight), new Vector3(0, 0, HalfHeight));
        World.Physics.SetPhysics(Index, state);
        Goal = World.WorldMatrix(Index).Translation;
    }

    protected override void OnRefresh()
    {
        var at = World.WorldMatrix(Index);
        if (_left is { } left && Vector3.DistanceSquared(at.Translation, left) > 1)
        {
            Moved = at;
            Goal = at.Translation;
            _left = at.Translation;
            return;
        }

        // Everything around the way but characters: it passes through them as through nothing.
        var to = Matrix4x4.CreateTranslation(Goal);
        var physics = World.Physics;
        var selection = physics.PushEmptySelection();
        try
        {
            physics.SelectBox(selection, Box3.Union(physics.Bounds(Index), physics.StateBounds(Core.Physics, to)), AnyFlag);
            foreach (var other in physics.GetSelection(selection).ToList())
            {
                if (World[other] is CharacterObject)
                {
                    physics.Deselect(selection, other);
                }
            }

            var info = CollisionInfo.Create();
            if (!physics.MovePosition(selection, Index, Core.LocalMatrix, to, false, ref info))
            {
                physics.Place(Index, to);
            }
        }
        finally
        {
            physics.PopSelection();
        }

        _left = Goal;
    }
}
