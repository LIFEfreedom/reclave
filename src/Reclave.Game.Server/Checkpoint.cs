using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>Одна жизнь за золото; активация для всех героев, GC:1006E490/600/760/8E0.</summary>
public sealed class CheckpointObject : TriggerObject
{
    private readonly Dictionary<string, List<SimpleMessage>> _messages = new(StringComparer.Ordinal);
    private ushort _dialogue;
    // The sender of the impulse 1 that came during the delay after a revival; -1 when none waits.
    private int _waitingSender = -1;
    public int Cost { get; private set; } = 50;
    public int ReactiveDelay { get; private set; } = 60;
    public bool IsActive { get; private set; }
    public int ReactiveTick { get; private set; } = -1;

    protected override void OnCreate()
    {
        base.OnCreate();
        _dialogue = (ushort)World.Resources.GetOrAdd("DLG:checkpoint");
        if (World[ServerWorld.GameObjectIndex] is GameObject { Campaign.Difficulty: 0 }) { Cost = 0; }
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "COST") { if (Cost != 0) { Cost = Math.Max(0, KeyFlags.Number(node.Value)); } return true; }
        if (key == "REACTIVEDELAY") { ReactiveDelay = Math.Max(0, KeyFlags.Ticks(node.Value)); return true; }
        foreach (var name in new[] { "MSG_ACTIVATE", "MSG_DEACTIVATE", "MSG_NOGOLD", "MSG_SPAWN" })
        {
            if (!key.StartsWith(name, StringComparison.Ordinal)) { continue; }
            if (!_messages.TryGetValue(name, out var messages)) { _messages.Add(name, messages = []); }
            messages.Add(SimpleMessage.Parse(node.Value, World.NamePrefix)); return true;
        }
        return base.OnEvalKey(key, node);
    }

    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        foreach (var message in _messages.Values.SelectMany(messages => messages)) { message.SendPrecache(World, Index); }
    }

    protected override void Trigger(int activator)
    {
        if (IsActive || World.Tick <= ReactiveTick || World[activator] is not CharacterObject { IsDead: false } character
            || World.PlayerOfObject(activator) is null || World[ServerWorld.GameObjectIndex] is not GameObject { CampaignPhase: 2 } game) { return; }
        if (character.Coins < Cost) { Send("MSG_NOGOLD", activator); Notify(activator, 3); return; }
        Send("MSG_ACTIVATE", activator);
        game.ActivateCheckpoint(this);
        foreach (var record in game.Records.Values) { if (record.Object > 0) { Notify(record.Object, 2); } }
        foreach (var other in World.Objects.OfType<CheckpointObject>().Where(other => other != this).ToArray())
        { World.Send(other.Index, new ObjectMessage(ObjectMessages.Impulse, 0, Sender: activator)); }
        IsActive = true;
    }

    // Coop (ReviewV4 W4-2, решение (в)) + decision 27: the gate reads the party's
    // shared gold (it used to sum the heroes' purses); the order of players does
    // not matter. Сообщение и отправитель для прочих чекпоинтов — как у оригинала
    // при отправителе 0: один раз первому живому. Цену при возрождении герой платит
    // из общего золота.
    private void TriggerParty()
    {
        if (IsActive || World.Tick <= ReactiveTick || World[ServerWorld.GameObjectIndex] is not GameObject { CampaignPhase: 2 } game) { return; }
        var party = game.Records.Values.OrderBy(record => record.Client)
            .Select(record => World[record.Object]).OfType<CharacterObject>().Where(character => !character.IsDead).ToList();
        if (party.Count == 0) { return; }
        // Decision 27: one shared purse - a debt in it does not shrink below zero
        // for the gate, so the scripted gate agrees with a solvent hero's touch.
        if (Math.Max(0, game.PartyCoins) < Cost) { Send("MSG_NOGOLD", party[0].Index); Notify(party[0].Index, 3); return; }
        Send("MSG_ACTIVATE", party[0].Index);
        game.ActivateCheckpoint(this);
        foreach (var record in game.Records.Values) { if (record.Object > 0) { Notify(record.Object, 2); } }
        foreach (var other in World.Objects.OfType<CheckpointObject>().Where(other => other != this).ToArray())
        { World.Send(other.Index, new ObjectMessage(ObjectMessages.Impulse, 0, Sender: party[0].Index)); }
        IsActive = true;
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == ObjectMessages.Impulse)
        {
            if (message.Param0 == 1)
            {
                // Coop (decisions.md 68): the level opens a spent checkpoint again by one impulse, 3.1 s after
                // the first revival; a second one in the meantime prolongs the delay, so the impulse waits.
                if (!IsActive && World.Tick <= ReactiveTick && message.Sender >= 0)
                { _waitingSender = message.Sender; Core.Flags &= ~ObjectFlags.NoRefresh; }
                else { Open(message.Sender); }
                return 1;
            }
            _waitingSender = -1;
            if (IsActive) { Send("MSG_DEACTIVATE", ResolveDeactivator(message.Sender)); IsActive = false; }
            return 1;
        }
        if (message.Code == 0x13C)
        {
            Send("MSG_SPAWN", message.Sender);
            if (Cost != 0) { Notify(message.Sender, 1); }
            IsActive = false; ReactiveTick = World.Tick + ReactiveDelay;
            return 1;
        }
        return base.OnMessage(message);
    }

    private void Open(int sender)
    {
        if (sender > 0) { Trigger(sender); }
        // ReviewV4 W4-4: Sender -1 (дефолт/не задан) — no-op, как у оригинала.
        else if (sender == 0) { TriggerParty(); }
    }

    protected override void OnRefresh()
    {
        base.OnRefresh();
        if (_waitingSender < 0) { return; }
        if (World.Tick <= ReactiveTick) { Core.Flags &= ~ObjectFlags.NoRefresh; return; }
        var sender = _waitingSender;
        _waitingSender = -1;
        Open(sender);
    }

    // ReviewV5 #262 (W5-5): the original checkpoint handler (1006E760) turns a 0 sender
    // into player 0, so $activator in MSG_DEACTIVATE stays known; passing 0 through drops
    // the scripted record as "Activator not known".
    private int ResolveDeactivator(int sender)
    {
        if (sender != 0 || World[ServerWorld.GameObjectIndex] is not GameObject game) { return sender; }
        return game.Records.Values.OrderBy(record => record.Client).Select(record => record.Object).FirstOrDefault();
    }

    private void Send(string name, int activator)
    { if (_messages.TryGetValue(name, out var messages)) { foreach (var message in messages) { message.Send(World, Index, activator); } } }

    private void Notify(int character, int line) => World.Send(character,
        new ObjectMessage(GameMessages.HudText, _dialogue, line, Data: Cost));

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(Cost); writer.Write(ReactiveDelay); writer.Write(IsActive); writer.Write(ReactiveTick); writer.Write(_dialogue);
        writer.Write(_waitingSender);
    }
}
