using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private static readonly ImmutableArray<string> RuntimeKeys = ["AI_RANK", "AI_AWARENESS", "AI_SIGHTRANGE", "AI_FOV", "AI_SIGHT",
        "AI_HEARING", "AI_REASONING", "AI_SKILL", "AI_REACTION", "AI_ACTIVATIONRANGE", "AI_DEFAULTHEADING", "AI_HITRATIO", "AI_HEARINGRANGE", "AI_IDLESPEED"];
    private static readonly ImmutableArray<AiManeuver> ForcedManeuvers = [AiManeuver.Charge, AiManeuver.Flank, AiManeuver.Riposte, AiManeuver.Dodge, AiManeuver.Shield, AiManeuver.Wait];
    private bool DispatchImpulse(in ObjectMessage message)
    {
        _scriptSender = World.Reference(message.Sender); _scriptActivator = World.Reference(message.Param1);
        var text = message.Data as string; var number = text is null ? 0 : ObjectPlacement.ParseFloat(text);
        var code = message.Param0;
        if (code is >= 41 and <= 54)
        {
            Config.Evaluate(RuntimeKeys[code - 41], text ?? "0");
            if (code == 51) { _heading = number / 360f; }
            return true;
        }
        if (code is >= 64 and <= 74)
        {
            ClearScript(); SetBehaviour((AiBehaviourKind)code, text); Wake(); return true;
        }
        if (code == 75 && WraithCore)
        { ClearScript(); SetBehaviour(AiBehaviourKind.Wraith, text); Wake(); return true; }
        if (code == 79 && FlyerCore)
        { ClearScript(); SetBehaviour(AiBehaviourKind.Dragon, text); Wake(); return true; }
        if (code == 78 && DurzuCore)
        { ClearScript(); SetBehaviour(AiBehaviourKind.Durzu, text); Wake(); return true; }
        if (code == 77 && VatarCore)
        { ClearScript(); SetBehaviour(AiBehaviourKind.Vatar, text); Wake(); return true; }
        if (code == 76 && ZuranaCore)
        { ClearScript(); SetBehaviour(AiBehaviourKind.Zurana, text); Wake(); return true; }
        if (code == 120 && ZuranaCore) { return ZuranaCommand(text); }
        if (code == 120 && VatarCore) { return VatarCommand(text); }
        if (code == 120 && FlyerCore) { return DragonCommand(text); }
        if (code is >= 96 and <= 100) { SetPersonality((AiPersonalityKind)code); return true; }
        if (code is >= 112 and <= 117)
        {
            _maneuverTarget = ObjectTarget(text, static o => o is CharacterObject c && AiWorld.Valid(c));
            _forcedManeuver = _maneuverTarget.Index < 0 ? -1 : (int)ForcedManeuvers[code - 112]; return true;
        }
        switch (code)
        {
            case 0: ClearScript(); Wake(); return true;
            case 1 or 3 or 8 or 9 or 16:
                StartScriptFollow(_scriptSender, code switch { 1 => 0, 3 => 1, 8 => 2, 9 => 5, _ => 8 }); return true;
            case 2: ClearScript(); PauseScript(); return true;
            case 4: Owner.AiDeathAnimation(text ?? ""); return true;
            case 5 or 6:
                if (_scriptAnimation >= 0) { Owner.AiStopScriptAnimation(_scriptAnimationFullBody); }
                _scriptAnimationFullBody = code == 6;
                _scriptAnimation = AnimationReferences.Parse(World.Resources, text ?? "");
                if (_scriptAnimation < 0) { _scriptAnimationUntil = 0; return true; }
                var duration = World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterAnimation, _scriptAnimation, code == 6 ? 1 : 0));
                _scriptAnimationUntil = World.Tick + duration; if (duration <= 0) { _scriptAnimation = -1; } return true;
            case 7:
                if (number < 0) { World.Send(Owner.Index, new ObjectMessage(GameMessages.Heal, (int)-number)); }
                else { World.Send(Owner.Index, new ObjectMessage(GameMessages.Damage, Sender: -1, Data: new DamageInfo((ushort)Math.Clamp(number, 0, ushort.MaxValue), DamageType.None))); }
                return true;
            case 10: World.PlaySound(Knowledge.Eye(Owner), World.SoundNumber(text)); return true;
            case 11 or 12 or 13:
                foreach (var target in RelationTargets(text)) { Knowledge.SetRelation(target, code == 11 ? -1 : code == 12 ? 1 : 0); }
                return true;
            case 14:
                // GC:100AD750: the X axis of the sender's world matrix ($this; the owner for its own events),
                // pitch included, normalised, times N; no sender, no push. The look dropped the pitch the
                // lava gnomes' ANGLES give their jump out of the lava (Outland_Wastes).
                if (World.Resolve(_scriptSender) is var pusher and >= 0)
                {
                    var axis = World.WorldMatrix(pusher); var forward = new Vector3(axis.M11, axis.M12, axis.M13);
                    if (forward.LengthSquared() > 0) { World.Physics.SetVelocity(Owner.Index, Vector3.Normalize(forward) * number); }
                }
                return true;
            case 15: World.Send(Owner.Index, new ObjectMessage(GameMessages.Ghost, number == 1 ? 1 : 0)); return true;
            case 17:
                var leader = ObjectTarget(text);
                if (leader.Index < 0) { PauseScript(); } else { StartScriptFollow(leader, 0); }
                return true;
            case 20: _scriptMove = ObjectPlacement.ParseVector(text ?? ""); _orders[1] = 1; return true;
            case 21: _scriptLook = ObjectPlacement.ParseVector(text ?? ""); _orders[0] = 2; return true;
            case 22: Devices.ToggleStance(); return true;
            case 23: _orders[2] = 4; return true;
            case 24: _scriptWeapon = (int)number; _orders[3] = 5; return true;
            case 25: _scriptItem = text ?? "0"; _orders[4] = 6; return true;
            case 26 or 27:
                var slot = code == 26 ? 3 : 4; _orders[slot] = slot + 4;
                _orderUntil[slot] = World.Tick + Math.Max(1, (int)(number * TickTime.PerSecond)); return true;
            case 33 or 34:
                ApplyScriptItem(code - 33, (int)(number * TickTime.PerSecond)); return true;
            case 28:
                var moveTarget = ObjectTarget(text); var index = World.Resolve(moveTarget);
                if (index < 0) { PauseScript(); }
                else { _scriptPoint = Snap(World.WorldMatrix(index).Translation, 10, 1); _orders[1] = _scriptPoint == Invalid ? 1 : 9; _scriptMove = Vector3.Zero; ResetPath(); }
                return true;
            case 29 or 30 or 31 or 32:
                _orderTargets[0] = ObjectTarget(text); _orders[0] = _orderTargets[0].Index < 0 ? 0 : code switch { 29 => 10, 30 => 11, 31 => 12, _ => 13 };
                if (code == 31) { _orders[3] = _orders[0]; _orderTargets[3] = _orderTargets[0]; }
                return true;
            case 35:
                _orderTargets[0] = ObjectTarget(text); _orders[0] = _orderTargets[0].Index < 0 ? 0 : 10;
                if (World.Resolve(_orderTargets[0]) is var aimedIndex and >= 0)
                { ApplyScriptItem(0, 10, World.WorldMatrix(aimedIndex).Translation); }
                return true;
            case 36: AggressiveScript(ObjectTarget(text, static o => o is CharacterObject c && AiWorld.Valid(c))); return true;
            case 37:
                foreach (var entry in Knowledge.Entries) { entry.Set((AiFact)0x19a, false); }
                _detectedEvents.Clear(); _spottedEvents.Clear(); Target = EngageTarget = ObjectReference.None;
                _targetUpdates = 0; _pursuitPoint = Invalid; _pursuitDetour = _cautiousApproach = false; ResetPath(); return true;
            case 40: World.Send(Owner.Index, new ObjectMessage(GameMessages.SetTeam, (int)number)); return true;
            case 55: Owner.AiSetHealth((int)number); return true;
            case 110: _forceNoAttack = true; return true;
            case 111: _forceNoAttack = false; return true;
        }
        if (code is >= 75 and <= 95) { Wake(); }
        World.Log?.Invoke($"ИИ {Owner.Index}: импульс {code} не обработан; адресат={Owner.Name}, ядро={Config.CoreType}, такт={World.Tick}.");
        return false;
    }
}
