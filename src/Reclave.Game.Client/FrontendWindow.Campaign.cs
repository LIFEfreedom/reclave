namespace Reclave.Game.Client;

public sealed partial class FrontendWindow
{
    /// <summary>ESC поглощается до готовности карты; на карте гостю открывает паузу, ведущему — главное меню.</summary>
    public bool HandleCampaignBack(bool loading, CampaignWindow? campaign)
    {
        if (CapturesInput) { return false; }
        if (loading || campaign is { Phase: 5, MapVideoReady: false }) { return true; }
        if (campaign is not { Phase: 5, MapVideoReady: true }) { return false; }
        // ReviewV2 №164: у гостя нет выхода из MENU (новая игра и загрузка — только ведущему),
        // поэтому ему открывается пауза: продолжить закрывает окно, остальное безопасно отклоняется.
        if (IsGuest) { _playing = true; _back = "GAMEMENU_CAMPAIGN"; Open("GAMEMENU_CAMPAIGN"); return true; }
        Open("MENU"); return true;
    }
}
