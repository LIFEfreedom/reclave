using System.Numerics;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    /// <summary>Причина текущей остановки и владельцы устройств без декодирования бинарного повтора.</summary>
    public void WriteDiagnostics(TextWriter writer)
    {
        var service = AiWorld.Of(World);
        if (ZuranaCore) { writer.WriteLine($"  zurana: stage={ZuranaStage}/6, last={_zuranaStageTick}, effects={_zuranaStagesFound}, mode={ZuranaMode}/{_zuranaResume}, steam={ZuranaSteamTime}, grab={_zuranaAnimation}/{_zuranaAnimationWait}/{_zuranaGrabCooldown}, head={ZuranaHead}, hand={ZuranaHand}, copy={ZuranaCopyTarget}"); }
        var reason = !Active ? "неактивен" : !service.Enabled ? "CHAR_AI выключен" : ScriptBusy ? "сценарий"
            : service.ScriptOnly ? "AI_SCRIPTONLY" : Lod == 0 ? "LOD=0" : WraithCore && Behaviour == AiBehaviourKind.Wraith ? $"Wraith: {WraithState}" : !SupportsGroundBehaviour ? "особое ядро"
            : _bypassing ? "обход застревания" : _pursuitDetour ? "обход отказа пути"
            : EngageTarget.Index < 0 ? "нет боевой цели" : Weapon is not { Usable: true } ? "нет пригодного оружия"
            : PathState is 1 or 2 ? "ожидание поиска пути" : _pathArrived ? "конец участка пути"
            : _combatPause > 0 ? "пауза приёма" : "бой/движение";
        writer.WriteLine($"{Owner.Name}: worldTick={World.Tick}, aiTick={Tick}, activation={Activation}@{_activationTick}, LOD={Lod}, reason={reason}");
        writer.WriteLine($"  observed={Target}, engage={EngageTarget}, forced={_forcedTarget}, weapon={Weapon?.Item.Name}/{Weapon?.Class}, maneuver={Maneuver}, injured={_injured}");
        writer.WriteLine($"  orders={string.Join(',', _orders)}, follow={_scriptFollow}/{_followMode}, path={PathState}, request={_request?.State}/{_request?.Phase}, goal={Goal}, pursuit={_pursuitPoint}");
        if (WraithCore) { writer.WriteLine($"  flight={_flightVelocity}, center={_flightCenter}, axis={_flightAxis}, turns={_flightTurns}, speed={_flightSpeed}, state={WraithState}, target={WraithTarget}, area={_wraithArea}, attacks={_wraithAttacks}, returning={_wraithReturning}"); }
        if (FlyerCore) { writer.WriteLine($"  flyer: side={_flyerSide}, turns={_flightTurns}, speed={_flightSpeed}"); }
        if (DurzuCore || DurzuSpawnCore) { writer.WriteLine($"  durzu: death={DurzuDeath}/{_durzuDeathWait}, scale={_durzuScale}, spawns={DurzuSpawnCount}, pause={_durzuPause}, turn={_durzuTurnWait}, liquid={_durzuLiquid}/{_durzuJumpAnimation}/{_durzuJumpWait}, frozen={DurzuSpawnFrozen}, flying={DurzuSpawnFlying}, boss={DurzuSpawnBoss}"); }
        if (VatarCore) { writer.WriteLine($"  vatar: phase={VatarPhase}/{VatarWait}, recovery={_vatarRecovery}, interval={VatarInterval}, platform={VatarPlatformTime}/{VatarOnPlatform}, point={VatarPoint}, points={_vatarPoints.Count}/{_vatarPlatformPoints.Count}, target={VatarTarget}, approaching={VatarApproaching}, explicit={_vatarExplicit}, far={_vatarFarTicks}, switch={_vatarChooseWeapon}, hidden={_vatarHidden}"); }
        foreach (var (name, queue) in new[] { ("pursuit", service.Pursuits), ("melee", service.EnemyMelee), ("allyMelee", service.AllyMelee) })
        { writer.WriteLine($"  {name}: {string.Join(';', queue.Holders.Select(h => $"{h.Owner}@{h.Confirmed}"))}"); }
        foreach (var entry in Knowledge.Entries.OrderBy(e => e.Target.Index))
        { writer.WriteLine($"  knowledge {entry.Target}: {entry.Flags}, checked={entry.Checked}, pending={entry.Pending}/{entry.PendingValue}/{entry.Period}"); }
        Devices.WriteDiagnostics(writer);
    }
    /// <summary>Состояние, скрытое от сетевого ObjectCore: для побайтового повтора каждого такта.</summary>
    public void WriteDiagnostics(BinaryWriter writer)
    {
        writer.Write(Tick); writer.Write(Activation); writer.Write(Lod); writer.Write(LodUntil);
        writer.Write(_priority); writer.Write(Cost); writer.Write((int)Behaviour);
        writer.Write(_lastTick); writer.Write(_activationTick); writer.Write(_destroyTimer); writer.Write(_lifeTimer);
        writer.Write(_started); writer.Write(_initialized); writer.Write(_heading); writer.Write(_looking); writer.Write(_noiseTurning); writer.Write(_noiseUntil); writer.Write(_investigateUntil);
        writer.Write(_flightVelocity is not null); if (_flightVelocity is { } flight) { WritePoint(writer, flight); }
        WritePoint(writer, _flightCenter); WritePoint(writer, _flightAxis); writer.Write(_flightTurns); writer.Write(_flightSpeed);
        WritePoint(writer, _flyerSide);
        foreach (var value in new[] { VatarPhase, VatarWait, VatarInterval, VatarPlatformTime, _vatarMinimum, _vatarSpread, _vatarStarting, _vatarTravel, _vatarEnding, _vatarRecovery }) { writer.Write(value); }
        writer.Write(_vatarModel); writer.Write(_vatarHidden);
        writer.Write(_vatarFarTicks); writer.Write(VatarOnPlatform); writer.Write(VatarApproaching); writer.Write(_vatarExplicit); writer.Write(_vatarChooseWeapon);
        foreach (var reference in new[] { VatarPoint, VatarTarget, _vatarStart, _vatarEnd, _vatarTrail }) { writer.Write(reference.Index); writer.Write(reference.Generation); }
        foreach (var points in new[] { _vatarPoints, _vatarPlatformPoints })
        { writer.Write(points.Count); foreach (var reference in points) { writer.Write(reference.Index); writer.Write(reference.Generation); } }
        writer.Write((int)DurzuDeath); writer.Write(_durzuDeathWait); writer.Write(_durzuScale);
        writer.Write(ZuranaStage); writer.Write(_zuranaStageTick); writer.Write(_zuranaStagesFound);
        writer.Write(_zuranaShieldEnabled);
        writer.Write(ZuranaMode); writer.Write(_zuranaResume); writer.Write(ZuranaSteamTime); writer.Write(_zuranaCopyName);
        writer.Write(_zuranaAnimation); writer.Write(_zuranaAnimationWait); writer.Write(_zuranaGrabCooldown);
        foreach (var point in new[] { ZuranaHead, ZuranaHand, _zuranaHome, _zuranaGoal, _zuranaSteam, _zuranaSteamForward }) { WritePoint(writer, point); }
        foreach (var reference in new[] { ZuranaCopyTarget, _zuranaAnchor, _zuranaSecond, _zuranaRecoil }) { writer.Write(reference.Index); writer.Write(reference.Generation); }
        foreach (var reference in _zuranaStages) { writer.Write(reference.Index); writer.Write(reference.Generation); }
        writer.Write(DurzuSpawnFrozen); writer.Write(DurzuSpawnFlying); WritePoint(writer, DurzuSpawnVelocity);
        foreach (var reference in new[] { DurzuSpawnBoss, _durzuArea }) { writer.Write(reference.Index); writer.Write(reference.Generation); }
        writer.Write(_durzuSpawns.Count); foreach (var reference in _durzuSpawns) { writer.Write(reference.Index); writer.Write(reference.Generation); }
        writer.Write(_durzuPause); writer.Write(_durzuTurnWait); writer.Write(_durzuTurn); writer.Write(_durzuBodyTurn); writer.Write(_durzuAimed);
        writer.Write(_durzuLiquid); writer.Write(_durzuJumpAnimation); writer.Write(_durzuJumpWait); WritePoint(writer, _durzuHome);
        writer.Write(DragonFlying); writer.Write(DragonDying); writer.Write(DragonFireBlocked); writer.Write(DragonWait);
        writer.Write(_dragonTurnPause); writer.Write(_dragonSwitchDelay); writer.Write(_dragonLookTicks); writer.Write(_dragonAimed);
        writer.Write(_dragonPitch); writer.Write(_dragonYaw);
        foreach (var reference in new[] { DragonPath, DragonTarget, _dragonDeathPath })
        { writer.Write(reference.Index); writer.Write(reference.Generation); }
        writer.Write(_dragonPaths.Count); foreach (var reference in _dragonPaths) { writer.Write(reference.Index); writer.Write(reference.Generation); }
        writer.Write(_dragonPosition is not null); if (_dragonPosition is { } dragonPosition) { WritePoint(writer, dragonPosition); }
        writer.Write(_dragonDeathMatrix is not null);
        if (_dragonDeathMatrix is { } dragonDeath)
        { foreach (var row in new[] { new Vector3(dragonDeath.M11, dragonDeath.M12, dragonDeath.M13), new(dragonDeath.M21, dragonDeath.M22, dragonDeath.M23), new(dragonDeath.M31, dragonDeath.M32, dragonDeath.M33), dragonDeath.Translation }) { WritePoint(writer, row); } }
        writer.Write((int)WraithState); writer.Write(WraithTarget.Index); writer.Write(WraithTarget.Generation);
        writer.Write(_wraithArea.Index); writer.Write(_wraithArea.Generation); writer.Write(_wraithAttacks); writer.Write(_wraithReturning); writer.Write(_wraithLifeDrain); writer.Write(_wraithContactPending);
        writer.Write(_investigating); writer.Write(_argument ?? "");
        writer.Write(_previousSpeed); writer.Write(_previousCoefficient); writer.Write(_bypassing); writer.Write(_jumpImpulse); writer.Write(_pathArrived);
        writer.Write(_lookGoal); writer.Write(_lookTicks); writer.Write(_stuck.Counter); writer.Write(_stuck.Best);
        writer.Write(_wanderSpeed); writer.Write(_postHeading); writer.Write(_holdDelay);
        writer.Write(_rootWanderSpeed); writer.Write(_rootFollowing);
        writer.Write(_holdDistance); writer.Write(_holdMaxDistance);
        writer.Write(_catching); writer.Write(_pathStarted); writer.Write(_following); writer.Write(_heldBack); writer.Write(_postRetry);
        foreach (var point in new[] { PreviousPosition, _noise, Goal, _lastWaypoint, _sideStep, _post, _postOrigin, _wander, _center, _catchPoint, _rootCenter, _rootWander, _rootGoal })
        { WritePoint(writer, point); }
        foreach (var reference in new[] { Target, EngageTarget, _leader, _path })
        { writer.Write(reference.Index); writer.Write(reference.Generation); }
        foreach (var entry in Knowledge.Entries.OrderBy(e => e.Target.Index))
        {
            writer.Write(entry.Target.Index); writer.Write(entry.Target.Generation);
            writer.Write((ushort)entry.Flags); writer.Write((ushort)entry.Checked);
            writer.Write((ushort)entry.Pending); writer.Write(entry.PendingValue); writer.Write(entry.Period);
        }
        writer.Write(-1); Devices.WriteDiagnostics(writer);
        writer.Write(_weapons.Count); foreach (var weapon in _weapons) { weapon.WriteDiagnostics(writer); }
        writer.Write(Weapon?.Item.ItemType ?? -1);
        writer.Write((int)Personality); writer.Write((int)Maneuver); writer.Write((int?)_combat ?? -1);
        writer.Write(_tauntAnimation);
        writer.Write(_forcedTarget.Index); writer.Write(_forcedTarget.Generation);
        foreach (var value in new[] { _meleeThreshold, _shotThreshold, _patience, _maneuverTicks, _combatPause, _switchUntil, _blockTick, _situationMovement, _situationFacing, _escapeIndex, _chargePhase, _chargeTimer, _targetUpdates, _approachTicks, _approachUntil }) { writer.Write(value); }
        writer.Write(_injured); writer.Write(_maneuverBlocking); writer.Write(_pursuitDetour); writer.Write(_cautiousApproach); writer.Write(_approachDistance);
        WritePoint(writer, _pursuitPoint);
        writer.Write(_rangedEvading);
        WritePoint(writer, _chargeGoal); WritePoint(writer, _refuge);
        writer.Write(_escapePoints.Count); foreach (var point in _escapePoints) { writer.Write(point.Index); writer.Write(point.Generation); }
        writer.Write(_idleVoice); writer.Write(_seenVoice); writer.Write(_seenFarVoice); writer.Write(_battleVoice); writer.Write(_noiseVoice);
        WriteEventDiagnostics(writer); WriteScriptDiagnostics(writer); Knowledge.WriteRelations(writer);
        writer.Write(_request is not null); _request?.WriteDiagnostics(writer);
        writer.Write(_follow is not null); _follow?.WriteDiagnostics(writer);
    }
    internal static void WritePoint(BinaryWriter writer, Vector3 point)
    { writer.Write(point.X); writer.Write(point.Y); writer.Write(point.Z); }
}
