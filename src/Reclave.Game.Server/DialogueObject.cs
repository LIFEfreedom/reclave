using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server;

/// <summary>Сценарные реплики CWObject_RPG; интерактивный диалог 0x2005 относится к этапу 6.</summary>
public sealed class DialogueObject : ServerObject<DialogueState>
{
    public DialogueObject() => State.SubtitleLine = -1;

    /// <summary>GC10162CF0: необязательный серверный объект из RPGOBJECT; сценарный DIALOGUE его не создаёт.</summary>
    public RpgObject? Rpg { get; private set; }

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(Rpg is not null);
        Rpg?.WriteSimulationState(writer);
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "RPGOBJECT")
        { Rpg = new RpgFactory(World.Files.RpgTemplates, World.Log).Create(node); return true; }
        if (key != "DIALOGUE") { return base.OnEvalKey(key, node); }
        State.Dialogue = node.Value.Length == 0 ? (ushort)0 : (ushort)World.Resources.GetOrAdd("DLG:" + node.Value);
        return true;
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == GameMessages.RpgQuery)
        {
            if (message.Data is not System.Runtime.CompilerServices.StrongBox<RpgObject?> rpg) { return 0; }
            rpg.Value = Rpg;
            return Rpg is null ? 0 : 1;
        }
        if (message.Code != GameMessages.CharacterSound) { return base.OnMessage(message); }
        var name = ResourceNames.Rest(World.Resources.NameOf(State.Dialogue));
        var item = State.Dialogue == 0 ? null : World.Files.GetDialogue(name)?.Find(message.Param0);
        if (item is null)
        {
            World.Log?.Invoke($"Dialogue {name}: отсутствует пункт {message.Param0} (объект {Index}).");
            return 0;
        }
        // GC:101629E0: RPG играет звук в точке на канале 0; голос персонажа 0x23 здесь не используется.
        if (item.Sound.Length > 0) { World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(item.Sound)); }
        if (item.Text.Length > 0) { State.SubtitleLine = message.Param0; State.SubtitleTick = World.Tick; }
        return 1;
    }
}
