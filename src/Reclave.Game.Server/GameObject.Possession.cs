using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server.AI;

namespace Reclave.Game.Server;

public sealed partial class GameObject
{
    private readonly Dictionary<int, (Player Player, ObjectReference Source, ObjectReference Target)> _possessions = [];

    public void WritePossessionDiagnostics(BinaryWriter writer)
    {
        writer.Write(_cutsceneSkipSource.Index); writer.Write(_cutsceneSkipSource.Generation);
        writer.Write(_records.Count);
        foreach (var (client, record) in _records.OrderBy(p => p.Key))
        {
            writer.Write(client); writer.Write(record.Object); writer.Write(record.PreviousHost.Index); writer.Write(record.PreviousHost.Generation);
            writer.Write(record.RespawnRequested);
            writer.Write(record.Character); writer.Write(record.EquipmentReady); writer.Write(record.EquipmentWaitStart);
            writer.Write(record.Loadout?.ToString() ?? "");
            writer.Write(record.Checkpoint.Index); writer.Write(record.Checkpoint.Generation);
        }
        writer.Write(_possessions.Count);
        foreach (var (client, pending) in _possessions.OrderBy(p => p.Key))
        {
            writer.Write(client); writer.Write(pending.Player.Slot);
            writer.Write(pending.Source.Index); writer.Write(pending.Source.Generation);
            writer.Write(pending.Target.Index); writer.Write(pending.Target.Generation);
        }
        writer.Write(Campaign is not null);
        if (Campaign is { } campaign)
        {
            var state = CampaignSave.Encode(campaign.SaveState()); writer.Write(state.Length); writer.Write(state);
            writer.Write(CampaignPhase); writer.Write(_campaignCutsceneStart); writer.Write(_campaignCutsceneEnd);
            writer.Write(_campaignSaveError); writer.Write(campaign.QuitToMenu); writer.Write(LevelResultReason);
            writer.Write(_campaignResultTick); writer.Write(_campaignSpecialAwards); writer.Write(_cutsceneReturn);
            writer.Write(_mission?.Key ?? ""); writer.Write(_campaignCutscene?.Key ?? ""); writer.Write(_campaignMusic);
            writer.Write(_campaignResultCamera.HasValue);
            if (_campaignResultCamera is { } camera)
            {
                writer.Write(camera.M11); writer.Write(camera.M12); writer.Write(camera.M13); writer.Write(camera.M14);
                writer.Write(camera.M21); writer.Write(camera.M22); writer.Write(camera.M23); writer.Write(camera.M24);
                writer.Write(camera.M31); writer.Write(camera.M32); writer.Write(camera.M33); writer.Write(camera.M34);
                writer.Write(camera.M41); writer.Write(camera.M42); writer.Write(camera.M43); writer.Write(camera.M44);
            }
            writer.Write(_campaignCutscenes.Count); foreach (var cutscene in _campaignCutscenes) { writer.Write(cutscene); }
        }
    }

    private bool RequestPossession(in ObjectMessage message)
    {
        if (World.PlayerOfObject(message.Sender) is not { Client: >= 0 } player || player.Slot != message.Param0
            || !_records.TryGetValue(player.Client, out var record) || record.Object != player.Object
            || _possessions.ContainsKey(player.Client) || World[message.Sender] is not CharacterObject source || !AiWorld.Valid(source)) { return false; }
        var target = message.Data is string name
            ? name.Equals("$previoushost", StringComparison.OrdinalIgnoreCase) ? World[World.Resolve(record.PreviousHost)] : World.FindRandom(name)
            : World[message.Param1];
        if (target is not CharacterObject character || character == source || !PossessionTarget(character)) { return false; }
        var reference = World.Reference(character.Index);
        if (_possessions.Values.Any(p => p.Target == reference)) { return false; }
        _possessions.Add(player.Client, (player, World.Reference(source.Index), reference));
        return true;
    }

    private bool PossessionTarget(CharacterObject character) => AiWorld.Valid(character) && character.PlayerNumber < 0
        && World.PlayerOfObject(character.Index) is null && World.Templates.Find(character.TemplateName) is not null;

    // GC:100509B0: отложенный SwitchChar; шаблон цели, новое тело, прежнее тело под ИИ, перенос золота.
    private void RefreshPossessions()
    {
        foreach (var (client, pending) in _possessions.ToArray())
        {
            _possessions.Remove(client);
            var player = pending.Player;
            if (!ReferenceEquals(World.PlayerOf(client), player) || !_records.TryGetValue(client, out var record)
                || player.Object != World.Resolve(pending.Source) || record.Object != player.Object
                || World[player.Object] is not CharacterObject source || !AiWorld.Valid(source)
                || World[World.Resolve(pending.Target)] is not CharacterObject target || !PossessionTarget(target)) { continue; }
            var keys = new RegistryNode(target.TemplateName, "");
            keys.SetValue("CLASSNAME", target.TemplateName);
            // Создание с WaitSpawn позволяет проверить новый объект до удаления цели и передачи слота.
            keys.SetValue("FLAGS", (World.Templates.Evaluate(keys).GetValue("FLAGS") ?? "") + "+WaitSpawn");
            if (target.Name is not null) { keys.SetValue("TARGETNAME", target.Name); }
            // Уровень может задавать сценарий смерти, отсутствующий в шаблоне копии.
            foreach (var key in target.Ai.Keys.Where(k => k.Key.StartsWith("AI_EVENT_ON_DIE", StringComparison.OrdinalIgnoreCase)))
            { keys.SetValue(key.Key, key.Value); }
            var world = World.WorldNumber;
            keys = ObjectPlacement.WithMatrix(keys, World.WorldMatrix(target.Index));
            var index = World.Create(keys, parameters: [player.Slot]);
            if (world != World.WorldNumber) { return; }
            if (World[index] is not CharacterObject { IsWaitingToSpawn: true } body
                || World.Resolve(pending.Source) != source.Index || World.Resolve(pending.Target) != target.Index
                || !ReferenceEquals(World.PlayerOf(client), player) || player.Object != source.Index
                || !AiWorld.Valid(source) || !PossessionTarget(target))
            { if (index > 0) { World.Destroy(index); } continue; }
            World.Send(source.Index, new ObjectMessage(GameMessages.AiControl, 1));
            player.SetFlagsOf(source.Index, player.FlagsOf(source.Index) & ~OwnFlags);
            target.RetireForPossession();
            World.SetPlayerObject(player.Slot, body.Index);
            record.Object = body.Index;
            record.PreviousHost = pending.Source;
            record.RespawnRequested = false;
            player.SetFlagsOf(body.Index, OwnFlags);
            player.Queue.Clear();
            World.Send(body.Index, new ObjectMessage(GameMessages.WaitSpawn));
            World.Send(body.Index, new ObjectMessage(GameMessages.AiControl));
            // Decision 27: in a campaign the gold is the party's - nothing moves
            // with the body. Outside a campaign the purse travels as before.
            if (Campaign is null) { World.Send(body.Index, new ObjectMessage(GameMessages.AddCoins, source.Coins)); }
            if (_cutsceneEnd > World.Tick && (_cutsceneClient < 0 || _cutsceneClient == client)
                && World.Resolve(_cutsceneCamera) is var camera and > 0) { SetCutscene(player, camera); }
        }
    }
}
