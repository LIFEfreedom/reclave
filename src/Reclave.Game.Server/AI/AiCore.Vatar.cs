using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Engine.Server.Navigation;
using Reclave.Formats.Surfaces;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private bool VatarCore => Config.CoreType == "VATAR";
    private readonly List<ObjectReference> _vatarPoints = [], _vatarPlatformPoints = [];
    public IReadOnlyList<ObjectReference> VatarPoints => _vatarPoints;
    public IReadOnlyList<ObjectReference> VatarPlatformPoints => _vatarPlatformPoints;
    public ObjectReference VatarPoint { get; private set; } = ObjectReference.None;
    public ObjectReference VatarTarget { get; private set; } = ObjectReference.None;
    public bool VatarOnPlatform { get; private set; }
    public bool VatarApproaching { get; private set; }
    public int VatarPhase { get; private set; }
    public int VatarWait { get; private set; }
    public int VatarInterval { get; private set; }
    public int VatarPlatformTime { get; private set; }
    private int _vatarMinimum = 100, _vatarSpread = 100, _vatarStarting = 30, _vatarTravel = 20, _vatarEnding = 30, _vatarRecovery;
    private ObjectReference _vatarStart = ObjectReference.None, _vatarEnd = ObjectReference.None, _vatarTrail = ObjectReference.None;
    private ushort _vatarModel;
    private bool _vatarHidden;
    private bool _vatarExplicit, _vatarChooseWeapon = true;
    private int _vatarFarTicks;
    internal static NavBody VatarBody => new(96, 8, 8, 10, 0);

    private void ResetVatarBehaviour()
    {
        VatarEffects(false);
        if (_vatarHidden) { Owner.Core.Model0 = _vatarModel; }
        _vatarHidden = false; _vatarModel = Owner.Core.Model0;
        _vatarPoints.Clear(); _vatarPlatformPoints.Clear(); VatarPoint = ObjectReference.None;
        VatarTarget = ObjectReference.None; VatarOnPlatform = VatarApproaching = _vatarExplicit = false;
        _vatarChooseWeapon = true; _vatarFarTicks = 0;
        VatarPhase = VatarWait = VatarInterval = VatarPlatformTime = _vatarRecovery = 0;
        _vatarMinimum = _vatarSpread = 100; _vatarStarting = _vatarEnding = 30; _vatarTravel = 20;
        _vatarStart = _vatarEnd = _vatarTrail = ObjectReference.None;
        if (!VatarCore || Behaviour != AiBehaviourKind.Vatar) { return; }
        _vatarStart = ObjectTarget("vat_teleffstart"); _vatarEnd = ObjectTarget("vat_teleffend"); _vatarTrail = ObjectTarget("vatar_teltrail");
        VatarEffects(false);
    }
    private void VatarEffects(bool enabled)
    {
        foreach (var reference in new[] { _vatarStart, _vatarEnd, _vatarTrail }) { VatarEffect(reference, enabled); }
    }
    private void VatarEffect(ObjectReference reference, bool enabled)
    {
        if (World.Resolve(reference) is var index and >= 0)
        { World.Send(index, new ObjectMessage(GameMessages.ModelParameter, enabled ? 1 : 0)); }
    }
    private bool VatarCommand(string? command)
    {
        if (!VatarCore || Behaviour != AiBehaviourKind.Vatar || command is null) { return false; }
        var parts = command.Split(';');
        switch (parts[0].Trim().ToUpperInvariant())
        {
            case "CLEARPOINTS": _vatarPoints.Clear(); _vatarPlatformPoints.Clear(); return true;
            case "ADDPOINTS": case "PLATTFORMPOINTS":
                var points = parts[0].Trim().Equals("ADDPOINTS", StringComparison.OrdinalIgnoreCase) ? _vatarPoints : _vatarPlatformPoints;
                foreach (var name in parts.Skip(1))
                {
                    var point = ObjectTarget(name, allowSpecialNames: false);
                    if (point.Index < 0) { break; }
                    points.Add(point);
                }
                VatarRearm(); return true;
            case "ONPLATTFORM": VatarPlatformTime = 100; return true;
            case "TELEPORTTIME":
                static int Integer(string[] fields, int index) => index < fields.Length
                    && int.TryParse(fields[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
                _vatarMinimum = Integer(parts, 1) * 20; _vatarSpread = (Integer(parts, 2) - Integer(parts, 1)) * 20;
                for (var i = 3; i < Math.Min(parts.Length, 6); i++)
                {
                    if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || !float.IsFinite(seconds) || seconds <= 0) { continue; }
                    var ticks = (int)(seconds * 20d);
                    if (i == 3) { _vatarStarting = ticks; } else if (i == 4) { _vatarTravel = ticks; } else { _vatarEnding = ticks; }
                }
                return true;
            case "TELEPORTTO":
                var destination = parts.Length > 1 ? ObjectTarget(parts[1], allowSpecialNames: false) : ObjectReference.None;
                if (destination.Index >= 0) { VatarPoint = destination; _vatarExplicit = true; VatarBegin(); }
                return true;
            default: return false;
        }
    }
    private void VatarRearm() => VatarInterval = AiVatarRules.TeleportInterval(_vatarMinimum, _vatarSpread, World.RandomFraction("AiCore.VatarRearm.1", Owner.Index));
    private void VatarBegin()
    {
        VatarPhase = 1; VatarWait = _vatarStarting;
        if (World.Resolve(_vatarStart) is var start and >= 0)
        {
            World.Physics.PlaceAt(start, Position); VatarEffect(_vatarStart, true);
            World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterAnimation, 133));
            World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterSound, 70));
        }
        VatarRearm();
    }
    private void VatarAction()
    {
        if (VatarPlatformTime > 0) { VatarPlatformTime--; }
        // Р15: ближайший подходящий игрок, при равенстве — меньший слот; ссылка содержит поколение.
        var target = AiWorld.Of(World).Players.Where(Knowledge.Enemy)
            .OrderBy(c => AiPerception.DistanceSquared(Position, Knowledge.Position(c))).ThenBy(c => c.PlayerNumber).FirstOrDefault();
        VatarTarget = target is null ? ObjectReference.None : World.Reference(target.Index);
        var distance = target is null ? double.MaxValue : AiPerception.DistanceSquared(Position, Knowledge.Position(target));
        _vatarFarTicks = target is not null && distance > 640000 ? Math.Min(21, _vatarFarTicks + 1) : 0;
        if (target is not null) { VatarSelectWeapon(distance); }
        var visible = target is not null && Knowledge.Los(target);
        if (visible) { LookAt(Knowledge.Eye(target!)); }
        if (VatarPhase == 0)
        {
            if (visible)
            {
                if (distance < 250000) { VatarRearm(); }
                VatarBattle(target!, distance);
            }
            else
            {
                VatarInterval--;
                if (_vatarPoints.Count > 0 && !(VatarPlatformTime > 0 && VatarOnPlatform) && VatarInterval <= 0)
                { _vatarExplicit = false; VatarBegin(); }
                Idle();
            }
            return;
        }
        Devices.Move(Vector3.Zero);
        if (VatarPhase == 1 && VatarWait <= 0 && !_vatarExplicit) { VatarPoint = VatarSelectPoint(target); }
        var previous = VatarPhase;
        var step = AiVatarRules.TeleportStep(previous, VatarWait, _vatarRecovery, _vatarTravel, _vatarEnding, World.Resolve(VatarPoint) >= 0);
        VatarPhase = step.Phase; VatarWait = step.Wait; _vatarRecovery = step.Recovery;
        if (step.Select && World.Resolve(VatarPoint) >= 0 && World.Resolve(_vatarTrail) is var trail and >= 0)
        { World.Physics.PlaceAt(trail, Position); }
        if (step.Travel) { VatarTravel(step.Wait + 1); }
        if (step.Arrive) { VatarArrive(); }
        if (step.Finish) { VatarFinish(); }
    }
    private void VatarSelectWeapon(double distance)
    {
        if (!_vatarChooseWeapon || Owner.Rpg.Attribute("wait").Current > 0 || !Devices.ItemFree(0)) { return; }
        var type = AiVatarRules.WeaponType(distance, (int)(World.RandomFraction("AiCore.VatarSelectWeapon.1", Owner.Index) * 32768), 0, true);
        if (Weapons.FirstOrDefault(w => w.Item.ItemType == type) is not { Usable: true } weapon) { return; }
        if (ReferenceEquals(Owner.Rpg.Inventories[0].Selected, weapon.Item)
            || Devices.Item(0, ControlRecord.Command(ControlCommands.Weapon, [(byte)type]), false)) { _vatarChooseWeapon = false; }
    }
    private void VatarBattle(CharacterObject target, double distance)
    {
        if (_vatarPoints.Count > 0 && (VatarPlatformTime > 0 && !VatarOnPlatform || _vatarFarTicks > 20))
        { _vatarExplicit = false; VatarBegin(); Devices.Move(Vector3.Zero); return; }
        if (distance <= 14400 || distance >= 921600) { VatarApproaching = false; }
        else if (VatarApproaching)
        { if (Tick % 10 == 0 && !VatarStraight(target)) { VatarApproaching = false; } }
        else if (distance < 36100 || World.RandomFraction("AiCore.VatarBattle.1", Owner.Index) < .2f && VatarStraight(target)) { VatarApproaching = true; }
        if (VatarApproaching) { MoveTowards(Knowledge.Position(target), -1); } else { Devices.Move(Vector3.Zero); }
        if (Weapon is not { Usable: true } weapon) { return; }
        var draw = VatarApproaching && Tick % 13 == 0 ? (int)(World.RandomFraction("AiCore.VatarBattle.2", Owner.Index) * 32768) : 0;
        var attack = AiVatarRules.Attack(distance, weapon.Melee, false, VatarApproaching, Tick, draw);
        VatarApproaching = attack.Approaching;
        // GC:10073F80: магия проходит слот11 личности (оценка/терпение), не только проверку дальности.
        var ready = !VatarApproaching && (weapon.Melee ? attack.Attack : CanAttack(target));
        weapon.Aim(target, false);
        if (ready && !_forceNoAttack && Owner.Rpg.Attribute("wait").Current <= 0
            && ReferenceEquals(Owner.Rpg.Inventories[0].Selected, weapon.Item) && weapon.Aim(target, true))
        {
            TurnBodyToLook(.3f);
            _vatarChooseWeapon = true; VatarPhase = 4; _vatarRecovery = AiVatarRules.Recovery(weapon.Item.ItemType, weapon.Melee);
        }
        else if (Tick % 20 == 0) { _vatarChooseWeapon = true; VatarSelectWeapon(distance); }
    }
    private bool VatarStraight(CharacterObject target)
        => AiWorld.Of(World).Paths?.Navigation.Queries.Straight(Position, Knowledge.Position(target), VatarBody, out _) == true;

    private ObjectReference VatarSelectPoint(CharacterObject? target)
    {
        var choices = (VatarPlatformTime > 0 ? _vatarPlatformPoints : _vatarPoints).Where(VatarPointFree).ToArray();
        if (choices.Length == 0) { return ObjectReference.None; }
        ObjectReference selected;
        if (target is null) { selected = choices[Math.Min(choices.Length - 1, (int)(World.RandomFraction("AiCore.VatarSelectPoint.1", Owner.Index) * choices.Length * .99989998f))]; }
        else
        {
            var player = Knowledge.Position(target); var facing = World.WorldMatrix(target.Index);
            var ordered = choices.OrderBy(r => AiPerception.DistanceSquared(World.WorldMatrix(r.Index).Translation, player)).ToArray();
            selected = ordered.FirstOrDefault(r => Vector3.Dot(World.WorldMatrix(r.Index).Translation - player, new(facing.M11, facing.M12, facing.M13)) > 0
                && VatarPointLos(r, target), ObjectReference.None);
            if (selected == ObjectReference.None)
            { selected = ordered[(int)(World.RandomFraction("AiCore.VatarSelectPoint.2", Owner.Index) * 32768) % Math.Min(3, ordered.Length)]; }
        }
        // Р15: проверяем весь список платформ, а не только первый элемент повреждённого цикла DLL.
        VatarOnPlatform = _vatarPlatformPoints.Contains(selected); return selected;
    }
    private bool VatarPointLos(ObjectReference reference, CharacterObject target)
    {
        var bounds = World.Physics.Bounds(target.Index);
        var point = Knowledge.Position(target); point.Z = bounds.Min.Z + (bounds.Max.Z - bounds.Min.Z) * .6f;
        var info = CollisionInfo.Create() with { TraceMode = 1 };
        return World.Physics.IntersectLine(World.WorldMatrix(reference.Index).Translation, point, 0, (CollisionFlags)0x24,
            (MediumFlags)3, Owner.Index, true, ref info) && info.IsHit && info.Object == target.Index;
    }
    private bool VatarPointFree(ObjectReference reference)
    {
        if (World.Resolve(reference) is not (var point and >= 0)) { return false; }
        // GC:10072B10: отдельная коробка CHAR/CHAR с маской сред 15; +1 по Z. Оригинал собирает слотом 86 касающихся коробки (GW:100AAD80,
        // без исключений движущегося (слоты 86/95), точка свободна при пустой выборке: персонажи её блокируют.
        var probe = PhysicsState.Default with { Primitive = PrimitiveType.Box, SizeX = 32, SizeY = 32, SizeZ = 100,
            OffsetZ = 32, Collision = CollisionFlags.Character, Intersection = CollisionFlags.Character, MediumMask = (MediumFlags)15 };
        var matrix = World.WorldMatrix(point); matrix.Translation += Vector3.UnitZ;
        var selection = World.Physics.PushEmptySelection();
        try
        {
            World.Physics.SelectIntersecting(selection, matrix, probe);
            if (World.Physics.GetSelection(selection).Count != 0) { return false; }
        }
        finally
        {
            World.Physics.PopSelection();
        }
        var info = CollisionInfo.Create();
        // Р15: кандидат также должен подходить реальному телу, иначе PlaceAt отвергнет прибытие.
        var body = World.WorldMatrix(Owner.Index); body.Translation = World.WorldMatrix(point).Translation;
        return !World.Physics.IntersectState(-1, Owner.Core.Physics, body, body, Owner.Index, ref info);
    }
    private void VatarTravel(int remaining)
    {
        if (World.Resolve(VatarPoint) is not (var point and >= 0) || World.Resolve(_vatarEnd) is not (var end and >= 0)
            || World.Resolve(_vatarTrail) is not (var trail and >= 0)) { return; }
        if (!_vatarHidden) { _vatarModel = Owner.Core.Model0; _vatarHidden = true; }
        Owner.Core.Model0 = 0;
        var destination = World.WorldMatrix(point).Translation;
        World.Physics.PlaceAt(end, destination); VatarEffect(_vatarEnd, true); VatarEffect(_vatarTrail, true);
        var position = World.WorldMatrix(trail).Translation;
        World.Physics.PlaceAt(trail, position + (destination - position) / remaining);
        VatarRearm();
    }
    private void VatarArrive()
    {
        if (_vatarHidden) { Owner.Core.Model0 = _vatarModel; _vatarHidden = false; }
        if (World.Resolve(VatarPoint) is not (var point and >= 0)) { VatarFinish(); return; }
        var destination = World.WorldMatrix(point).Translation;
        if (!VatarPointFree(VatarPoint) || !World.Physics.PlaceAt(Owner.Index, destination))
        { VatarFinish(); return; }
        var world = World.WorldNumber; var life = Lifetime; var reference = VatarPoint;
        World.Send(point, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: Owner.Index));
        if (!Continuation(world, life) || Behaviour != AiBehaviourKind.Vatar || VatarPoint != reference || VatarPhase != 3) { return; }
        VatarEffect(_vatarStart, true);
        World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterSound, 71)); VatarRearm();
    }
    private void VatarFinish()
    {
        if (_vatarHidden) { Owner.Core.Model0 = _vatarModel; _vatarHidden = false; }
        VatarEffects(false); VatarPhase = 4; VatarWait = 0; _vatarRecovery = 20;
    }
    private void VatarDied()
    {
        if (!VatarCore) { return; }
        if (_vatarHidden) { Owner.Core.Model0 = _vatarModel; _vatarHidden = false; }
        VatarEffects(false);
    }
}
