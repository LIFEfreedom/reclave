using Reclave.Engine.Server;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;

namespace Reclave.Diagnostics;

/// <summary>Принадлежность эффекта стенду сохраняется после удаления тела стрелка.</summary>
internal sealed class StandEffects
{
    private readonly HashSet<RpgChar> _characters = [];
    private readonly HashSet<ObjectReference> _owners = [];

    public void Add(CharacterObject actor)
    {
        _characters.Add(actor.Rpg);
        _owners.Add(new ObjectReference(actor.Index, actor.Generation));
    }

    public bool Owns(ExtModelObject effect) =>
        effect.Passport?.Character is { } character && _characters.Contains(character)
        || _owners.Contains(effect.OwnerReference);
}
