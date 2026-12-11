using System.Globalization;
using Reclave.Engine;

namespace Reclave.Game.Server;

public sealed partial class GameObject
{
    private string _campaignSaveError = "";
    // Every failed save counts: the error alone does not say which of them it is about.
    private int _campaignSaveFailures;

    private bool TrySaveCampaign()
    {
        try { SaveCampaign(); _campaignSaveError = ""; return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Ключ, а не текст: клиент выводит его на языке своего издания.
            _campaignSaveError = "§LREMAKE_SAVEFAILED";
            _campaignSaveFailures++;
            World.Log?.Invoke("Не удалось сохранить кампанию: " + error.Message);
            return false;
        }
    }

    /// <summary>
    /// The host closes its coop game: the progress is written as quitcampaign writes it. False — the
    /// write failed, and the campaign stays with the error on its screen. Without a campaign, true.
    /// </summary>
    public bool SaveBeforeLeaving()
    {
        if (Campaign is null || TrySaveCampaign()) { return true; }
        PublishCampaign();
        return false;
    }

    private bool CampaignSaveCommand(int client, string argument)
    {
        if (!CampaignHost(client)) { return false; }
        if (argument.Length == 0) { return TrySaveCampaign(); }
        if (!ScoreboardRequest(client, argument, "save", out var reply, out var duplicate)) { return false; }
        if (!duplicate) { ReplyCampaignAction(client, reply, TrySaveCampaign()); }
        return true;
    }

    private bool CampaignGuiCommand(int client, string argument, bool previous)
    {
        var words = argument.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0 || !int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out var phase)
            || phase == 6 || phase != CampaignPhase || !CampaignHost(client) && phase != 8) { return false; }
        if (previous && phase == 8)
        {
            if (words.Length != 1 || !CampaignHost(client) || Campaign is not { } campaign) { return false; }
            if (!TrySaveCampaign()) { PublishCampaign(); return false; }
            EndCutscene();
            LoadCampaign(campaign);
            return true;
        }
        if (phase != 10) { return !previous && words.Length == 1 && AdvanceCampaign(client, phase); }
        var reply = "";
        if (words.Length == 2)
        {
            if (!ScoreboardRequest(client, words[1], previous ? "replay" : "next", out reply, out var duplicate)) { return false; }
            if (duplicate) { return true; }
        }
        if (previous && !TrySaveCampaign())
        { if (reply.Length > 0) { ReplyCampaignAction(client, reply, false); } return true; }
        if (reply.Length > 0) { ReplyCampaignAction(client, reply, true); }
        if (!previous) { return AdvanceCampaign(client, 10); }
        // GC10042B65/1003FD25: сохранение и брифинг той же миссии, без карты/магазина.
        CampaignPhase = 12; PublishCampaign(); return true;
    }

    private bool ScoreboardRequest(int client, string argument, string kind, out string reply, out bool duplicate)
    {
        reply = ""; duplicate = false;
        var words = argument.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (CampaignPhase != 10 || !CampaignHost(client) || words.Length != 2
            || !int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out var sequence) || sequence != _campaignResultSequence
            || !int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out var request) || request <= 0) { return false; }
        reply = kind + " " + sequence.ToString(CultureInfo.InvariantCulture) + " " + request.ToString(CultureInfo.InvariantCulture);
        var old = World.PlayerOf(client)!.Registry.Get(ClientRegistry.Main, "CAMPAIGNACTIONREPLY")?.Split(' ');
        if (old is { Length: 4 } && old[1] == sequence.ToString(CultureInfo.InvariantCulture) && int.TryParse(old[2], NumberStyles.None, CultureInfo.InvariantCulture, out var oldRequest))
        {
            if (oldRequest > request || oldRequest == request && old[0] != kind) { return false; }
            duplicate = oldRequest == request;
        }
        return true;
    }

    private void ReplyCampaignAction(int client, string reply, bool success) =>
        World.PlayerOf(client)!.Registry.Set(ClientRegistry.Main, "CAMPAIGNACTIONREPLY", reply + (success ? " 1" : " 0"));
}
