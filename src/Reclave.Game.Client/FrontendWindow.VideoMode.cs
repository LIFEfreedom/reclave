namespace Reclave.Game.Client;

public sealed partial class FrontendWindow
{
    private VideoMode _appliedVideoMode;
    private bool _videoModeApplyRequested;
    private double _videoModeConfirmationUntil = -1;
    public bool VideoModeConfirmationOpen => _videoModeConfirmationUntil >= 0;
    public int VideoModeConfirmationSeconds => VideoModeConfirmationOpen ? (int)Math.Ceiling(Math.Max(0, _videoModeConfirmationUntil - _seconds)) : 0;

    /// <summary>Защита ремейка по Р15: неподтверждённый режим откатывается через10 секунд.</summary>
    public void BeginVideoModeConfirmation(double now)
    {
        if (!double.IsFinite(now)) { throw new ArgumentOutOfRangeException(nameof(now)); }
        if (Name != "OPTIONS" || DialogOpen || InfoScreenOpen || !VideoSettingsChanged)
        { throw new InvalidOperationException("Нет выбранного нового видеорежима."); }
        _seconds = now;
        _videoModeApplyRequested = false;
        OpenDialog("§LREMAKE_KEEPVIDEOMODE", new FrontendAction("keepvideomode"));
        _videoModeConfirmationUntil = now + 10;
    }

    public void RejectVideoMode()
    {
        _videoModeApplyRequested = false;
        _videoModeConfirmationUntil = -1;
        ResetVideoSelection();
        _dialog?.CancelPointer(); _dialog = null;
        if (Name == "OPTIONS") { RefreshOptions("OPTION_GROUP_" + _optionsGroup); }
    }
}
