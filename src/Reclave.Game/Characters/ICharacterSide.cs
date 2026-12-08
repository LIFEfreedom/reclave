using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;

namespace Reclave.Game.Characters;

/// <summary>
/// What the shared character code needs of the side it runs on (docs/architecture.md, Р12): the
/// physics of the objects, their cores, the tick, and the effects that belong to one side — the
/// server's voice lines, damage and drowning (the original told them by the bit cd+20 &amp; 4), the
/// game object's look at each control record. The client's prediction answers the server's effects
/// with nothing.
/// </summary>
public interface ICharacterSide
{
    PhysicsWorld Physics { get; }

    /// <summary>The server's tick of the character: its effects happen (cd+20 &amp; 4).</summary>
    bool IsServer { get; }

    /// <summary>The prediction's step: physics without side effects (flag 1) and the springs take the climb.</summary>
    bool IsPredicting { get; }

    /// <summary>Cheat commands work for the character's player (noclip): the host's decision, never the data's.</summary>
    bool CheatsAllowed(int index);

    bool Exists(int index);

    /// <summary>An object's core: flags, velocity, physics state.</summary>
    ref ObjectCore Core(int index);

    /// <summary>INTERSECTNOTIFY of the character, which its selection also gathers (the client has none).</summary>
    CollisionFlags IntersectNotify(int index);

    /// <summary>The game object sees a player's record first (0x81): true — it took it and the character skips it.</summary>
    bool GameTakes(int character, in ControlRecord record);

    /// <summary>Server-only RPG commands and activate-item records; prediction leaves them to the server.</summary>
    bool CharacterTakes(int character, in ControlRecord record);

    /// <summary>A voice line of the character's dialogue (PlayDialogue, 101630B0); the server's only.</summary>
    void Dialogue(int character, int line);

    /// <summary>Damage the character does itself (a hard landing, drowning, kill); the server's only.</summary>
    void Damage(int character, int damage, DamageType type, Vector3? point);

    /// <summary>A random number in [0, count) (rand()): the server's generator.</summary>
    int Random(int count);

    /// <summary>A message to an object now (a telefrag's 0x106); the prediction sends none and answers 0.</summary>
    int Send(int target, in ObjectMessage message);
}
