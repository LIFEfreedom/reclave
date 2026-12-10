namespace Reclave.Engine.Server;

/// <summary>Who a text message goes to (CWO_SimpleMessage +24).</summary>
public enum MessageTarget : sbyte
{
    /// <summary>Every object with <see cref="SimpleMessage.Target"/> as its name.</summary>
    Name = -1,

    /// <summary>$this, or an empty target: the object that owns the record.</summary>
    This = 0,

    /// <summary>$activator: whoever set the owner off.</summary>
    Activator = 1,

    /// <summary>$game: the game object.</summary>
    Game = 2,

    /// <summary>$player: the player the script is about, the nearest to the owner for want of one.</summary>
    Player = 3,

    /// <summary>$allplayers.</summary>
    AllPlayers = 4,
}

/// <summary>
/// A text message of a level, <c>CODE;TARGET;PARAM0;STRING</c> (CWO_SimpleMessage, GameClasses.dll
/// 100261E0; analysis/gameplay/objects.md): how triggers, relays and paths talk to each other. Code 0
/// is a record that sends nothing.
/// </summary>
public sealed record SimpleMessage(int Code, string Target, MessageTarget TargetType, int Param0, string? Text)
{
    /// <summary>
    /// Parses a record (100261E0): fields split at ';' without trimming; CODE and PARAM0 read as
    /// strtoul base 0; an empty TARGET is $this; a name is taken in upper case; of '$' words only
    /// $this, $activator, $game, $player and $allplayers are known, case and all — any other is a
    /// name as written. STRING is the rest, ';' included; empty is none.
    /// </summary>
    public static SimpleMessage Parse(string value, string namePrefix = "")
    {
        var rest = value;
        var code = KeyFlags.Number(Take(ref rest));
        var target = Take(ref rest);
        var type = MessageTarget.Name;
        if (target.Length == 0)
        {
            type = MessageTarget.This;
        }
        else if (target[0] != '$')
        {
            target = namePrefix + ServerWorld.NameKey(target);
        }
        else
        {
            type = target switch
            {
                "$this" => MessageTarget.This,
                "$activator" => MessageTarget.Activator,
                "$game" => MessageTarget.Game,
                "$player" => MessageTarget.Player,
                "$allplayers" => MessageTarget.AllPlayers,
                _ => MessageTarget.Name,
            };
        }

        var param0 = KeyFlags.Number(Take(ref rest));
        return new SimpleMessage(code, target, type, param0, rest.Length == 0 ? null : rest);
    }

    /// <summary>
    /// The message the record makes (10026390): P0 is PARAM0, the data the text; an impulse carries
    /// the activator as its sender and the owner in P1, anything else the other way round.
    /// </summary>
    public ObjectMessage Build(int owner, int activator) => Code == ObjectMessages.Impulse
        ? new ObjectMessage(Code, Param0, owner, activator, Data: Text)
        : new ObjectMessage(Code, Param0, activator, owner, Data: Text);

    /// <summary>
    /// Sends the record (10026850): to the owner, the activator (a positive one; otherwise the console
    /// says it is not known), the game object, the player, every player, or every object with the
    /// name, synchronously. $player is the player nearest the owner in the original, which never had
    /// two in a campaign. With a partner the nearest is whoever walked up, so it is the character the
    /// sender keeps to (<paramref name="player"/>, a path's run), then the activator when a player
    /// plays it, and the nearest only after them (docs/decisions.md, 62).
    /// </summary>
    public void Send(ServerWorld world, int owner, int activator, int player = 0)
    {
        if (Code == 0)
        {
            return;
        }

        var message = Build(owner, activator);
        switch (TargetType)
        {
            case MessageTarget.This:
                world.Send(owner, message);
                break;
            case MessageTarget.Activator:
                if (activator > 0)
                {
                    world.Send(activator, message);
                }
                else
                {
                    world.Log?.Invoke("(CWO_SimpleMessage::SendMessage) Activator not known");
                }

                break;
            case MessageTarget.Game:
                world.Send(ServerWorld.GameObjectIndex, message);
                break;
            case MessageTarget.Player:
                if ((player > 0 ? player : PlayerFor(world, owner, activator)) is var receiver and > 0)
                {
                    world.Send(receiver, message);
                }

                break;
            case MessageTarget.AllPlayers:
                foreach (var each in world.PlayerObjects.ToList())
                {
                    if (world[each] is not null)
                    {
                        world.Send(each, message);
                    }
                }

                break;
            default:
                world.Send(Target, message);
                break;
        }
    }

    /// <summary>Whom $player means to an owner set off by <paramref name="activator"/>; 0 for nobody.</summary>
    public static int PlayerFor(ServerWorld world, int owner, int activator) =>
        world[activator] is not null && world.PlayerOfObject(activator) is not null ? activator : world.NearestPlayer(owner);

    /// <summary>
    /// Asks the receivers to register what the record will need (10026490): the record's message with
    /// no activator, wrapped in <see cref="ObjectMessages.Precache"/>. A message for the activator or the players
    /// goes to player 0's object, or else to the first character.
    /// </summary>
    public void SendPrecache(ServerWorld world, int owner)
    {
        if (Code == 0)
        {
            return;
        }

        var inner = Code == ObjectMessages.Impulse
            ? new ObjectMessage(Code, Param0, owner, -1, Data: Text)
            : new ObjectMessage(Code, Param0, -1, owner, Data: Text);
        var wrapper = new ObjectMessage(ObjectMessages.Precache, Data: inner);
        switch (TargetType)
        {
            case MessageTarget.This:
                world.Send(owner, wrapper);
                break;
            case MessageTarget.Game:
                world.Send(ServerWorld.GameObjectIndex, wrapper);
                break;
            case MessageTarget.Activator:
            case MessageTarget.Player:
            case MessageTarget.AllPlayers:
                var player = world.PlayerObjects.Count > 0 ? world.PlayerObjects[0] : 0;
                if (world[player] is not null)
                {
                    world.Send(player, wrapper);
                }
                else if (world.Objects.FirstOrDefault(obj => obj.ClassName.Equals("Character", StringComparison.OrdinalIgnoreCase)) is { } character)
                {
                    world.Send(character.Index, wrapper);
                }
                else
                {
                    world.Log?.Invoke("WARNING: Couldn't find a character to send SimpleMessages precache to instead of player");
                }

                break;
            default:
                world.Send(Target, wrapper);
                break;
        }
    }

    // The field up to the next ';' (GetStrSep); without one the rest.
    private static string Take(ref string rest)
    {
        var separator = rest.IndexOf(';', StringComparison.Ordinal);
        var field = separator < 0 ? rest : rest[..separator];
        rest = separator < 0 ? "" : rest[(separator + 1)..];
        return field;
    }
}

/// <summary>
/// Groups of text messages under key prefixes (CWO_SimpleMessageContainer, GameClasses.dll
/// 10026D70): a key belongs to the group of the lowest ID whose prefix starts it, case and all, and
/// its record goes to the end of that group — MSG_FIRE, MSG_FIRE0 and MSG_FIRE7 are one group, in
/// key order.
/// </summary>
public sealed class SimpleMessageContainer
{
    private readonly List<string?> _prefixes = [];
    private readonly List<List<SimpleMessage>> _groups = [];

    /// <summary>Gives an ID its key prefix; an ID has one.</summary>
    public void Register(int id, string prefix)
    {
        while (_prefixes.Count <= id)
        {
            _prefixes.Add(null);
            _groups.Add([]);
        }

        if (_prefixes[id] is not null)
        {
            throw new InvalidOperationException("CWO_SimpleMessageContainer::Register: ID already defined");
        }

        _prefixes[id] = prefix;
    }

    /// <summary>The records of a group.</summary>
    public IReadOnlyList<SimpleMessage> this[int id] => id >= 0 && id < _groups.Count ? _groups[id] : [];

    /// <summary>Takes a key whose name starts with a registered prefix; false for any other key (10026AB0).</summary>
    public bool Parse(string key, string value, string namePrefix = "")
    {
        for (var id = 0; id < _prefixes.Count; id++)
        {
            if (_prefixes[id] is { Length: > 0 } prefix && key.StartsWith(prefix, StringComparison.Ordinal))
            {
                _groups[id].Add(SimpleMessage.Parse(value, namePrefix));
                return true;
            }
        }

        return false;
    }

    /// <summary>Sends every record of a group in order (10026CA0).</summary>
    public void Send(int id, ServerWorld world, int owner, int activator)
    {
        foreach (var message in this[id])
        {
            message.Send(world, owner, activator);
        }
    }

    /// <summary>Precaches every record (10026730).</summary>
    public void SendPrecache(ServerWorld world, int owner)
    {
        foreach (var group in _groups)
        {
            foreach (var message in group)
            {
                message.SendPrecache(world, owner);
            }
        }
    }
}
