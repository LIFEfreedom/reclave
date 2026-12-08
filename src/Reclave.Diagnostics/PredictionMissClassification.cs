using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Game.Characters;
using Reclave.Game.Client;

namespace Reclave.Diagnostics;

internal enum PredictionMissKind { Impact, Combat, PlayerContact, NpcContact, Unclassified }

/// <summary>Род для отчёта и независимое прежнее объяснение для допуска 5.5.</summary>
internal readonly record struct PredictionMissClassification(PredictionMissKind Kind, bool LegacyExplained)
{
    public static bool Fighting(ClientWorld world, ControlButtons buttons) =>
        (buttons & (ControlButtons.Attack | ControlButtons.Attack2)) != 0
        || world[world.PlayerObject] is { } own && (own.Core.Flags & CharacterFlags.Waiting) != 0;

    public static PredictionMissClassification Classify(ClientWorld world, in PredictionCheck check, bool fighting, float touching)
    {
        var previous = fighting ? PredictionMissKind.Combat : Contact(world, check.Position, touching);
        return new(CharacterClient.IsServerImpactMiss(check) ? PredictionMissKind.Impact : previous,
            previous is PredictionMissKind.Combat or PredictionMissKind.PlayerContact);
    }

    private static PredictionMissKind Contact(ClientWorld world, Vector3 position, float touching)
    {
        var npc = false;
        var ownNumber = world[world.PlayerObject] is { Class: CharacterClient } own
            ? MemoryMarshal.Read<CharacterState>(own.State).PlayerNumber : -1;
        foreach (var obj in world.Objects)
        {
            if (obj.Index == world.PlayerObject || obj.Class is not CharacterClient
                || Vector3.Distance(obj.WorldMatrix.Translation, position) >= touching) { continue; }
            var playerNumber = MemoryMarshal.Read<CharacterState>(obj.State).PlayerNumber;
            if (playerNumber >= 0)
            {
                if (playerNumber != ownNumber) { return PredictionMissKind.PlayerContact; }
                continue;
            }
            npc = true;
        }
        return npc ? PredictionMissKind.NpcContact : PredictionMissKind.Unclassified;
    }
}
