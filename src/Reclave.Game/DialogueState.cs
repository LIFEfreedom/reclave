using Reclave.Engine;

namespace Reclave.Game;

/// <summary>Текст сценарного говорящего объекта RPG: GC:10162CF0/101630B0.</summary>
[Replicated]
public partial record struct DialogueState
{
    public ushort Dialogue;
    public int SubtitleLine;
    public int SubtitleTick;
}
