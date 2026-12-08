namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private void UpdateIntensity()
    {
        // GC:100A7CB0: только существующие записи памяти.
        Owner.State.BattleIntensity = (byte)(Owner.PlayerNumber >= 0 && Knowledge.Entries
            .Select(e => Resolve(e.Target)).OfType<CharacterObject>()
            .Any(c => Knowledge.Enemy(c) && Knowledge.SpotsUs(c)) ? 255 : 0);
    }
}
