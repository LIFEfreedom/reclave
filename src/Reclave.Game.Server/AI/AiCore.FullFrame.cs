using System.Text.Json;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    /// <summary>Выравнивание стартовой фазы только до первого Refresh и при подключённом диагностическом генераторе.</summary>
    public void AlignDiagnosticTick(int tick)
    {
        if (World.DiagnosticRandomFraction is null || _initialized) { throw new InvalidOperationException("Фаза меняется только перед диагностическим окном"); }
        if (tick is < 0 or > 99) { throw new ArgumentOutOfRangeException(nameof(tick)); }
        Tick = tick;
    }

    /// <summary>Семантическое состояние для моста полного такта, без изменения устройств или генератора.</summary>
    public void WriteDiagnostics(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteNumber("aiTick", Tick); writer.WriteNumber("activation", Activation); writer.WriteNumber("lod", Lod);
        writer.WriteNumber("priority", _priority); writer.WriteNumber("cost", Cost);
        writer.WriteNumber("behaviour", (int)(_initialized ? Behaviour : AiBehaviourKind.Survive));
        writer.WriteNumber("configuredBehaviour", (int)Behaviour); writer.WriteBoolean("initialized", _initialized);
        writer.WriteNumber("combat", (int?)_combat ?? (Behaviour == AiBehaviourKind.Engage ? 72 : -1));
        writer.WriteNumber("target", Target.Index); writer.WriteNumber("engageTarget", EngageTarget.Index);
        writer.WriteNumber("forcedTarget", _forcedTarget.Index); writer.WriteNumber("maneuver", (int)Maneuver);
        writer.WriteNumber("maneuverPhase", _chargePhase); writer.WriteNumber("maneuverTimer", _chargeTimer);
        writer.WriteNumber("shotThreshold", _shotThreshold); writer.WriteNumber("patience", _patience);
        writer.WritePropertyName("rawMove"); writer.WriteStartArray();
        writer.WriteNumberValue(Devices.MoveValue.X); writer.WriteNumberValue(Devices.MoveValue.Y); writer.WriteNumberValue(Devices.MoveValue.Z); writer.WriteEndArray();
        writer.WriteNumber("pathState", PathState); writer.WriteNumber("requestState", _request?.State ?? -1); writer.WriteNumber("phase", _request?.Phase ?? -1);
        writer.WritePropertyName("goal"); writer.WriteStartArray();
        writer.WriteNumberValue(Goal.X); writer.WriteNumberValue(Goal.Y); writer.WriteNumberValue(Goal.Z); writer.WriteEndArray();
        writer.WriteNumber("weaponClass", Weapon is null ? -1 : (int)Weapon.Class);
        writer.WriteBoolean("scripted", ScriptBusy);
        writer.WritePropertyName("orders"); writer.WriteStartArray();
        foreach (var order in _orders) { writer.WriteNumberValue(order); }
        writer.WriteEndArray();
        writer.WritePropertyName("knowledge"); writer.WriteStartArray();
        foreach (var entry in Knowledge.Entries.OrderBy(e => e.Target.Index))
        {
            writer.WriteStartObject(); writer.WriteNumber("target", entry.Target.Index); writer.WriteNumber("generation", entry.Target.Generation);
            writer.WriteNumber("flags", (ushort)entry.Flags); writer.WriteNumber("checked", (ushort)entry.Checked);
            writer.WriteNumber("pending", (ushort)entry.Pending); writer.WriteBoolean("pendingValue", entry.PendingValue); writer.WriteNumber("period", entry.Period);
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
    }
}
