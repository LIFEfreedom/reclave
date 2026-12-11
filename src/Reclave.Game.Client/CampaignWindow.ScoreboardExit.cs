using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

public sealed partial class CampaignWindow
{
    private double _scoreboardClock;
    private double _scoreboardSavingUntil = -1;
    private double _scoreboardExitStarted = -1;
    private int _scoreboardRequest;
    private string _scoreboardExitCommand = "";
    private string _scoreboardReply = "";
    private bool _scoreboardRequestSent;
    public bool SaveGame { get; set; } = true;
    public bool SavingCampaign => Phase == 10 && _scoreboardSavingUntil >= 0;
    public bool ScoreboardBusy => SavingCampaign || Phase == 10 && _scoreboardExitStarted >= 0;
    public string ScoreboardError { get; private set; } = "";
    public float ScoreboardVolume => _scoreboardExitStarted < 0 ? 1 : (float)(1 - Math.Clamp((_scoreboardClock - _scoreboardExitStarted) * 2.5, 0, 1));

    /// <summary>GW1005DE70: Replay и gui_cancel/gui_back завершают табло одной веткой.</summary>
    public string? ReplayCommand()
    {
        if (Phase == 10 && CapturesInput && CanAdvance && !ScoreboardBusy && ScoreboardPages.Count > 0 && ScoreboardFinalPage)
        { ScoreboardError = ""; BeginScoreboardOutro("gui_prev"); }
        return null;
    }

    public void FocusScoreboard(bool replay)
    {
        if (Phase != 10 || ScoreboardBusy) { return; }
        EnsureLayout(); _focusMode = true; _gui?.SetFocus(replay && ScoreboardFinalPage ? "replay" : "continue");
    }

    /// <summary>Remake, coop: the scoreboard ends with the players' statistics (decisions.md 50).</summary>
    public bool HasCoopStats => ScoreboardPages.Count > 0 && PageType(ScoreboardPages[^1]) == CoopStatsPage;

    /// <summary>
    /// The page with «Заново» and the original's last button: any page without the coop statistics,
    /// only the statistics with them — the pages before it have one «Продолжить».
    /// </summary>
    public bool ScoreboardFinalPage => !HasCoopStats || _scoreboardPage + 1 >= ScoreboardPages.Count;

    /// <summary>The page type the server gives the coop statistics (GameObject.CoopStatsPage).</summary>
    public const int CoopStatsPage = 4;

    private static int PageType(RegistryNode page) =>
        int.TryParse(page.GetValue("TYPE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var type) ? type : 0;

    private void BeginScoreboardContinue()
    {
        ScoreboardError = ""; CancelPointer();
        if (SaveGame && _scoreboard?.GetValue("SAVE") == "1")
        {
            // GW1005DE70/1005F670: InfoScreen1с -> campaign_savegame -> outro -> gui_next10.
            _scoreboardSavingUntil = _scoreboardClock + 1;
            _scoreboardReply = NextScoreboardRequest("save"); _scoreboardRequestSent = false;
        }
        else { BeginScoreboardOutro("gui_next"); }
    }

    private string NextScoreboardRequest(string kind) => kind + " " + _resultSequence + " " + (++_scoreboardRequest).ToString(CultureInfo.InvariantCulture);

    private void BeginScoreboardOutro(string command)
    {
        CancelPointer(); _scoreboardSavingUntil = -1; _scoreboardExitStarted = _scoreboardClock;
        _scoreboardExitCommand = command; _scoreboardRequestSent = false;
        _scoreboardReply = NextScoreboardRequest(command == "gui_prev" ? "replay" : "next");
    }

    private void ResetScoreboardTransition()
    {
        _scoreboardSavingUntil = _scoreboardExitStarted = -1;
        _scoreboardReply = _scoreboardExitCommand = ""; _scoreboardRequestSent = false; ScoreboardError = "";
    }

    /// <summary>Автозагрузка брифинга и команды табло; запись делает сервер с подтверждением результата/запроса.</summary>
    public string? Update(double now, ClientRegistry registry)
    {
        UpdateMapIntro(now);
        ExpireEquipmentPredictions(now);
        _scoreboardClock = now;
        if (Phase == 8 && _equipmentFadeQueued) { _equipmentFadeQueued = false; return "equip_fadecharacter 1"; }
        if (Phase == 8 && _equipmentReadyQueued && !_equipmentReadySent)
        { _equipmentReadyQueued = false; _equipmentReadySent = true; _equipmentReadySentAt = now; return "cmd equipnext"; }
        // ReviewV10 C-11: сервер мог отбросить готовность, а повтор уже готового ничего не меняет.
        _equipmentReadySentAt ??= now;
        if (Phase == 8 && _equipmentReadySent && !EquipmentReady && now - _equipmentReadySentAt >= EquipmentPredictionSeconds)
        { _equipmentReadySentAt = now; return "cmd equipnext"; }
        if (Phase == 12 && CapturesInput && CanAdvance && _worldReady && !_loadingInfoSent)
        { _loadingInfoSent = true; return "cmd loadinginforeceived"; }
        if (Phase != 10) { ResetScoreboardTransition(); return null; }
        if (!CanAdvance && ScoreboardBusy) { ResetScoreboardTransition(); return null; }
        if (!ScoreboardBusy) { return null; }
        var response = registry.Get(ClientRegistry.Main, "CAMPAIGNACTIONREPLY");
        if (_scoreboardRequestSent && response == _scoreboardReply + " 0")
        { ResetScoreboardTransition(); ScoreboardError = text.Format("§LREMAKE_SAVEFAILED"); return null; }
        if (SavingCampaign)
        {
            if (_scoreboardRequestSent && response == _scoreboardReply + " 1") { BeginScoreboardOutro("gui_next"); return null; }
            if (!_scoreboardRequestSent && now > _scoreboardSavingUntil)
            { _scoreboardRequestSent = true; return "campaign_savegame " + _scoreboardReply[5..]; }
        }
        else if (!_scoreboardRequestSent && now - _scoreboardExitStarted > 0.4)
        {
            _scoreboardRequestSent = true;
            return _scoreboardExitCommand + " 10 " + _scoreboardReply[(_scoreboardExitCommand == "gui_prev" ? 7 : 5)..];
        }
        return null;
    }

    private void RenderScoreboardTransition(IOverlaySink sink, float time)
    {
        if (SavingCampaign) { GuiWindow.RenderInfoScreen(sink, text, "§LMENU_SAVING", time); }
        if (ScoreboardError.Length > 0) { sink.Text("Clairvaux", ScoreboardError, new Vector2(320, 385), 14, 0xFFFF7777, 600); }
        if (_scoreboardExitStarted >= 0)
        {
            // GW10026260: alpha = elapsed *2.5*255, чёрный fade; часы те же, что у старта и громкости.
            var alpha = (uint)(Math.Clamp((_scoreboardClock - _scoreboardExitStarted) * 2.5, 0, 1) * 255);
            sink.Rectangle(new Vector4(0, 0, 640, 480), alpha << 24);
        }
    }
}
