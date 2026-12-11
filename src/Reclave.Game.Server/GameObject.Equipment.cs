using System.Globalization;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server;

public sealed partial class GameObject
{
    private CampaignEquipment? _equipment;
    private CampaignEquipment Equipment => _equipment ??= new CampaignEquipment(World.Files.RpgTemplates);

    private void PrepareCampaignPlayer(PlayerRecord record)
    {
        if (Campaign is not { LastChallenge.Length: > 0 } campaign || World.PlayerOf(record.Client) is not { } player) { return; }
        var choices = campaign.Characters(campaign.LastChallenge);
        var selected = campaign.PlayerCharacter(player.Slot);
        if (!choices.Contains(selected, StringComparer.OrdinalIgnoreCase))
        { selected = choices.Contains(campaign.LastCharacter, StringComparer.OrdinalIgnoreCase) ? campaign.LastCharacter : choices.Count > 0 ? choices[0] : ""; }
        if (selected.Length > 0 && campaign.SelectPlayerCharacter(player.Slot, selected))
        { record.Character = Equipment.PlayerTemplate(campaign, player.Slot); }
    }

    public bool SelectCampaignCharacter(int client, string name)
    {
        if (CampaignPhase != 8 || Campaign is not { } campaign || !_records.TryGetValue(client, out var record)
            || World.PlayerOf(client) is not { } player || !campaign.Characters(campaign.LastChallenge).Contains(name, StringComparer.OrdinalIgnoreCase)) { return false; }
        var mission = campaign.Definition.Challenge(campaign.LastChallenge, name);
        if (mission is null || !CampaignHost(client) && mission.GetValue("MAP") != _mission?.GetValue("MAP")) { return false; }
        if (!campaign.SelectPlayerCharacter(player.Slot, name)) { return false; }
        if (CampaignHost(client)) { _mission = mission; }
        UnreadyCampaignPlayer(record);
        PrepareCampaignPlayer(record);
        // The new body publishes the campaign itself.
        if (!Spawn(client)) { PublishCampaign(); }
        return true;
    }

    // m_Data[2] объекта игры: с ним клиент начинает рисовать мир экрана снаряжения (GC:10040895).
    private bool _equipCharacterShown;

    /// <summary>
    /// equip_fadecharacter (команда 19, GC:1004C365). Окно шлёт 1, когда кончилось вступление 02A: объект
    /// игры ставит m_Data[2], и мир с героем появляется у всех. 0 — по «Начать игру»: у персонажа
    /// клиента обнуляется модель 0, и герой пропадает перед видео ухода. Плавности у команды нет.
    /// </summary>
    public bool FadeCampaignCharacter(int client, string argument)
    {
        if (CampaignPhase != 8 || !_records.TryGetValue(client, out var record)
            || !int.TryParse(argument, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var shown)) { return false; }
        if (shown != 0)
        {
            if (!_equipCharacterShown) { _equipCharacterShown = true; PublishCampaign(); }
            return true;
        }
        if (World[record.Object] is not CharacterObject { IsDestroyed: false } character) { return false; }
        if (character.Core.Model0 != 0) { record.FadedModel = character.Core.Model0; }
        character.Core.SetModel(0, 0);
        return true;
    }

    // The departure did not come: a guest joined during its video, or the save failed.
    private void ShowFadedCharacter(PlayerRecord record)
    {
        if (record.FadedModel != 0 && World[record.Object] is CharacterObject { IsDestroyed: false, Core.Model0: 0 } character)
        { character.Core.SetModel(0, record.FadedModel); }
        record.FadedModel = 0;
    }

    /// <summary>
    /// Remake: on the equipment screen every player sees only its own hero. campaign.xw has one
    /// INFO_PLAYER_START and one camera path player1, so all heroes stand on the same spot under the
    /// same view, and a guest saw the host's hero and every change of it. Another player's hero is
    /// invisible for the client in phase 8 (the flags «object × client») and visible again outside it.
    /// </summary>
    private void ShowOwnCampaignHeroes()
    {
        foreach (var player in World.Players)
        {
            if (player is null) { continue; }
            foreach (var record in _records.Values)
            {
                if (record.Client == player.Client || record.Object <= 0 || World[record.Object] is not CharacterObject { IsDestroyed: false }) { continue; }
                var flags = player.FlagsOf(record.Object);
                var shown = CampaignPhase == 8 ? flags | ObjectFlags.Invisible : flags & ~ObjectFlags.Invisible;
                if (shown != flags) { player.SetFlagsOf(record.Object, shown); }
            }
        }
    }

    public bool BuyCampaignItem(int client, string id)
    {
        if (CampaignPhase != 8 || Campaign is not { } campaign || !_records.TryGetValue(client, out var record)
            || World.PlayerOf(client) is not { } player || !Equipment.Buy(campaign, player.Slot, id)) { return false; }
        UnreadyCampaignPlayer(record);
        var template = Equipment.PlayerTemplate(campaign, player.Slot);
        if (!template.Equals(record.Character, StringComparison.OrdinalIgnoreCase)) { record.Character = template; if (Spawn(client)) { return true; } }
        else { World.Send(record.Object, new ObjectMessage(GameMessages.CampaignGiveItem, 0, 1, Data: id)); }
        PublishCampaign();
        return true;
    }

    public bool SellCampaignItem(int client, string id)
    {
        if (CampaignPhase != 8 || Campaign is not { } campaign || !_records.TryGetValue(client, out var record)
            || World.PlayerOf(client) is not { } player || !CampaignEquipment.Sell(campaign, player.Slot, id)) { return false; }
        UnreadyCampaignPlayer(record);
        var template = Equipment.PlayerTemplate(campaign, player.Slot);
        if (!template.Equals(record.Character, StringComparison.OrdinalIgnoreCase)) { record.Character = template; if (Spawn(client)) { return true; } }
        else { World.Send(record.Object, new ObjectMessage(GameMessages.CampaignRemoveItem, Data: id)); }
        PublishCampaign();
        return true;
    }

    // ReviewV2 №164: ожидание начинается с первой готовности; молчащих добирает CheckEquipmentDeadline.
    private const int EquipmentWaitTicks = 3600;

    // The wait measures one uninterrupted stretch of "someone ready, someone not",
    // per record (ReviewV4 #228, W5-2): any loss of readiness (a purchase, a sale, a
    // failed save) restarts that player's own clock, and a newcomer or a leaver never
    // inherits someone else's deadline - each silent guest gets his own 3600 ticks
    // from joining, from becoming unready, or from the first other readiness.
    private void UnreadyCampaignPlayer(PlayerRecord record)
    {
        record.EquipmentReady = false;
        record.EquipmentWaitStart = -1;
        RefreshEquipmentWait();
    }

    // Called on every readiness or roster change in phase 8 (the callers in GameObject).
    private void RefreshEquipmentWait()
    {
        var anyReady = false;
        var anyUnready = false;
        foreach (var record in _records.Values)
        {
            if (World.PlayerOf(record.Client) is null) { continue; }
            if (record.EquipmentReady) { anyReady = true; record.EquipmentWaitStart = -1; }
            else { anyUnready = true; }
        }

        if (!anyReady || !anyUnready)
        {
            foreach (var record in _records.Values) { record.EquipmentWaitStart = -1; }
            return;
        }

        foreach (var record in _records.Values)
        {
            if (!record.EquipmentReady && World.PlayerOf(record.Client) is not null && record.EquipmentWaitStart < 0)
            { record.EquipmentWaitStart = World.Tick; }
        }
    }

    private bool ReadyCampaignPlayer(int client)
    {
        if (CampaignPhase != 8 || !_records.TryGetValue(client, out var record) || World.PlayerOf(client) is null) { return false; }
        // The window repeats a readiness it has no answer to; the one taken already stands.
        if (record.EquipmentReady) { return true; }
        record.EquipmentReady = true;
        record.EquipmentWaitStart = -1;
        RefreshEquipmentWait();
        FinishCampaignEquipment();
        if (CampaignPhase == 8) { ShowFadedCharacter(record); }
        PublishCampaign();
        return true;
    }

    /// <summary>ReviewV2 №164: фаза 8 не ждёт молчащего гостя вечно — по его собственному дедлайну готовность выставляется принудительно. Ведущего дедлайн не касается: фаза ждёт его решения, а не таймера.</summary>
    private void CheckEquipmentDeadline()
    {
        if (CampaignPhase != 8)
        {
            foreach (var record in _records.Values) { record.EquipmentWaitStart = -1; }
            return;
        }

        var forced = 0;
        foreach (var record in _records.Values)
        {
            if (record.EquipmentReady || record.EquipmentWaitStart < 0 || CampaignHost(record.Client)
                || World.PlayerOf(record.Client) is null || World.Tick - record.EquipmentWaitStart < EquipmentWaitTicks) { continue; }
            record.EquipmentReady = true;
            record.EquipmentWaitStart = -1;
            forced++;
        }

        if (forced == 0) { return; }
        World.Log?.Invoke($"Кампания: {forced} игрок(а) не подтвердили снаряжение за 3 минуты; готовность выставлена принудительно.");
        FinishCampaignEquipment();
        PublishCampaign();
    }
    private void FinishCampaignEquipment()
    {
        if (CampaignPhase == 8 && _records.Count > 0 && _records.Values.Where(r => World.PlayerOf(r.Client) is not null).All(r => r.EquipmentReady))
        {
            if (TrySaveCampaign()) { CampaignPhase = 12; }
            else { foreach (var record in _records.Values) { record.EquipmentReady = false; record.EquipmentWaitStart = -1; } }
        }
    }

    private bool CycleCampaignCharacter(int client, int direction)
    {
        if (CampaignPhase != 8 || Campaign is not { } campaign || World.PlayerOf(client) is not { } player) { return false; }
        var choices = campaign.Characters(campaign.LastChallenge);
        if (choices.Count == 0) { return false; }
        var index = choices.ToList().FindIndex(c => c.Equals(campaign.PlayerCharacter(player.Slot), StringComparison.OrdinalIgnoreCase));
        return SelectCampaignCharacter(client, choices[(index + direction + choices.Count) % choices.Count]);
    }

    private void SkipCampaignEquipment()
    {
        if (Campaign is not { } campaign || CampaignPhase != 8 || _campaignSaveError.Length > 0) { return; }
        var threshold = KeyFlags.Number(campaign.Definition.Campaign(campaign.Name)?.GetValue("EQUIPAFTERCHALLENGE") ?? "0");
        if (KeyFlags.Number(_mission?.GetValue("NOEQUIP") ?? "0") == 0 && campaign.ChallengeCount > threshold) { return; }
        foreach (var record in _records.Values) { record.EquipmentReady = true; }
        FinishCampaignEquipment(); PublishCampaign();
    }

    private void GrantCampaignEquipment(PlayerRecord record)
    {
        if (Campaign is not { } campaign || World.PlayerOf(record.Client) is not { } player
            || World[record.Object] is not CharacterObject character) { return; }
        character.ResetCampaignEquipment();
        if (_mission?.GetValue("NOEQUIP") is not { } flag || KeyFlags.Number(flag) == 0)
        {
            foreach (var item in Equipment.Owned(campaign, player.Slot))
            { World.Send(record.Object, new ObjectMessage(GameMessages.CampaignGiveItem, 1, Data: item.Id)); }
        }
        character.FinishCampaignEquipment();
    }

    private void CaptureCampaignEquipment()
    {
        if (Campaign is not { } campaign) { return; }
        foreach (var record in _records.Values)
        {
            if (World.PlayerOf(record.Client) is not { } player || World[record.Object] is not CharacterObject character) { continue; }
            var items = Equipment.Owned(campaign, player.Slot).ToList();
            // GC10049F75: только keepaftermission заменяет сохранённый предмет того же типа.
            // Расходуемые запасы остаются покупками из ITEMS, количество в файл не записывается.
            foreach (var rpg in character.Rpg.Inventories.SelectMany(i => i.Items).Where(i => i.Flags.HasFlag(RpgItemFlags.KeepAfterMission)))
            {
                var item = Equipment.Item(rpg.Name) ?? throw new InvalidDataException($"Неизвестный сохраняемый предмет '{rpg.Name}'.");
                items.RemoveAll(i => i.Type == item.Type);
                items.Add(item);
            }
            campaign.SetPlayerItems(player.Slot, items.Select(i => i.Id));
        }
    }

    private void PublishEquipment(Player player)
    {
        if (Campaign is not { } campaign) { return; }
        var registry = player.Registry;
        var character = campaign.PlayerCharacter(player.Slot);
        registry.Set(0, "CHARACTER", character);
        registry.Set(0, "EQUIPMENTREADY", _records.TryGetValue(player.Client, out var record) && record.EquipmentReady ? 1 : 0);
        // Remake: how many other players the phase still waits for. With none the window plays the
        // departure video as the original; with some it stays on the screen and waits.
        var waiting = 0;
        foreach (var other in _records.Values)
        {
            if (other.Client != player.Client && !other.EquipmentReady && World.PlayerOf(other.Client) is not null) { waiting++; }
        }
        registry.Set(0, "EQUIPMENTWAITING", waiting);
        registry.Set(0, "FREEGOLD", Equipment.FreeGold(campaign, player.Slot));
        var items = new RegistryNode("EQUIPMENT", "");
        var available = Equipment.Available(campaign, player.Slot);
        var owned = campaign.PlayerItems(player.Slot);
        foreach (var item in available.Concat(Equipment.Owned(campaign, player.Slot)).DistinctBy(i => i.Id, StringComparer.OrdinalIgnoreCase))
        {
            var node = new RegistryNode(item.Id, "");
            node.SetValue("NAME", item.Name); node.SetValue("DESC", item.Description);
            node.SetValue("PRICE", item.Price.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.SetValue("TYPE", item.Type.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.SetValue("QUANTITY", item.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.SetValue("ICON", item.Icon); node.SetValue("MODEL", item.Model);
            node.SetValue("OWNED", owned.Contains(item.Id, StringComparer.OrdinalIgnoreCase) ? "1" : "0");
            node.SetValue("AVAILABLE", available.Any(i => i.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase)) ? "1" : "0");
            items.Add(node);
        }
        var channel = registry.Channel(3); var index = channel.IndexOf(items.Key);
        if (index < 0) { channel.Add(items); } else { channel.SetChild(index, items); }
        registry.Touch(3);
    }
}
