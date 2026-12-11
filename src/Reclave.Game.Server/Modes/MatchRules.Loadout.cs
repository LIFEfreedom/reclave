using Reclave.Engine;
using Reclave.Game;

namespace Reclave.Game.Server;

/// <summary>
/// The window ENTERWINDOW names (Sv.xrg: selectclass) as the remake has it: the arena's choice of a
/// side, a character and its items (decisions.md 44). The client opens it when the server sets its
/// WINDOW and answers with <c>loadout</c>; the original's buttons sent <c>cmd2 spectator, 0; cmd joingame</c>,
/// and so does a choice made in the overview.
/// </summary>
internal abstract partial class MatchRules
{
    /// <summary>Whether the record waits in the window: the mode names one and the client shows it (<see cref="ArenaLoadouts.WindowVariable"/>).</summary>
    private bool OpenWindow(PlayerRecord record)
    {
        if (EnterWindow.Length == 0 || record.Loadout is not null || World.PlayerOf(record.Client) is not { } player
            || player.Variables.GetValueOrDefault(ArenaLoadouts.WindowVariable) != "1") { return false; }
        player.Registry.Set(ClientRegistry.Main, "WINDOW", EnterWindow);
        return true;
    }

    /// <summary>
    /// <c>loadout &lt;side&gt; &lt;hero&gt; [item…]</c>: a choice the install allows becomes the record's
    /// character from its next appearance; one made in the overview enters the game at once. The side
    /// is the team where the mode has teams.
    /// </summary>
    private void Choose(PlayerRecord record, string argument)
    {
        if (!record.LoadoutCredit.Spend(World.Tick, TimeSpan.FromSeconds(World.Time), out var first))
        {
            if (first) { World.SendConsole(record.Client, "Too many messages: wait a moment."); }
            return;
        }

        if (Game.Loadouts is not { } loadouts || !loadouts.TryParse(argument, out var choice)
            || loadouts.Template(choice) is not { } template)
        {
            World.SendConsole(record.Client, $"No such character: {argument}.");
            return;
        }

        record.Loadout = choice;
        record.Character = template;
        ChooseSide(record, choice.Side.ToString());
        if ((record.Flags & MatchFlags.Overview) != 0)
        {
            Command(record, "SPECTATOR", "0");
            Command(record, "JOINGAME", "");
        }
    }

    /// <summary>The side of a choice: nothing without teams.</summary>
    protected virtual void ChooseSide(PlayerRecord record, string side) { }
}
