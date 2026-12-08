using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

/// <summary>
/// Remake: a guest's equipment screen answers its own buys, sales and hero changes at once. The server
/// stays the authority: <see cref="Sent"/> lays each command the window gives over the server's view
/// until the server's count of taken equipment commands (EQUIPCOMMANDS) reaches it, and then the
/// server's own view, the refusal included, takes its place. Before, every press waited for the round
/// trip and the registry's turn, half a second on a 450 ms link.
/// </summary>
public sealed partial class CampaignWindow
{
    /// <summary>A command the server dropped (its credit for commands ran out) is let go after this long.</summary>
    public const double EquipmentPredictionSeconds = 3;

    private readonly List<(int Sequence, string Verb, string Argument)> _pendingEquipment = [];
    private IReadOnlyList<RegistryNode> _serverEquipment = [];
    private string _serverCharacter = "";
    private int _serverFreeGold, _equipmentAcknowledged, _equipmentSent;
    private double _equipmentClock, _equipmentPredictionEnd;

    /// <summary>The window's command went to the server: its outcome is shown until the server answers it.</summary>
    public void Sent(string command)
    {
        var parts = command.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || Phase != 8) { return; }
        var verb = parts[0].ToUpperInvariant();
        var argument = parts[1];
        if (verb is not ("EQUIP_BUY" or "EQUIP_SELL")
            && !(verb == "CMD" && (argument.Equals("nextcharacter", StringComparison.OrdinalIgnoreCase)
                || argument.Equals("prevcharacter", StringComparison.OrdinalIgnoreCase)))) { return; }
        // The server counts from its own start: the first command of a quiet window follows what it last said.
        if (_pendingEquipment.Count == 0) { _equipmentSent = _equipmentAcknowledged; }
        _pendingEquipment.Add((++_equipmentSent, verb, argument));
        _equipmentPredictionEnd = _equipmentClock + EquipmentPredictionSeconds;
        PredictEquipment(); EnsureLayout();
    }

    private bool AcknowledgeEquipment(int acknowledged)
    {
        _equipmentAcknowledged = acknowledged;
        var count = _pendingEquipment.Count;
        if (Phase != 8) { _pendingEquipment.Clear(); }
        // Commands are answered in the order sent; a loop keeps the steady frame free of allocations.
        while (_pendingEquipment.Count > 0 && _pendingEquipment[0].Sequence <= acknowledged) { _pendingEquipment.RemoveAt(0); }
        return count != _pendingEquipment.Count;
    }

    private void ExpireEquipmentPredictions(double now)
    {
        _equipmentClock = now;
        if (_pendingEquipment.Count == 0 || now < _equipmentPredictionEnd) { return; }
        _pendingEquipment.Clear(); PredictEquipment(); EnsureLayout();
    }

    private void ClearEquipmentPredictions()
    {
        if (_pendingEquipment.Count == 0) { return; }
        _pendingEquipment.Clear(); PredictEquipment();
    }

    // The server's view with the pending commands applied as the server applies them
    // (CycleCampaignCharacter, CampaignEquipment.Buy/Sell); the selection keeps its item.
    private void PredictEquipment()
    {
        var item = SelectedItem;
        var emptySlot = _itemSelection < 0;
        var character = _serverCharacter;
        List<RegistryNode>? items = null;
        foreach (var (_, verb, argument) in _pendingEquipment)
        {
            if (verb == "CMD")
            {
                var choices = _progress?.Characters(_progress.LastChallenge) ?? [];
                if (choices.Count == 0) { continue; }
                var index = -1;
                for (var i = 0; i < choices.Count; i++)
                {
                    if (choices[i].Equals(character, StringComparison.OrdinalIgnoreCase)) { index = i; break; }
                }
                var direction = argument.Equals("nextcharacter", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
                character = choices[(index + direction + choices.Count) % choices.Count];
                continue;
            }
            items ??= [.. _serverEquipment.Select(node => node.Clone())];
            var target = items.FirstOrDefault(node => node.Key.Equals(argument, StringComparison.OrdinalIgnoreCase));
            if (target is null) { continue; }
            if (verb == "EQUIP_SELL") { if (target.GetValue("OWNED") == "1") { target.SetValue("OWNED", "0"); } continue; }
            if (target.GetValue("AVAILABLE") != "1") { continue; }
            var type = ItemType(target);
            foreach (var owned in items.Where(node => node.GetValue("OWNED") == "1" && ItemType(node) == type)) { owned.SetValue("OWNED", "0"); }
            target.SetValue("OWNED", "1");
        }
        Character = character;
        Equipment = items ?? _serverEquipment;
        FreeGold = items is null ? _serverFreeGold
            : (int)Math.Clamp(_serverFreeGold + OwnedPrice(_serverEquipment) - OwnedPrice(items), int.MinValue, int.MaxValue);
        var itemIndex = -1;
        for (var i = 0; i < Equipment.Count; i++)
        {
            if (Equipment[i].Key.Equals(item, StringComparison.OrdinalIgnoreCase)) { itemIndex = i; break; }
        }
        _itemSelection = itemIndex >= 0 ? itemIndex : emptySlot ? -1 : 0;
    }

    private static long OwnedPrice(IReadOnlyList<RegistryNode> items) => items.Where(node => node.GetValue("OWNED") == "1")
        .Sum(node => long.TryParse(node.GetValue("PRICE"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var price) ? price : 0);
}
