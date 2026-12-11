using Reclave.Engine.Server;
using Reclave.Game;

namespace Reclave.Game.Server;

/// <summary>
/// Whom $player means to the records of a script (docs/decisions.md, 62), and whether he only stands in
/// for the one the script was about, who left. A stand-in goes on with the script, but its harm is not
/// for him (decision 66; ReviewV11 W11-3).
/// </summary>
internal readonly record struct ScriptLead(Player? Player, bool StandIn = false)
{
    /// <summary>The script is about a player who is no longer here, or has no body.</summary>
    public bool IsGone(ServerWorld world) => Player is not null && (!world.Players.Contains(Player) || world[Player.Object] is null);

    /// <summary>The lead for the next record: the same one while he is here, else whom $player means without him.</summary>
    public ScriptLead Current(ServerWorld world, int owner, int activator)
    {
        var gone = IsGone(world);
        return Player is not null && !gone
            ? this
            : new(world.PlayerOfObject(SimpleMessage.PlayerFor(world, owner, activator)), StandIn || gone);
    }

    /// <summary>The scripts' damage to $player: impulse 7 of the character's AI.</summary>
    public static bool Harms(SimpleMessage message) =>
        message is { TargetType: MessageTarget.Player, Code: GameMessages.AiImpulse, Param0: 7 };
}
