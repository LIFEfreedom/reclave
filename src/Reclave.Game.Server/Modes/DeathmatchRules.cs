namespace Reclave.Game.Server;

/// <summary>
/// Deathmatch, CWObject_P3DM (multiplayer.md §Классы): every player for himself, a frag for a kill
/// and one off for a suicide; the match ends with its time or when exactly one player reaches the
/// score limit (slot 77, 10053C70). Its scoreboard (slot 89, 10053FA0) lists the players by frags.
/// </summary>
internal class DeathmatchRules(GameObject game) : MatchRules(game)
{
    public override string Mode => "DM";

    protected override bool ScoreLimitReached()
    {
        if (ScoreLimit <= 0) { return false; }
        var reached = Records.Where(record => record.Frags >= ScoreLimit).ToList();
        if (reached.Count != 1) { return false; }
        Winner = reached[0].Place;
        return true;
    }
}
