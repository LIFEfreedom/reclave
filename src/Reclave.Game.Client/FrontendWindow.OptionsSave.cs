namespace Reclave.Game.Client;

public sealed partial class FrontendWindow
{
    private double _optionsSavingUntil = -1;
    private bool _optionsSaveRequested;
    private bool _optionsSaveFailed;
    public bool SavingOptions => _optionsSavingUntil >= 0;

    private void BeginOptionsSave()
    {
        CancelPointer(); Error = ""; _optionsSaveRequested = false;
        // GW10042F30/10047BA0/1004A020: сообщение1с, затем option_save и outro.
        _optionsSavingUntil = _seconds + 1;
    }

    /// <summary>Хост подтверждает запись; первая ошибка оставляет OPTIONS для повтора, вторая подряд закрывает его.</summary>
    public void CompleteOptionsSave(bool saved)
    {
        if (!_optionsSaveRequested || !SavingOptions) { return; }
        _optionsSavingUntil = -1; _optionsSaveRequested = false;
        if (saved && OptionsAnimation is { } animation)
        {
            _optionsSaveFailed = false;
            if (animation.BeginExit(_back)) { CancelPointer(); _sounds.Enqueue("menu_ok"); }
        }
        else if (!saved)
        {
            _sounds.Enqueue("gui_error");
            if (_optionsSaveFailed && OptionsAnimation is { } failed && failed.BeginExit(_back)) { CancelPointer(); _optionsSaveFailed = false; }
            else { _optionsSaveFailed = true; }
        }
        else { _sounds.Enqueue("gui_error"); }
    }
}
