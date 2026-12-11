using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiCombatTests
{
    // ReviewV12 W12-2: the last row threw, its lower bound above the upper one.
    [Theory]
    [InlineData(4, 10, 30, 75f, 20)]
    [InlineData(4, 10, 30, 600f, 30)]
    [InlineData(14, 10, 30, 0f, 15)]
    [InlineData(40, 10, 30, 75f, 41)]
    public void ABowIsDrawnBetweenItsQuickShotAndItsFullDraw(int quickShot, int start, int hold, float velocity, int ticks) =>
        Assert.Equal(ticks, AiWeaponRules.BowHold(quickShot, start, hold, velocity));

    [Fact]
    public void StandFastOnlyPreferenceStillClosesDistanceAndRepeatsRealMeleeHits()
    {
        var (world, _, attacker, victim) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        // Фиктивный клинок соответствует дальности MELEE_SWORD; короткий маркер исходного стенда — для цели в 40.
        world.Files.AddXmd(@"XMD:weapons\test", CombatTests.Model([],
            [Vector3.Zero, Vector3.Zero, Vector3.Zero, new Vector3(40, 0, 0)]));
        attacker.Ai.Evaluate("AI_SKILL", "10"); attacker.Ai.Evaluate("AI_REACTION", "0");
        attacker.Ai.Evaluate("AI_PERSONALITY", "Berserker");
        foreach (var key in new[] { "AI_WAIT", "AI_CHARGE", "AI_FLANK", "AI_RIPOSTE", "AI_DODGE" })
        { attacker.Ai.Evaluate(key, "0"); }
        attacker.Ai.Evaluate("AI_STANDFAST", "25");
        victim.Ai.Evaluate("AI_ONSTART_PAUSE", "1");
        world.Send(victim.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        victim.Rpg.Attribute("health").Current = victim.Rpg.Attribute("maxhealth").Current = 2000;
        world.Physics.Arrange(victim.Index, Matrix4x4.CreateTranslation(80, 0, 1), default);
        var attacks = 0; var pressed = false; var moved = false;
        for (var tick = 0; tick < 260; tick++)
        {
            world.Simulate(); var next = (attacker.State.Buttons & ControlButtons.Attack) != 0;
            if (next && !pressed) { attacks++; } pressed = next;
            moved |= attacker.State.Move.LengthSquared() > 0;
        }
        Assert.True(moved, "Предпочтение STANDFAST не должно навсегда останавливать сближение");
        Assert.True(attacks >= 2, $"Повторные атаки без ранения: {attacks}");
        Assert.True(victim.State.Health < 2000,
            $"HP={victim.State.Health}, атак={attacks}, позиции={attacker.Core.Position}/{victim.Core.Position}");
    }

    [Theory]
    [InlineData("Berserker", false)] [InlineData("Normal", false)] [InlineData("Sneaker", false)] [InlineData("Coward", false)]
    [InlineData("Normal", true)]
    public void SteadyMeleeCombatAiTickAllocatesNothing(string personality, bool inMeleeHandler)
    {
        // ReviewV4 #242 (#180): the whole AI tick of both fighters in a running melee - from
        // the character's refresh to the end of the AI decision - allocates nothing once the
        // fight has settled. The pieces (events, Observe, settled facts, weapons) have their
        // own tests in AiRuntimeTests; this one catches whatever they miss. With an
        // AI_EVENT_ON_IN_MELEE record the event fires every tick of the melee; a record of
        // code 0 sends nothing, so what is measured is the event itself (its parsed record is
        // cached, AiCore.EventMessage).
        var (world, _, attacker, victim) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        world.Send(victim.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        foreach (var fighter in new[] { attacker, victim })
        {
            fighter.Ai.Evaluate("AI_SKILL", "100"); fighter.Ai.Evaluate("AI_REACTION", "0");
            fighter.Ai.Evaluate("AI_PERSONALITY", personality);
            if (inMeleeHandler) { fighter.Ai.Evaluate("AI_EVENT_ON_IN_MELEE0", "0;$this;0;"); }
            fighter.Rpg.Attribute("health").Current = fighter.Rpg.Attribute("maxhealth").Current = 30000;
        }
        for (var tick = 0; tick < 120; tick++) { world.Simulate(); }
        var (silent, measured, report) = MeasureAiWindows(world, [attacker.Index, victim.Index],
            () => (attacker.State.Buttons & ControlButtons.Attack) != 0, out var attacks);
        Assert.True(attacks >= 3, $"бой не идёт: атак {attacks}");
        Assert.False(attacker.IsDead || victim.IsDead);
        Assert.Equal([MeasuredTicks, MeasuredTicks], measured);
        Assert.True(silent, report);
    }

    [Theory]
    [InlineData("zap")] [InlineData("charged zap")] [InlineData("bow")] [InlineData("crossbow")]
    public void SteadyRangedCombatAiTickAllocatesNothing(string weapon)
    {
        // ReviewV4 #242 (#180): a ranged NPC shooting a standing enemy. The LOS fact is
        // recomputed every tick while the enemy is visible; its trace reaches the enemy's
        // CharacterObject.OnIntersectLine, which poses the body once a tick
        // (SkeletonPose.UpdateMatrices: a boxed enumerator over Skeleton.Order, 32 B) and walked
        // the model's solids the same way. A bow or a crossbow also asks for its ammunition
        // every tick (CharacterObject.AiSelectAmmo/AiAmmo: RefreshWeapons, Usable, Aim; LINQ
        // over the inventory, and RpgInventory.Select with its lambdas, 96 B), and a bow shot
        // aimed through a new random delegate and a boxed elevation table (88 B a shot). The
        // zap needs no ammunition; the charged zap needs charges it never selects (AiAmmo ->
        // AmmoFor every tick, from Usable); the bow and the crossbow carry two kinds, and the AI
        // must pick the sniper one.
        var nodes = weapon switch
        {
            "zap" => new[]
            {
                TestWorld.Node("weapon_ranged", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_MAGICZAP"), ("ITEMTYPE", "3"), ("SPAWN", "zap_shot")),
                TestWorld.Node("zap_shot", ("CLASSNAME", "Instant")),
            },
            "charged zap" =>
            [
                TestWorld.Node("weapon_ranged", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_MAGICZAP"), ("ITEMTYPE", "3"), ("SPAWN", "zap_shot"),
                    ("FLAGS", "needammo"), ("LINKEDITEMTYPES", "0x130")),
                TestWorld.Node("zap_shot", ("CLASSNAME", "Instant")),
                TestWorld.Node("ammo_charge", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x130"), ("NUMITEMS", "50")),
                TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
            ],
            "bow" =>
            [
                TestWorld.Node("weapon_ranged", ("RPGCLASS", "bow"), ("AI_TYPE", "RANGED_BOW"), ("ITEMTYPE", "0x20"),
                    ("LINKEDITEMTYPES", "0x120,0x121")),
                TestWorld.Node("ammo_burst", ("RPGCLASS", "ammo"), ("AI_TYPE", "AMMO_BURST"), ("ITEMTYPE", "0x120"), ("NUMITEMS", "50")),
                TestWorld.Node("ammo_sniper", ("RPGCLASS", "ammo"), ("AI_TYPE", "AMMO_SNIPER"), ("ITEMTYPE", "0x121"), ("NUMITEMS", "50")),
            ],
            _ =>
            [
                TestWorld.Node("weapon_ranged", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_CROSSBOW"), ("ITEMTYPE", "0x21"),
                    ("LINKEDITEMTYPES", "0x110,0x111")),
                TestWorld.Node("ammo_burst", ("RPGCLASS", "ammo"), ("AI_TYPE", "AMMO_BURST"), ("ITEMTYPE", "0x110"), ("NUMITEMS", "50")),
                TestWorld.Node("ammo_sniper", ("RPGCLASS", "ammo"), ("AI_TYPE", "AMMO_SNIPER"), ("ITEMTYPE", "0x111"), ("NUMITEMS", "50")),
            ],
        };
        var files = TestWorld.Files(TemplateLibrary.FromNodes(nodes));
        files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, []));
        files.AddXmd(@"XMD:players\ranged_target", CombatTests.Model(
            [CombatTests.Box(new Vector3(0, 0, 30), new Vector3(8, 8, 12), 0)], [Vector3.Zero]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var node = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"));
        var rpg = weapon switch
        {
            "zap" => TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_RANGED", "")),
            "charged zap" => TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_RANGED", ""), ("ITEM0", "shield_test"), ("ITEM1", "ammo_charge")),
            _ => TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_RANGED", ""), ("ITEM1", "ammo_burst"), ("ITEM1", "ammo_sniper")),
        };
        rpg.Value = "char"; node.Add(rpg);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(node)]);
        var enemy = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy",
            ("CLASSNAME", "Character"), ("TARGETNAME", "ENEMY"), ("ORIGIN", "200,0,1"),
            ("MODEL", @"players\ranged_target"), ("TEAM", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ONSTART_PAUSE", "1")))]);
        npc.Ai.Evaluate("AI_SKILL", "100"); npc.Ai.Evaluate("AI_REACTION", "0");
        npc.Ai.Evaluate("AI_PERSONALITY", "Normal");
        npc.Brain.SetBehaviour(AiBehaviourKind.Engage, "ENEMY");
        if (weapon == "charged zap") { npc.Rpg.Select(1, 0x101); }
        for (var tick = 0; tick < 120; tick++) { world.Simulate(); }
        var (silent, measured, report) = MeasureAiWindows(world, [npc.Index],
            () => (npc.State.Buttons & ControlButtons.Attack) != 0, out var attacks);
        Assert.True(attacks >= 1, "NPC не стреляет");
        Assert.True(npc.Brain.Weapon!.Ranged);
        Assert.True(npc.Brain.Knowledge.Los(enemy));
        if (weapon is "bow" or "crossbow") { Assert.Equal("AMMO_SNIPER", Assert.IsType<RpgAmmo>(npc.Rpg.Inventories[1].Equipped).AiType); }
        // The shield stays in the other hand, so AmmoFor walks the inventory for the charges.
        if (weapon == "charged zap") { Assert.IsType<RpgShield>(npc.Rpg.Inventories[1].Equipped); }
        Assert.Equal(MeasuredTicks, measured[0]);
        Assert.True(silent, report);
    }

    private const int MeasuredWindows = 8, WindowTicks = 25, MeasuredTicks = MeasuredWindows * WindowTicks;

    // Runs MeasuredWindows windows of WindowTicks ticks and sums, per AI and window, the bytes
    // allocated between the start of its character's refresh and the end of its AI decision.
    // In the whole parallel suite hot methods tier up late and first-touch work (type loading,
    // statics) can land inside a window, so a single 200-tick sum flaked (ReviewV6, as the
    // replication test in ServerNetworkTests). Silent means: for every AI the cheapest window
    // is 0 B and so is the majority of windows. Whatever the AI allocates every tick shows in
    // every window; what it allocates per shot or per swing shows in most of them (a 25-tick
    // window holds one), so the majority rule keeps those red while tolerating a few noisy
    // windows. Counts rising edges of the attack signal over all windows.
    private static (bool Silent, int[] Measured, string Report) MeasureAiWindows(ServerWorld world, int[] indices,
        Func<bool> attacking, out int attacks)
    {
        // Preallocated, so the hooks themselves allocate nothing.
        var before = new long[indices.Length]; var allocated = new long[indices.Length * MeasuredWindows];
        var measured = new int[indices.Length]; var window = 0;
        world.DiagnosticBeforeRefresh = obj =>
        { var slot = Array.IndexOf(indices, obj.Index); if (slot >= 0) { before[slot] = GC.GetAllocatedBytesForCurrentThread(); } };
        world.DiagnosticAiCompleted = index =>
        {
            var slot = Array.IndexOf(indices, index);
            if (slot < 0) { return; }
            allocated[(slot * MeasuredWindows) + window] += GC.GetAllocatedBytesForCurrentThread() - before[slot];
            measured[slot]++;
        };
        attacks = 0; var pressed = false;
        try
        {
            for (window = 0; window < MeasuredWindows; window++)
            {
                for (var tick = 0; tick < WindowTicks; tick++)
                {
                    world.Simulate(); var next = attacking();
                    if (next && !pressed) { attacks++; } pressed = next;
                }
            }
        }
        finally { world.DiagnosticBeforeRefresh = null; world.DiagnosticAiCompleted = null; }
        var silent = true; var report = new List<string>();
        for (var slot = 0; slot < indices.Length; slot++)
        {
            var windows = allocated.AsSpan(slot * MeasuredWindows, MeasuredWindows).ToArray();
            var cheapest = windows.Min(); var zero = windows.Count(bytes => bytes == 0);
            silent &= cheapest == 0 && zero > MeasuredWindows / 2;
            report.Add($"AI {indices[slot]}: cheapest {cheapest} B, {zero} of {MeasuredWindows} windows at 0 B, " +
                $"windows of {WindowTicks} ticks [{string.Join(", ", windows)}]");
        }
        return (silent, measured, string.Join("; ", report));
    }

    [Fact]
    public void RangedNpcPursuesWhenLineOfFireIsBlockedAndResumesFiringWhenItClears()
    {
        var (world, npc) = ArmedWorld(false);
        world.Files.AddXmd(@"XMD:players\ranged_target", CombatTests.Model(
            [CombatTests.Box(new Vector3(0, 0, 30), new Vector3(8, 8, 12), 0)], [Vector3.Zero]));
        var target = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy",
            ("CLASSNAME", "Character"), ("TARGETNAME", "ENEMY"), ("ORIGIN", "200,0,1"),
            ("MODEL", @"players\ranged_target"), ("TEAM", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ONSTART_PAUSE", "1")))]);
        var wall = world.Create(TestWorld.Node("wall", ("CLASSNAME", "Static"), ("ORIGIN", "100,0,150"),
            ("PHYSPRIM0", "BOX,10,30,150,0,0,0,,PHYSMODEL+PHYSOBJECT,CHARACTER")));
        npc.Ai.Evaluate("AI_SKILL", "100"); npc.Ai.Evaluate("AI_REACTION", "0");
        npc.Ai.Evaluate("AI_PERSONALITY", "Berserker");
        npc.Brain.SetBehaviour(AiBehaviourKind.Engage, "ENEMY");
        var moved = false;
        for (var tick = 0; tick < 12; tick++)
        {
            world.Simulate();
            Assert.False(npc.Brain.Knowledge.Los(target));
            Assert.False(npc.Brain.Weapon!.InRange(target));
            Assert.Equal(ControlButtons.None, npc.State.Buttons & ControlButtons.Attack);
            moved |= npc.State.Move.LengthSquared() > 0;
        }
        Assert.True(moved, "Дальнобойный NPC должен искать линию огня");
        world.Destroy(wall);
        var fired = false;
        for (var tick = 0; tick < 30; tick++)
        {
            world.Simulate(); fired |= (npc.State.Buttons & ControlButtons.Attack) != 0;
        }
        Assert.True(npc.Brain.Weapon!.InRange(target)); Assert.True(fired);
    }

    [Fact]
    public void StartupCrouchAloneAllowsRepeatedMeleeAttacks()
    {
        var (world, _, attacker, victim) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        attacker.Ai.Evaluate("AI_IMPULSE0", "22"); attacker.Ai.Evaluate("AI_SKILL", "100");
        attacker.Ai.Evaluate("AI_REACTION", "0"); attacker.Ai.Evaluate("AI_PERSONALITY", "Berserker");
        victim.Ai.Evaluate("AI_ONSTART_PAUSE", "1");
        world.Send(victim.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        victim.Rpg.Attribute("health").Current = victim.Rpg.Attribute("maxhealth").Current = 2000;
        var attacks = 0; var wasPressed = false;
        for (var tick = 0; tick < 160; tick++)
        {
            world.Simulate(); var pressed = (attacker.State.Buttons & ControlButtons.Attack) != 0;
            if (pressed && !wasPressed) { attacks++; } wasPressed = pressed;
            Assert.False(attacker.Brain.ScriptBusy);
            Assert.NotEqual(ControlButtons.None, attacker.State.Buttons & ControlButtons.Crouch);
        }
        Assert.True(attacks >= 3, $"Повторные атаки из приседа: {attacks}");
        Assert.True(victim.State.Health < 2000);
    }

    [Fact]
    public void InjuredChairNpcStandsAndRepeatsMeleeAttacksAfterScriptRelease()
    {
        var (world, _, attacker, victim) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        attacker.Ai.Evaluate("AI_IMPULSE0", "2"); attacker.Ai.Evaluate("AI_IMPULSE1", "22");
        attacker.Ai.Evaluate("AI_EVENT_ON_INJURED0", "0x111;$this;0;");
        attacker.Ai.Evaluate("AI_EVENT_ON_INJURED1", "0x111;$this;22;");
        attacker.Ai.Evaluate("AI_SKILL", "100"); attacker.Ai.Evaluate("AI_REACTION", "0");
        attacker.Ai.Evaluate("AI_PERSONALITY", "Berserker");
        victim.Ai.Evaluate("AI_ONSTART_PAUSE", "1");
        world.Send(victim.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        victim.Rpg.Attribute("health").Current = victim.Rpg.Attribute("maxhealth").Current = 2000;
        world.Simulate();
        Assert.True(attacker.Brain.ScriptBusy);
        Assert.NotEqual(ControlButtons.None, attacker.State.Buttons & ControlButtons.Crouch);
        world.Send(attacker.Index, new ObjectMessage(GameMessages.Damage, Sender: victim.Index, Data: new DamageInfo(1, DamageType.None)));
        var attacks = 0; var wasPressed = false;
        for (var tick = 0; tick < 160; tick++)
        {
            world.Simulate();
            var pressed = (attacker.State.Buttons & ControlButtons.Attack) != 0;
            if (pressed && !wasPressed) { attacks++; }
            wasPressed = pressed;
            Assert.False(attacker.Brain.ScriptBusy);
            Assert.Equal(ControlButtons.None, attacker.State.Buttons & ControlButtons.Crouch);
        }
        Assert.True(attacks >= 3, $"Повторные атаки: {attacks}");
        Assert.True(victim.State.Health < 2000);
    }

    [Theory]
    [InlineData("MELEE_DAGGER", 2)] [InlineData("MELEE_SWORD", 3)] [InlineData("MELEE_UNARMED_HUGE", 10)]
    [InlineData("RANGED_BOW", 15)] [InlineData("RANGED_CROSSBOW", 14)] [InlineData("RANGED_MAGICSTAFF_FIRE", 32)]
    public void ItemAiTypeSurvivesRpgEvaluation(string type, int expected)
    {
        var item = TestWorld.Node("weapon_test", ("RPGCLASS", "melee"), ("AI_TYPE", type));
        var parsed = Assert.IsAssignableFrom<RpgItem>(new RpgFactory(TemplateLibrary.FromNodes([item])).Create("weapon_test"));
        Assert.Equal(type, parsed.AiType); Assert.Equal(expected, AiWeaponRules.Class(parsed.AiType));
    }
    [Theory]
    [InlineData(false, 20)] [InlineData(true, 5)]
    public void InitialNpcSelectionUsesTypeWhilePlayerKeepsFirstWeapon(bool player, int expected)
    {
        var (world, character) = ArmedWorld(player);
        world.Simulate();
        Assert.Equal(expected, character.Rpg.Inventories[0].Equipped!.ItemType);
        Assert.Equal(expected == 20 ? "XMD:weapons\\bow" : "XMD:weapons\\sword", world.Resources.NameOf(character.State.WeaponModel));
    }
    [Fact]
    public void WaitDoesNotMakeTheEquippedWeaponUnusableAndMutationFollowsInventoryIdentity()
    {
        var (world, character) = ArmedWorld(false); world.Simulate();
        var old = Assert.IsType<AiWeapon>(character.Brain.Weapon);
        character.Rpg.Attribute("wait").Current = 12;
        Assert.True(old.Usable);
        var replacement = Assert.IsType<RpgWeapon>(new RpgFactory(world.Files.RpgTemplates).Create("weapon_replacement"));
        Assert.True(character.Rpg.GiveItem(replacement).Accepted);
        character.Brain.RefreshWeapons();
        Assert.NotSame(old, character.Brain.Weapon); Assert.Same(replacement, character.Brain.Weapon!.Item);
        Assert.Equal(-1, old.AttackCounter); Assert.Equal(ObjectReference.None, old.Target);
    }
    [Fact]
    public void RuntimeSwitchUsesSwordRatingInsteadOfTheSmallestDaggerItemType()
    {
        var (world, npc) = ArmedWorld(false); world.Simulate();
        Assert.True(npc.Brain.SwitchWeapon(2));
        var command = Assert.Single(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Command);
        Assert.Equal(ControlCommands.Weapon, command[0]); Assert.Equal(5, command[1]);
    }
    [Fact]
    public void SelectionUsesSuitabilityAndPreservesCurrentOnEqualRatings()
    {
        (int Class, bool Usable, int Rating)[] items = [(2, true, 0), (14, true, 90), (3, true, 40)];
        Assert.Equal(1, AiWeaponRules.SelectIndex(items, 2, 0));
        Assert.Equal(2, AiWeaponRules.SelectIndex(items, 1, 2));
        items[1] = (14, false, 100); Assert.Equal(2, AiWeaponRules.SelectIndex(items, 1, 0));
        items[0] = (2, true, 40); Assert.Equal(2, AiWeaponRules.SelectIndex(items, 2, 0));
        Assert.Equal(0, AiWeaponRules.SelectIndex(items, -1, 0));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AutomaticNpcMeleeUsesRealAttackWindowsAndDamagesEnemy(bool unarmed)
    {
        var (world, _, attacker, victim) = CombatTests.MeleeWorld(true, unarmed, npcAttacker: true);
        attacker.Ai.Evaluate("AI_SKILL", "100"); attacker.Ai.Evaluate("AI_REACTION", "0");
        attacker.Brain.SetPersonality(AiPersonalityKind.Berserker);
        world.Send(victim.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        var frames = new List<ControlButtons>();
        var maximumCost = 0;
        for (var i = 0; i < 60; i++) { world.Simulate(); frames.Add(attacker.State.Buttons); maximumCost = Math.Max(maximumCost, attacker.Brain.Cost); }
        Assert.Contains(frames, buttons => (buttons & ControlButtons.Attack) != 0);
        Assert.True(victim.Rpg.Attribute("health").Current < 100);
        Assert.Equal(10, maximumCost);
    }
    [Theory]
    [InlineData(AiBehaviourKind.Escape)] [InlineData(AiBehaviourKind.Ambush)]
    public void MissingEscapePointAndPassiveAmbushDoNotCrash(AiBehaviourKind behaviour)
    {
        var (world, npc) = ArmedWorld(false); npc.Brain.SetPersonality(AiPersonalityKind.Passive); npc.Brain.SetBehaviour(behaviour, "missing");
        for (var i = 0; i < 20; i++) { world.Simulate(); }
        Assert.False(npc.IsDestroyed); Assert.Equal(behaviour, npc.Brain.Behaviour);
    }
    [Fact]
    public void RefugeDistanceWeightDoesNotWrapAtSixteenBits()
    {
        Assert.True(AiCombatRules.ThreatWeight(2304) > AiCombatRules.ThreatWeight(65536 + 2304));
        Assert.True(AiCombatRules.ThreatWeight(65536 + 2304) >= AiCombatRules.ThreatWeight(1000000));
    }
    [Fact]
    public void BothMeleeQueuesAreIndependentAndDeathReleasesAllActivity()
    {
        var (world, npc) = ArmedWorld(false); world.Simulate();
        var service = AiWorld.Of(world); var reference = world.Reference(npc.Index);
        Assert.True(service.EnemyMelee.Request(reference, 255, world.Tick));
        Assert.True(service.AllyMelee.Request(reference, 255, world.Tick));
        Assert.True(service.Pursuits.Request(reference, 255, world.Tick));
        npc.Brain.Died();
        Assert.DoesNotContain(service.EnemyMelee.Holders, h => h.Owner == reference);
        Assert.DoesNotContain(service.AllyMelee.Holders, h => h.Owner == reference);
        Assert.DoesNotContain(service.Pursuits.Holders, h => h.Owner == reference);
    }
    [Fact]
    public void ClearingScriptCancelsHeldBowWithoutDiscardingTargetKnowledge()
    {
        var (world, npc) = ArmedWorld(false); world.Simulate();
        var target = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy", ("CLASSNAME", "Character"), ("ORIGIN", "200,0,1")))]);
        var weapon = Assert.IsType<AiWeapon>(npc.Brain.Weapon);
        npc.Brain.Devices.BeginTick(); Assert.True(weapon.Aim(target, true));
        var reference = weapon.Target; npc.Brain.ClearScript();
        npc.Brain.Devices.BeginTick(); weapon.Tick();
        Assert.Equal(reference, weapon.Target); Assert.Null(weapon.AimMatrix);
        Assert.DoesNotContain(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Buttons && (r.UInt32(0) & (uint)ControlButtons.Attack) != 0);
    }
    [Fact]
    public void AnInvisibleForcedEnemyIsNotReplacedByAVisibleNearerEnemy()
    {
        var (world, npc) = ArmedWorld(false);
        world.Files.AddXmd(@"XMD:players\forced_target", CombatTests.Model([CombatTests.Box(new Vector3(0, 0, 30), new Vector3(8, 8, 12), 0)], [Vector3.Zero]));
        CharacterObject Enemy(string name, int x) => Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node(name,
            ("CLASSNAME", "Character"), ("TARGETNAME", name), ("ORIGIN", $"{x},0,1"), ("PHYS_NOGRAVITY", "1"), ("MODEL", @"players\forced_target"), ("TEAM", "1"), ("AI_PERSONALITY", "Passive"), ("AI_ONSTART_PAUSE", "1")))]);
        var near = Enemy("near", 100); var far = Enemy("far", 400);
        world.Create(TestWorld.Node("wall", ("CLASSNAME", "Static"), ("ORIGIN", "250,0,150"),
            ("PHYSPRIM0", "BOX,10,200,150,0,0,0,,PHYSMODEL+PHYSOBJECT,CHARACTER")));
        npc.Brain.SetBehaviour(AiBehaviourKind.Engage, "far");
        for (var i = 0; i < 20; i++)
        {
            world.Simulate(); Assert.True(npc.Brain.Knowledge.Los(near), $"tick={i}, own={npc.Core.Position}, near={near.Core.Position}, far={far.Core.Position}"); Assert.False(npc.Brain.Knowledge.Los(far));
            Assert.Equal(world.Reference(far.Index), npc.Brain.Target); Assert.Equal(world.Reference(far.Index), npc.Brain.Weapon!.Target);
        }
    }
    [Fact]
    public void MeleeCanStrikeInsideItsMinimumRatingDistance()
    {
        var (world, npc) = ArmedWorld(false); world.Simulate();
        var target = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy", ("CLASSNAME", "Character"), ("ORIGIN", "20,0,1")))]);
        npc.Rpg.Inventories[0].Select(5, npc.Rpg); npc.Rpg.Inventories[0].Switch(); npc.Brain.RefreshWeapons();
        Assert.True(npc.Brain.Weapon!.InRange(target)); Assert.True(npc.Brain.Weapon.Rating(target) >= 100);
    }
    [Theory]
    [InlineData(-1, AiManeuver.Charge)] [InlineData(0, AiManeuver.Charge)] [InlineData(9, AiManeuver.Charge)]
    [InlineData(10, AiManeuver.Dodge)] [InlineData(11, AiManeuver.Dodge)]
    public void RiposteChangesToDodgeOnlyAfterTenAttackTicks(int counter, AiManeuver expected)
    { Assert.Equal(expected, AiCombatRules.Riposte(counter)); }
    [Theory]
    [InlineData(AiPersonalityKind.Passive, false)] [InlineData(AiPersonalityKind.Normal, false)]
    [InlineData(AiPersonalityKind.Coward, false)] [InlineData(AiPersonalityKind.Berserker, false)]
    [InlineData(AiPersonalityKind.Passive, true)]
    public void ScriptedAggressionBypassesPersonalityButRespectsWeaponWait(AiPersonalityKind personality, bool always)
    {
        var (world, npc) = ArmedWorld(false); AiWorld.Of(world).ScriptOnly = true; world.Simulate();
        npc.Rpg.Select(0, 5);
        for (var tick = 0; tick < 20; tick++) { world.Simulate(); }
        Assert.True(npc.Brain.Weapon!.Melee); npc.Brain.SetPersonality(personality);
        npc.Ai.Evaluate("AI_REACTION", "0"); npc.Ai.Evaluate("AI_SKILL", "0");
        var enemy = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy", ("CLASSNAME", "Character"), ("TARGETNAME", "ENEMY"), ("ORIGIN", "50,0,1"),
            ("PHYS_NOGRAVITY", "1"), ("PHYS_GHOST", "1"), ("TEAM", "1")))]);
        npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted | AiFact.Detected, true);
        Assert.True(npc.Brain.Knowledge.Enemy(enemy));
        if (always) { npc.Ai.Evaluate("AI_USEFLAGS", "alwaysaggressive"); }
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, always ? 2 : 36, Data: "ENEMY"));
        npc.Rpg.Attribute("wait").Current = 10; world.Simulate();
        Assert.Equal(ControlButtons.None, npc.State.Buttons & ControlButtons.Attack);
        npc.Rpg.Attribute("wait").Current = 0; world.Simulate();
        Assert.NotEqual(ControlButtons.None, npc.State.Buttons & ControlButtons.Attack);
    }

    [Theory]
    [InlineData(0, false)] [InlineData(1, false)]
    [InlineData(0, true)] [InlineData(1, true)]
    public void AggressiveOrderDoesNotAttackAlliedActivatorAndStillFindsEnemies(int playerSlot, bool named)
    {
        var (world, npc) = ArmedWorld(false); AiWorld.Of(world).ScriptOnly = true;
        world.Send(npc.Index, new ObjectMessage(GameMessages.SetTeam, 0)); world.Simulate();
        npc.Rpg.Select(0, 5);
        for (var tick = 0; tick < 20; tick++) { world.Simulate(); }
        Assert.True(npc.Brain.Weapon!.Melee);
        var player = world.AddPlayer(playerSlot);
        var ally = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("PLAYER", ("CLASSNAME", "Character"),
            ("TARGETNAME", "PLAYER"), ("ORIGIN", "50,0,1"), ("PHYS_NOGRAVITY", "1"), ("PHYS_GHOST", "1"), ("TEAM", "0")), parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, ally.Index);
        // Kam-Zara: у команды 36 без строки P1 содержит игрока, запустившего цепочку путей.
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 36, ally.Index, npc.Index, Data: named ? "PLAYER" : null));
        npc.Rpg.Attribute("wait").Current = 0; world.Simulate();
        Assert.Equal(ControlButtons.None, npc.State.Buttons & ControlButtons.Attack);
        Assert.NotEqual(world.Reference(ally.Index), npc.Brain.Weapon.Target);
        Assert.False(npc.Brain.Knowledge.Enemy(ally));
        var enemy = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("ENEMY", ("CLASSNAME", "Character"),
            ("ORIGIN", "60,0,1"), ("PHYS_NOGRAVITY", "1"), ("PHYS_GHOST", "1"), ("TEAM", "1")))]);
        npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted | AiFact.Detected, true);
        npc.Rpg.Attribute("wait").Current = 0; world.Simulate();
        Assert.Equal(world.Reference(enemy.Index), npc.Brain.Weapon.Target);
        Assert.NotEqual(ControlButtons.None, npc.State.Buttons & ControlButtons.Attack);
    }

    [Theory]
    [InlineData(AiPersonalityKind.Normal, AiBehaviourKind.Engage, true)]
    [InlineData(AiPersonalityKind.Berserker, AiBehaviourKind.Engage, true)]
    [InlineData(AiPersonalityKind.Passive, AiBehaviourKind.Ambush, false)]
    public void RangedEngageEvadesMeleeThreatAccordingToPersonality(AiPersonalityKind personality, AiBehaviourKind behaviour, bool expectedMovement)
    {
        var (world, npc) = ArmedWorld(false);
        world.Files.AddXmd(@"XMD:players\melee_threat", CombatTests.Model(
            [CombatTests.Box(new Vector3(0, 0, 30), new Vector3(8, 8, 12), 0)], [Vector3.Zero]));
        var enemy = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy", ("CLASSNAME", "Character"),
            ("TARGETNAME", "ENEMY"), ("ORIGIN", "40,0,1"), ("PHYS_NOGRAVITY", "1"),
            ("MODEL", @"players\melee_threat"), ("AI_ONSTART_PAUSE", "1"), ("TEAM", "1")))]);
        enemy.Rpg.GiveItem(Assert.IsAssignableFrom<RpgItem>(new RpgFactory(world.Files.RpgTemplates).Create("weapon_sword")));
        enemy.Rpg.Select(0, 5); enemy.Rpg.Attribute("wait").Current = 0; enemy.Rpg.Tick();
        npc.Ai.Evaluate("AI_SKILL", "0"); npc.Ai.Evaluate("AI_REACTION", "0");
        npc.Brain.SetPersonality(personality); npc.Brain.SetBehaviour(behaviour, "ENEMY");
        var moved = false;
        for (var i = 0; i < 30; i++)
        {
            enemy.Rpg.Attribute("wait").Current = 10;
            npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted | AiFact.Detected | AiFact.Attacking | AiFact.SpotsUs, true);
            world.Simulate(); Assert.True(npc.Brain.Knowledge.Los(enemy));
            moved |= npc.State.Move.LengthSquared() > 0;
        }
        Assert.Equal(15, npc.Brain.Weapon!.Class); Assert.Equal(expectedMovement, moved);
    }

    [Theory]
    [InlineData(AiPersonalityKind.Normal, false, true, false, 0, -1, 1, true)]
    [InlineData(AiPersonalityKind.Normal, false, false, true, 0, -1, 1, true)]
    [InlineData(AiPersonalityKind.Normal, false, false, false, 31, 11, 1, true)]
    [InlineData(AiPersonalityKind.Normal, false, false, false, 30, 11, 0, false)]
    [InlineData(AiPersonalityKind.Normal, false, false, false, 0, -1, 0, false)]
    [InlineData(AiPersonalityKind.Normal, false, false, false, 0, 0, 0.19, true)]
    [InlineData(AiPersonalityKind.Normal, false, false, false, 0, 10, 0.2, false)]
    [InlineData(AiPersonalityKind.Normal, true, false, false, 0, -1, 0.89, true)]
    [InlineData(AiPersonalityKind.Normal, true, false, false, 0, -1, 0.9, false)]
    [InlineData(AiPersonalityKind.Sneaker, false, true, false, 0, -1, 1, true)]
    [InlineData(AiPersonalityKind.Coward, false, false, false, 0, -1, 1, true)]
    [InlineData(AiPersonalityKind.Berserker, false, true, false, 0, -1, 0, false)]
    [InlineData(AiPersonalityKind.Berserker, false, false, true, 0, -1, 1, true)]
    [InlineData(AiPersonalityKind.Passive, true, true, true, 100, 5, 0, false)]
    public void RangedEvasionPreservesOriginalPersonalityBranches(AiPersonalityKind personality, bool evading,
        bool melee, bool ranged, int wait, int counter, double random, bool expected)
    { Assert.Equal(expected, AiCombatRules.RangedEvade(personality, evading, melee, ranged, wait, counter, () => random)); }

    [Fact]
    public void NpcSpawnedWithCrossbowHasNoShield()
    {
        var bow = TestWorld.Node("weapon_lightxbow", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_CROSSBOW"), ("ITEMTYPE", "0x21"));
        var shield = TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([bow, shield]));
        files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0"))]);
        var node = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_LIGHTXBOW", ""), ("ITEM0", "shield_test"));
        rpg.Value = "char";
        node.Add(rpg);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(node)]);
        for (var tick = 0; tick < 40; tick++) { world.Simulate(); }
        Assert.IsType<RpgWeapon>(npc.Rpg.Inventories[0].Equipped);
        Assert.Null(npc.Rpg.Inventories[1].Equipped);
        Assert.Equal(0, npc.State.ShieldModel);
    }

    // ReviewV2 #138: NPC с арбалетом summon-класса выбирает предпочтительные болты.
    [Fact]
    public void NpcWithSummonCrossbowSelectsPreferredBolts()
    {
        var xbow = TestWorld.Node("weapon_lightxbow", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_CROSSBOW"),
            ("ITEMTYPE", "0x21"), ("LINKEDITEMTYPES", "0x110,0x111"));
        var burst = TestWorld.Node("bolt_burst", ("RPGCLASS", "ammo"), ("AI_TYPE", "AMMO_BURST"),
            ("ITEMTYPE", "0x110"), ("NUMITEMS", "10"));
        var sniper = TestWorld.Node("bolt_sniper", ("RPGCLASS", "ammo"), ("AI_TYPE", "AMMO_SNIPER"),
            ("ITEMTYPE", "0x111"), ("NUMITEMS", "10"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([xbow, burst, sniper]));
        files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0"))]);
        var node = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_LIGHTXBOW", ""), ("ITEM1", "bolt_burst"), ("ITEM1", "bolt_sniper"));
        rpg.Value = "char";
        node.Add(rpg);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(node)]);
        Assert.Equal(0x21, npc.Rpg.Inventories[0].Equipped?.ItemType);
        for (var tick = 0; tick < 80 && npc.Rpg.Inventories[1].Equipped?.ItemType != 0x111; tick++) { world.Simulate(); }
        Assert.Equal(0x111, npc.Rpg.Inventories[1].Equipped?.ItemType);
    }

    // ReviewV4 #242 (#180): the loop that replaced OrderByDescending keeps its tie rule - of
    // equal kinds the first stack in the inventory wins - and a better kind still wins later.
    [Theory]
    [InlineData("bolt_a", "AMMO_BURST", "bolt_b", "AMMO_BURST", 0x110)]
    [InlineData("bolt_b", "AMMO_BURST", "bolt_a", "AMMO_BURST", 0x111)]
    [InlineData("bolt_a", "AMMO_BURST", "bolt_b", "AMMO_BURST_FIRE", 0x111)]
    [InlineData("bolt_b", "AMMO", "bolt_a", "AMMO", 0x111)]
    public void NpcAmmunitionChoiceKeepsInventoryOrderOnEqualKinds(string first, string firstKind, string second, string secondKind, int expected)
    {
        var kinds = new Dictionary<string, string> { [first] = firstKind, [second] = secondKind };
        var xbow = TestWorld.Node("weapon_lightxbow", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_CROSSBOW"),
            ("ITEMTYPE", "0x21"), ("LINKEDITEMTYPES", "0x110,0x111"));
        var a = TestWorld.Node("bolt_a", ("RPGCLASS", "ammo"), ("AI_TYPE", kinds["bolt_a"]), ("ITEMTYPE", "0x110"), ("NUMITEMS", "10"));
        var b = TestWorld.Node("bolt_b", ("RPGCLASS", "ammo"), ("AI_TYPE", kinds["bolt_b"]), ("ITEMTYPE", "0x111"), ("NUMITEMS", "10"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([xbow, a, b]));
        files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0"))]);
        var node = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_LIGHTXBOW", ""), ("ITEM1", first), ("ITEM1", second));
        rpg.Value = "char";
        node.Add(rpg);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(node)]);
        Assert.Equal([first.ToUpperInvariant(), second.ToUpperInvariant()], npc.Rpg.Inventories[1].Items.Select(item => item.Name.ToUpperInvariant()));
        for (var tick = 0; tick < 40; tick++) { world.Simulate(); }
        Assert.Equal(expected, npc.Rpg.Inventories[1].Equipped?.ItemType);
    }

    [Theory]
    [InlineData("bow", "RANGED_BOW", "0x20", "0x120", "ammo_test")]
    [InlineData("summon", "RANGED_CROSSBOW", "0x21", "0x110", "ammo_test")]
    public void NpcReturningToMeleeRecoversTheShieldRemovedByTwoHands(string weaponClass, string aiType, string weaponType, string ammoType, string? expectedOffHand)
    {
        var sword = TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"));
        var ranged = TestWorld.Node("weapon_ranged", ("RPGCLASS", weaponClass), ("AI_TYPE", aiType), ("ITEMTYPE", weaponType), ("LINKEDITEMTYPES", ammoType));
        var ammo = TestWorld.Node("ammo_test", ("RPGCLASS", "ammo"), ("ITEMTYPE", ammoType), ("NUMITEMS", "10"));
        var shield = TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"), ("FLAGS", "canblock"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([sword, ranged, ammo, shield]));
        files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0"))]);
        var node = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_SWORD", ""), ("WEAPON_RANGED", ""), ("ITEM0", "shield_test"), ("ITEM1", "ammo_test"));
        rpg.Value = "char";
        node.Add(rpg);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(node)]);
        for (var tick = 0; tick < 40 && npc.Rpg.Inventories[0].Equipped?.Name != "WEAPON_RANGED"; tick++) { world.Simulate(); }
        Assert.Equal("WEAPON_RANGED", npc.Rpg.Inventories[0].Equipped?.Name);
        // Лук и summon-арбалет подбирают боеприпасы через AiSelectAmmo (#138).
        Assert.Equal(expectedOffHand, npc.Rpg.Inventories[1].Equipped?.Name);

        // Решение ИИ выбирает меч (режим 2 — только ближний бой).
        Assert.True(npc.Brain.SwitchWeapon(2));
        npc.Brain.Devices.ResetItem(0);
        // Команда прод ставится в кадр mid-tick и живёт 1 тик; поставленная извне тика
        // стирается в BeginTick, поэтому доставляем ту же команду с hold 2 — путь
        // кадр устройств -> Rpg.Select -> Tick -> OnSwitched тот же, что в бою.
        Assert.True(npc.Brain.Devices.Item(0, ControlRecord.Command(ControlCommands.Weapon, [(byte)5]), false, ticks: 2));
        for (var tick = 0; tick < 80 && npc.Rpg.Inventories[0].Equipped?.Name != "WEAPON_SWORD"; tick++) { world.Simulate(); }
        Assert.Equal("WEAPON_SWORD", npc.Rpg.Inventories[0].Equipped?.Name);
        Assert.Equal("shield_test", npc.Rpg.Inventories[1].Equipped?.Name);
        Assert.NotEqual(0, npc.State.ShieldFlags & CharacterItemFlags.CanBlock);
    }

    private static (ServerWorld World, CharacterObject Character) ArmedWorld(bool player)
    {
        var sword = TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"), ("MODEL", @"weapons\sword"));
        var bow = TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("AI_TYPE", "RANGED_BOW"), ("ITEMTYPE", "20"), ("MODEL", @"weapons\bow"));
        var replacement = TestWorld.Node("weapon_replacement", ("RPGCLASS", "bow"), ("AI_TYPE", "RANGED_BOW"), ("ITEMTYPE", "20"));
        var dagger = TestWorld.Node("weapon_dagger", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_DAGGER"), ("ITEMTYPE", "2"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([sword, bow, replacement, dagger]));
        files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var node = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_SWORD", ""), ("WEAPON_BOW", ""), ("WEAPON_DAGGER", "")); rpg.Value = "char"; node.Add(rpg);
        var slot = player ? world.AddPlayer(0).Slot : -1;
        var character = Assert.IsType<CharacterObject>(world[world.Create(node, parameters: slot >= 0 ? [slot] : [])]);
        if (slot >= 0) { world.SetPlayerObject(slot, character.Index); }
        return (world, character);
    }
}
