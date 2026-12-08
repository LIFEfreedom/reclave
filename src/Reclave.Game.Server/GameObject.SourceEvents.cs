using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

public sealed partial class GameObject
{
    protected override void OnSpawnWorld()
    {
        base.OnSpawnWorld();
        if (!World.WorldName.Equals("Ark_Moor_D", StringComparison.OrdinalIgnoreCase)) { return; }

        // Р15 (#91): во второй паре balon_e23/e2a3 сохранились оба таймера:
        // через 2.3с после обнаружения врага — 0x111,0 своему NPC. У первой
        // пары те же события, но определения таймеров в уровне отсутствуют.
        RestoreTimer("balon_e2", "balon_e2s");
        RestoreTimer("balon_e2a", "balon_e2sa");

        void RestoreTimer(string owner, string target)
        {
            if (World.FindAll(target).Count != 0
                || World.FindAll(owner) is not [CharacterObject character]
                || character.Ai.Text("AI_EVENT_ON_ENEMY_SPOTTED") != $"0x110;{target};1;") { return; }
            var keys = new RegistryNode("", "");
            keys.SetValue("CLASSNAME", "engine_path");
            keys.SetValue("TARGETNAME", target);
            keys.SetValue("TIMEDMESSAGE0", $"2.3;0x111;{owner};0;");
            World.Create(ObjectPlacement.WithMatrix(keys, World.WorldMatrix(character.Index)));
        }
    }
}
