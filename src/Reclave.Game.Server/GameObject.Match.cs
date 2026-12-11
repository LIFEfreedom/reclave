using System.Globalization;
using Reclave.Engine;
using Reclave.Engine.Server;

namespace Reclave.Game.Server;

/// <summary>
/// The game object of the network modes: the classes P3DM and P3TeamDM hand their slots to
/// <see cref="MatchRules"/> (multiplayer.md §Режимы игры); the campaign's GameCampaign has none and
/// goes its own way.
/// </summary>
public sealed partial class GameObject
{
    /// <summary>The rules of the mode; null for the campaign.</summary>
    internal MatchRules? Match { get; private set; }

    internal Dictionary<int, PlayerRecord> RecordTable => _records;

    /// <summary>The match state of a mode, null for the campaign.</summary>
    public MatchState? MatchState => Match?.State;

    protected override void OnCreate()
    {
        base.OnCreate();
        Match = MatchRules.For(this, ClassName);
        if (Match is not null) { State.GameMode = 2; }
    }

    protected override void OnFinishEvalKeys()
    {
        base.OnFinishEvalKeys();
        Match?.FinishKeys();
    }

    /// <summary>The record whose client plays the object, or null.</summary>
    private int CampOf(int index) => World[index] is CharacterObject character ? character.Camp.Index : index;

    /// <summary>
    /// ReviewV9 G9-1: whether the match counts two characters' sides as one side or one team — the
    /// summoner's team-mates are no prey for its companion.
    /// </summary>
    internal bool MatchAllies(CharacterObject a, CharacterObject b) =>
        Match is { } match && RecordOfObject(a.Camp.Index) is { } first && RecordOfObject(b.Camp.Index) is { } second && match.Allies(first, second);

    internal PlayerRecord? RecordOfObject(int index) =>
        World.PlayerOfObject(index) is { Client: >= 0 } player && _records.TryGetValue(player.Client, out var record) ? record : null;

    // The messages of the modes (CWObject_P3::OnMessage 10058E40); null passes one to the game object.
    private int? MatchMessage(MatchRules match, in ObjectMessage message)
    {
        switch (message.Code)
        {
            case ObjectMessages.ClientConnected: match.Connected(message.Param0); return 1;
            case ObjectMessages.ClientLeft: _possessions.Remove(message.Param0); match.Left(message.Param0); return 1;
            case ObjectMessages.ClientVariables: match.Variables(message.Param0); return 1;
            case ObjectMessages.ClientEntered: match.Entered(message.Param0); return 1;
            case ObjectMessages.Chat when message.Data is string text:
                if (_records.TryGetValue(message.Param0, out var speaker)) { match.Chat(speaker, message.Param1 != 0, text); }
                return 1;
            case ObjectMessages.ClientGameCommand when message.Data is string command:
                return match.Command(message.Param0, command) ? 1 : 0;
            case GameMessages.CharacterKilled:
                // A companion kills for its summoner, as it hits for it.
                match.Killed(RecordOfSlot(message.Param0), message.Sender > 0 ? RecordOfObject(CampOf(message.Sender)) : null);
                return 1;
            case GameMessages.DamageFilter:
                // ReviewV9 G9-1: a companion hits for its summoner, so FRIENDLYFIRE spares the summoner's team.
                return match.FilterDamage(message.Param1 > 0 ? RecordOfObject(CampOf(message.Param1)) : null, RecordOfObject(message.Sender), message.Param0);
            case GameMessages.RespawnRequest:
                // 0x12F: the record asks to appear; the game's tick brings it (slot 69).
                foreach (var record in _records.Values)
                { if (World.PlayerOf(record.Client) is { } player && player.Slot == message.Param0) { record.RespawnRequested = true; } }
                return 1;
            case 0x128:
                // Slot 94 (10051B40): outside the campaign a level's result just ends the round.
                match.EndRound();
                return 0;
            case 133:
                return (int)match.State;
            case ObjectMessages.WorldClosing:
                _possessions.Clear();
                AI.AiWorld.Of(World).Reset();
                foreach (var record in _records.Values) { record.Object = 0; record.Entered = false; }
                return 1;
            case ObjectMessages.WorldLoaded:
                State.GameMode = 2;
                return 1;
            default:
                return null;
        }
    }

    private PlayerRecord? RecordOfSlot(int slot) =>
        slot < 0 ? null : _records.Values.FirstOrDefault(record => World.PlayerOf(record.Client)?.Slot == slot);

    // The game's tick of a mode (slot 27): the match, then each record (slot 69); a blow held for a
    // player's block lands on time (decisions.md, «Выбрано пользователем» 20).
    private void RefreshMatch(MatchRules match)
    {
        if (World.RequestedWorld is not null) { return; }
        foreach (var record in _records.Values.ToList())
        { if (World[record.Object] is CharacterObject character) { character.SettleHeldBlows(); } }
        match.Refresh();
        match.Publish();
    }

    private ArenaLoadouts? _loadouts;
    private bool _loadoutsRead;

    /// <summary>The arena's characters and items (decisions.md 44); null when the install has no Campaign.xrg.</summary>
    internal ArenaLoadouts? Loadouts
    {
        get
        {
            if (_loadoutsRead) { return _loadouts; }
            _loadoutsRead = true;
            try
            {
                if (World.Files.FindFile(@"Registry\Campaign.xrg") is { } path)
                { _loadouts = new ArenaLoadouts(CampaignDefinition.Load(path), World.Templates, World.Files.RpgTemplates); }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            { World.Log?.Invoke("(CWObject_P3) The arena's characters are not available: " + e.Message); }
            return _loadouts;
        }
    }

    /// <summary>
    /// A hero of the arena drops its template's items and takes the chosen ones, as the campaign's
    /// equipment does (decisions.md 44).
    /// </summary>
    internal void GrantArenaEquipment(PlayerRecord record, ArenaChoice choice)
    {
        if (World[record.Object] is not CharacterObject character) { return; }
        character.ResetCampaignEquipment();
        foreach (var item in Loadouts?.Grants(choice) ?? [])
        { World.Send(record.Object, new ObjectMessage(GameMessages.CampaignGiveItem, 1, Data: item)); }
        character.FinishCampaignEquipment();
    }

    /// <summary>The MODEL a client asked for if a player may play it, else <see cref="DefaultCharacter"/>.</summary>
    internal string PlayableModel(int client, string? model)
    {
        if (string.IsNullOrEmpty(model)) { return DefaultCharacter; }
        if (Playable(model)) { return model; }
        World.Log?.Invoke($"(CWObject_Game) Client {client.ToString(CultureInfo.InvariantCulture)} asked to play '{model}', which is no player's character: {DefaultCharacter}.");
        return DefaultCharacter;
    }
}
