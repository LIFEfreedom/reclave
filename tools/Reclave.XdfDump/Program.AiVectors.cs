using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Reclave.Engine.Server;
using Reclave.Game.Server.AI;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static void CheckAiVectors(string directory)
    {
        (string Name, int Count)[] sets = [("activation", 40), ("lod", 72), ("tokens", 20), ("enemy_ally", 295),
            ("kb_timer", 87), ("detected", 57), ("spotted", 28), ("spot_us", 58), ("attacking", 80),
            ("los", 6), ("awareness", 52), ("visibility", 120), ("movefactor", 216), ("sight", 88), ("hearing", 75),
            ("movetowards", 77), ("stuck", 10), ("trace_points", 4), ("keys", 102), ("priority", 60), ("init", 4), ("damage", 12), ("peaceful", 30),
            ("acc_delta", 452), ("acc_fire", 24), ("acc_tick", 159), ("aim_spread", 79), ("blockable", 48), ("bow", 76), ("melee", 67), ("personality_choice", 1440), ("weapon_score", 42), ("combat_situation", 300), ("script_orders", 26), ("spawn_index", 8), ("weapon_follow", 32), ("weapon_switch", 16), ("combat_riposte", 9)];
        var total = 0; var corrected = 0;
        foreach (var (name, expectedCount) in sets)
        {
            var count = 0;
            foreach (var line in File.ReadLines(Path.Combine(directory, name + ".jsonl")))
            {
                using var document = JsonDocument.Parse(line); var row = document.RootElement;
                Require(row.GetProperty("set").GetString() == name, $"{name}: чужой набор");
                Require(row.GetProperty("fpcw").GetString() == "0x27f", $"{name}: нужен исходный FPCW 0x27f");
                var label = $"{name}/{row.GetProperty("case_no")}/{row.GetProperty("case").GetString()}";
                try { corrected += CheckAiVector(name, row, label); }
                catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or ArgumentException)
                { throw new InvalidDataException(label + ": неподдерживаемая запись", e); }
                count++;
            }
            Require(count == expectedCount, $"{name}: {count} записей вместо {expectedCount}; обновить матрицу явно");
            total += count; Console.WriteLine($"ai-check: {name} {count}/{count}");
        }
        Require(total == 4371, $"ai-check: требуется 4371 записей, прочитано {total}");
        Console.WriteLine($"ai-check: 38 наборов, {total}/{total}; {corrected} ожидаемых различий Р15");
    }
    private static int AiInt(JsonElement value) => value.ValueKind == JsonValueKind.String
        ? Convert.ToInt32(value.GetString()!.Replace("0x", "", StringComparison.OrdinalIgnoreCase), 16) : unchecked((int)value.GetInt64());
    private static float AiFloat(JsonElement value) => value.ValueKind == JsonValueKind.Object
        ? BitConverter.Int32BitsToSingle(AiInt(value.GetProperty("hex"))) : value.GetSingle();
    private static Vector3 AiVector(JsonElement value) => new(AiFloat(value[0]), AiFloat(value[1]), AiFloat(value[2]));
    private static bool AiBool(JsonElement input, string name) => input.TryGetProperty(name, out var value)
        && (value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : AiInt(value) != 0);
    private static void AiEqual(bool value, JsonElement expected, string label) => Require(value == (AiInt(expected) != 0), label);
    private static void AiNear(double value, JsonElement expected, string label, bool wide = false)
    {
        var target = expected.ValueKind == JsonValueKind.Object ? expected.GetProperty("v").GetDouble() : expected.GetDouble();
        var tolerance = wide ? Math.Max(1e-15, Math.Abs(target) * 4e-15) : Math.Max(1e-7, Math.Abs(target) * 2e-7);
        Require(double.IsFinite(value) && Math.Abs(value - target) <= tolerance, $"{label}: {value:R} != {target:R}");
    }
    private static void AiPoint(Vector3 value, JsonElement expected, string label)
    { AiNear(value.X, expected[0], label + "/x"); AiNear(value.Y, expected[1], label + "/y"); AiNear(value.Z, expected[2], label + "/z"); }
    private static int CheckAiVector(string name, JsonElement row, string label)
    {
        var input = row.GetProperty("in"); var output = row.GetProperty("out");
        var draws = row.GetProperty("calls").GetProperty("draws").EnumerateArray().Select(AiInt).ToArray(); var drawn = 0;
        double Random() { Require(drawn < draws.Length, label + ": лишний случайный бросок"); return draws[drawn++] * 0.000030518509447574615; }
        var corrected = 0;
        switch (name)
        {
            case "acc_delta": case "acc_fire": case "acc_tick": case "aim_spread": case "blockable": case "bow": case "melee":
                corrected += CheckAiWeaponVector(name, input, output, label, Random); break;
            case "spawn_index": case "weapon_follow": case "weapon_switch":
                corrected += CheckAiWeaponLifecycleVector(name, input, output, label); break;
            case "script_orders": CheckAiScriptOrderVector(input, output, label); break;
            case "combat_riposte":
                Require((int)AiCombatRules.Riposte(AiInt(input.GetProperty("counter"))) == AiInt(output.GetProperty("maneuver")), label + "/riposte"); break;
            case "combat_situation":
                var situation = AiCombatRules.Situation(input.GetProperty("bearing").GetDouble(), input.GetProperty("motion_squared").GetDouble(),
                    input.GetProperty("motion_bearing").GetDouble(), AiBool(input, "attacking"), AiBool(input, "blocking"));
                Require(situation.Movement == AiInt(output.GetProperty("movement")) && situation.Facing == AiInt(output.GetProperty("facing")), label + "/situation"); break;
            case "weapon_score":
                var handlers = input.GetProperty("handlers").EnumerateArray().ToArray();
                var initialIndex = AiWeaponRules.InitialIndex(handlers.Select(h => AiInt(h.GetProperty("class_id"))).ToArray());
                Require((initialIndex < 0 ? -1 : AiInt(handlers[initialIndex].GetProperty("item_type"))) == AiInt(output.GetProperty("item_type")), label + "/initial ITEMTYPE"); break;
            case "personality_choice":
                var chosen = AiCombatRules.Choose((AiPersonalityKind)AiInt(input.GetProperty("personality")),
                    (AiManeuver)AiInt(input.GetProperty("current")), AiInt(input.GetProperty("movement")),
                    AiInt(input.GetProperty("facing")), input.GetProperty("configured").EnumerateArray().Select(AiInt).ToArray(), Random);
                Require((int)chosen == AiInt(output.GetProperty("maneuver")), label + "/maneuver"); break;
            case "peaceful":
                Require(input.GetProperty("behaviour").GetString() == "Follow", label + "/behaviour");
                var followDistance = AiFloat(input.GetProperty("distance"));
                var followSpeed = AiCore.FollowSpeed((double)followDistance * followDistance,
                    AiFloat(input.GetProperty("idle_speed")), AiFloat(input.GetProperty("motion")));
                AiNear(followSpeed, output.GetProperty("speed"), label + "/speed");
                Require((followDistance <= 100) == output.GetProperty("idle").GetBoolean(), label + "/idle");
                break;
            case "init":
                var initialized = new AiConfiguration();
                initialized.Evaluate("AI_AWARENESS", input.GetProperty("awareness").GetString()!);
                initialized.Evaluate("AI_SIGHTRANGE", input.GetProperty("sight").GetString()!);
                initialized.Evaluate("AI_HEARINGRANGE", input.GetProperty("hearing").GetString()!);
                foreach (var (property, configKey) in new[] { ("activation", "AI_ACTIVATIONRANGE"), ("heading", "AI_DEFAULTHEADING"), ("idle", "AI_IDLESPEED") })
                { if (input.GetProperty(property).ValueKind != JsonValueKind.Null) { initialized.Evaluate(configKey, input.GetProperty(property).GetRawText()); } }
                initialized.Initialize(AiFloat(input.GetProperty("base")));
                var originalRange = output.GetProperty("activation_squared");
                var expectedRange = input.GetProperty("activation").ValueKind == JsonValueKind.Null ? AiFloat(originalRange)
                    : AiFloat(input.GetProperty("activation")) * AiFloat(input.GetProperty("activation"));
                Require(initialized.ActivationRange * initialized.ActivationRange == expectedRange, label + "/range");
                var originalHeading = AiFloat(output.GetProperty("heading"));
                Require(originalHeading == float.MaxValue, label + "/original heading");
                if (input.GetProperty("heading").ValueKind == JsonValueKind.Null) { Require(initialized.DefaultHeading is null, label + "/heading"); }
                else { Require(initialized.DefaultHeading!.Value == (float)(input.GetProperty("heading").GetDouble() * 0.0027777778f), label + "/heading"); corrected++; }
                if (input.GetProperty("activation").ValueKind != JsonValueKind.Null) { corrected++; }
                AiNear(initialized.IdleSpeed, output.GetProperty("idle"), label + "/idle");
                AiNear(initialized.MaxSpeed, output.GetProperty("max"), label + "/max");
                Require(AiCore.InitialTick(Random) == AiInt(output.GetProperty("tick")), label + "/initial tick");
                break;
            case "damage":
                var damagedLod = AiCore.LodTransition(3, AiInt(input.GetProperty("lod")), 0, AiInt(input.GetProperty("tick")), true, Random);
                Require(damagedLod.Lod == AiInt(output.GetProperty("lod")) && damagedLod.Until == AiInt(output.GetProperty("until")), label + "/lod");
                Require(AiInt(output.GetProperty("activation")) == 2, label + "/activation");
                Require((AiBool(input, "valid") ? (int)AiCore.DamageFacts : 0) == AiInt(output.GetProperty("flags")), label + "/facts");
                Require(AiInt(output.GetProperty("damaged")) == (AiInt(input.GetProperty("amount")) != 0 ? 1 : 0), label + "/damage signal");
                Require(AiBool(input, "valid") == (AiInt(output.GetProperty("alarm")) != 0), label + "/alarm signal");
                break;
            case "priority":
                var behaviour = Enum.Parse<AiBehaviourKind>(input.GetProperty("behaviour").GetString()!);
                var priority = AiCore.CalculatePriority(Vector3.Zero, input.GetProperty("cameras").EnumerateArray().Select(AiVector).ToArray(),
                    behaviour, AiBool(input, "leader"), false, false);
                Require(priority == AiInt(output.GetProperty("priority")), label + "/priority"); break;
            case "keys":
                var config = new AiConfiguration(); var key = input.GetProperty("key").GetString()!;
                Require(config.Evaluate(key, input.GetProperty("value").GetString()!), label + "/accepted");
                double keyValue = key switch
                {
                    "AI_AWARENESS" => config.Awareness, "AI_SIGHTRANGE" => config.SightRange, "AI_HEARINGRANGE" => config.HearingRange,
                    "AI_FOV" => config.FieldOfView, "AI_SIGHT" => config.Sight, "AI_HEARING" => config.Hearing,
                    "AI_REACTION" => config.ReactionTicks, "AI_DEFAULTHEADING" => config.DefaultHeading!.Value,
                    "AI_ACTIVATIONRANGE" => (float)((double)config.ActivationRange * config.ActivationRange),
                    "AI_ACTIVATIONTIME" => config.ActivationTicks, "AI_IDLESPEED" => config.IdleSpeed, "AI_EVADESPEED" => config.EvadeSpeed,
                    "AI_MAXSPEED" => config.MaxSpeed, "AI_DESTROYTIMER" or "AI_LIFETIMER" => config.Seconds(key),
                    "AI_LIFEDRAIN" => config.LifeDrain.Amount, "AI_RANK" => config.Rank,
                    _ => throw new InvalidDataException(label + ": неизвестный ключ"),
                };
                AiNear(keyValue, output.GetProperty("value"), label + "/value");
                if (key == "AI_LIFEDRAIN") { Require(config.LifeDrain.Period == AiInt(output.GetProperty("period")), label + "/period"); }
                break;
            case "enemy_ally":
                if (row.GetProperty("case").GetString() == "null")
                { AiEqual(false, output.GetProperty("enemy"), label); AiEqual(false, output.GetProperty("ally"), label); break; }
                var valid = !AiBool(input, "same_index") && (AiInt(input.GetProperty("flags")) & 0xc0000) == 0;
                AiEqual(valid && AiKnowledge.Enemy(AiInt(input.GetProperty("my_team")), AiInt(input.GetProperty("its_team"))), output.GetProperty("enemy"), label + "/enemy");
                AiEqual(valid && AiKnowledge.Ally(AiInt(input.GetProperty("my_team")), AiInt(input.GetProperty("its_team"))), output.GetProperty("ally"), label + "/ally");
                break;
            case "awareness":
                AiEqual(AiPerception.Awareness(AiVector(input.GetProperty("owner")), AiVector(input.GetProperty("target")), AiFloat(input.GetProperty("awareness"))), output.GetProperty("al"), label); break;
            case "visibility":
                var targetStep = 100f - (100f - AiFloat(input.GetProperty("tgt_speed")));
                var ownStep = AiFloat(input.GetProperty("own_speed"));
                AiNear(AiKnowledge.Visibility(ownStep * ownStep, targetStep * targetStep, AiBool(input, "inv_word"), (AiInt(input.GetProperty("stealth")) & 0x100) != 0), output.GetProperty("st0"), label, true); break;
            case "sight":
                var target = AiVector(input.GetProperty("tgt_pos")); var previous = AiVector(input.GetProperty("tgt_prev"));
                var own = AiFloat(input.GetProperty("own_speed"));
                var visibility = AiKnowledge.Visibility(own * own, (float)AiPerception.DistanceSquared(target, previous), AiBool(input, "inv_word"), (AiInt(input.GetProperty("stealth")) & 0x100) != 0);
                AiEqual(AiPerception.Sight(Vector3.Zero, target, AiVector(input.GetProperty("eye")), AiFloat(input.GetProperty("heading")),
                    AiFloat(input.GetProperty("sightrange")), AiInt(input.GetProperty("sight")), AiFloat(input.GetProperty("fov_turns")), AiBool(input, "alerted"), visibility, Random,
                    () => AiBool(input, "los")), output.GetProperty("al"), label); break;
            case "hearing":
                var distance = AiFloat(input.GetProperty("dist")); var step = distance - (distance - AiFloat(input.GetProperty("speed")));
                AiEqual(AiPerception.Hearing(AiInt(input.GetProperty("tick")), AiInt(input.GetProperty("hearing")), AiFloat(input.GetProperty("range")), Vector3.Zero, new(distance, 0, 0),
                    0, step * step, AiBool(input, "attacking"), AiBool(input, "tgt_crouch") || (AiInt(input.GetProperty("own_state")) & 15) == 2,
                    () => AiBool(input, "wall"), Random), output.GetProperty("al"), label); break;
            case "movefactor":
                var cache = AiFloat(input.GetProperty("own_cache"));
                var factor = AiPerception.MovementFactor(AiVector(input.GetProperty("own_pos")), AiVector(input.GetProperty("own_prev")), AiVector(input.GetProperty("tgt_pos")), AiVector(input.GetProperty("tgt_prev")),
                    AiFloat(input.GetProperty("base")), AiInt(input.GetProperty("mode")), AiBool(input, "inv_word"), (AiInt(input.GetProperty("stealth")) & 0x100) != 0, ref cache);
                AiNear(factor, output.GetProperty("st0"), label); AiNear(cache, output.GetProperty("own_cache_after"), label + "/cache"); break;
            case "activation":
                var playerCount = AiInt(input.GetProperty("nplayers")); var positions = Enumerable.Range(0, playerCount).Select(i => new Vector3(i == 0 ? AiFloat(input.GetProperty("dist")) : 1000, 0, 0));
                AiEqual(AiCore.ShouldWake(AiInt(input.GetProperty("state")), AiInt(input.GetProperty("tick")), AiBool(input, "block_busy"), Vector3.Zero, 200, positions, _ => true), output.GetProperty("al"), label); break;
            case "lod":
                var tick = AiInt(input.GetProperty("tick"));
                (int Lod, int Until) result;
                if (input.TryGetProperty("lod", out var lod))
                { result = AiCore.LodTransition(AiInt(lod), AiInt(input.GetProperty("cur")), AiInt(input.GetProperty("next_before")), tick, AiBool(input, "force"), Random); }
                else
                { result = tick % 10 == 0 ? AiCore.LodTransition(AiCore.LodFromCost(AiInt(input.GetProperty("active_cost")), AiBool(input, "impaired")), 3, tick - 1, tick, false, Random) : (3, tick - 1); }
                Require(result.Lod == AiInt(output.GetProperty("lod_after")) && result.Until == AiInt(output.GetProperty("next_after")), label + "/LOD"); break;
            case "tokens": CheckAiTokens(row, label); break;
            case "kb_timer": corrected = CheckAiKnowledgeTimer(row, label); break;
            case "los":
                var los = new AiKnowledgeEntry(new(7, 1)); var value = AiVector(input.GetProperty("point")) != new Vector3(float.MaxValue);
                if (row.GetProperty("case").GetString()!.EndsWith("+cached", StringComparison.Ordinal)) { los.Set(AiFact.Los, value); }
                AiEqual(los.Query(AiFact.Los, () => value), output.GetProperty("al"), label);
                if (output.TryGetProperty("kb", out var losKb)) { CheckAiEntry(los, losKb[0], label); } break;
            case "detected":
                if (input.TryGetProperty("kbidx", out _)) { AiEqual(false, output.GetProperty("al"), label); break; }
                var detected = new AiKnowledgeEntry(new(7, 1), (AiFact)AiInt(input.GetProperty("flags_before")), (AiFact)AiInt(input.GetProperty("mask_before")));
                AiEqual(detected.Detected(() => AiBool(input, "aware") || AiBool(input, "hearing") || AiBool(input, "sight")), output.GetProperty("al"), label);
                CheckAiEntry(detected, output.GetProperty("kb")[0], label); break;
            case "spotted":
                var spotted = new AiKnowledgeEntry(new(7, 1), (AiFact)AiInt(input.GetProperty("flags_before"))); var alerts = 0;
                AiEqual(spotted.Spotted(() => AiBool(input, "detected"), () => AiBool(input, "aware"), () => AiBool(input, "sight"),
                    (AiInt(input.GetProperty("stealth")) & 0x100) != 0, AiInt(input.GetProperty("period")), () => alerts++), output.GetProperty("al"), label);
                CheckAiEntry(spotted, output.GetProperty("kb_after")[0], label);
                foreach (var update in output.GetProperty("timer_seq").EnumerateArray())
                { spotted.Tick(AiInt(update.GetProperty("tick"))); CheckAiEntry(spotted, update.GetProperty("kb")[0], label + "/timer"); }
                Require((AiBool(input, "flag2461_before") || alerts > 0) == AiBool(output, "flag2461_after"), label + "/alert"); break;
            case "spot_us":
                var spotsUs = new AiKnowledgeEntry(new(7, 1)); var isAi = AiBool(input, "target_is_ai");
                if (AiBool(input, "hostile")) { spotsUs.Set(AiFact.Hostile, true); spotsUs.Invalidate(AiFact.Hostile); }
                var observes = isAi ? AiBool(input, "their_spotted") : AiFloat(input.GetProperty("dist")) < 100
                    || Math.Abs(AiPerception.Angle(new(AiFloat(input.GetProperty("dist")), 0, 0), Vector3.Zero, .5f - AiFloat(input.GetProperty("angle_turns")))) < .15000001 && AiBool(input, "los");
                AiEqual(spotsUs.SpotsUs(() => isAi || AiBool(input, "detected"), () => observes), output.GetProperty("al"), label);
                var spotsExpected = output.GetProperty("kb")[0];
                Require(((int)spotsUs.Flags & 4) == (AiInt(spotsExpected.GetProperty("flags")) & 4) && (int)spotsUs.Checked == AiInt(spotsExpected.GetProperty("mask")), label + "/kb"); break;
            case "attacking":
                var attack = new AiKnowledgeEntry(new(7, 1));
                var attacks = attack.Query(AiFact.Attacking, () => AiPerception.Attacking(AiBool(input, "attacking"), AiBool(input, "detected"), AiBool(input, "ranged_item"),
                    Vector3.Zero, new(AiFloat(input.GetProperty("dist")), 0, 0), .5f - AiFloat(input.GetProperty("angle_turns")), () => AiBool(input, "los")));
                if (attacks) { attack.Schedule(AiFact.Hostile, true, 0); }
                AiEqual(attacks, output.GetProperty("al"), label); CheckAiEntry(attack, output.GetProperty("kb")[0], label); break;
            case "movetowards":
                var steering = AiCore.MoveCoefficient(AiFloat(input.GetProperty("speed")), AiFloat(input.GetProperty("lim")), AiFloat(input.GetProperty("base")),
                    AiFloat(input.GetProperty("prev_speed")), AiFloat(input.GetProperty("prev_k")), AiBool(input, "look_free") ? AiFloat(input.GetProperty("travelled_or_look")) : 0);
                AiNear(steering.Speed, output.GetProperty("prev_speed"), label + "/speed"); AiNear(steering.Coefficient, output.GetProperty("prev_k"), label + "/coefficient");
                AiPoint(AiBool(input, "look_free") ? new(steering.Move, 0, 0) : AiCore.MoveVector(Vector3.Zero, AiVector(input.GetProperty("target")), AiFloat(input.GetProperty("travelled_or_look")), steering.Move), output.GetProperty("move"), label + "/move");
                if (AiBool(input, "look_free"))
                {
                    var look = AiVector(input.GetProperty("look_off"));
                    var angle = (float)AiPerception.Angle(Vector3.Zero, AiVector(input.GetProperty("target")), look.Z, false);
                    AiPoint(new(0, -look.Y, angle), output.GetProperty("look"), label + "/look");
                    AiPoint(new(look.X, 0, angle + look.Z), output.GetProperty("look2"), label + "/absoluteLook");
                }
                Require(AiInt(output.GetProperty("cost")) == 2, label + "/cost"); break;
            case "stuck":
                var stuck = new AiStuck();
                if (output.TryGetProperty("steps", out var steps))
                {
                    foreach (var item in steps.EnumerateArray())
                    { AiEqual(stuck.Check(AiVector(item.GetProperty("pos")), AiVector(input.GetProperty("waypoint")), true), item.GetProperty("al"), label); CheckAiStuck(stuck, item, label); }
                }
                else
                { AiEqual(stuck.Check(Vector3.Zero, new(100, 0, 0), AiBool(input, "move_free"), AiBool(input, "bypass"), AiVector(input.GetProperty("alt"))), output.GetProperty("al"), label); CheckAiStuck(stuck, output, label); } break;
            case "trace_points":
                var traced = new List<Vector3>();
                var points = Enumerable.Range(0, AiInt(input.GetProperty("npoints"))).Select(i => new Vector3(100, 0, i * 30));
                var found = AiPerception.TracePoints(points, 7, p => { traced.Add(p); return (AiBool(input, "trace_hit") && AiBool(input, "flag1"), AiInt(input.GetProperty("hit_index"))); });
                AiPoint(found, output.GetProperty("out_point"), label);
                Require(traced.Count == output.GetProperty("trace_calls").GetArrayLength(), label + "/traces");
                for (var i = 0; i < traced.Count; i++) { AiPoint(traced[i], output.GetProperty("trace_calls")[i], label); } break;
            default: throw new InvalidDataException(label + ": неизвестный набор");
        }
        Require(drawn == draws.Length, label + ": не все случайные броски использованы");
        return corrected;
    }
    private static void CheckAiEntry(AiKnowledgeEntry entry, JsonElement expected, string label)
    {
        Require((int)entry.Flags == AiInt(expected.GetProperty("flags")) && (int)entry.Checked == AiInt(expected.GetProperty("mask"))
            && (int)entry.Pending == AiInt(expected.GetProperty("pending")) && (entry.PendingValue ? 1 : 0) == AiInt(expected.GetProperty("pval"))
            && entry.Period == AiInt(expected.GetProperty("period")), label + "/запись знаний");
    }
    private static int CheckAiKnowledgeTimer(JsonElement row, string label)
    {
        var input = row.GetProperty("in"); var bytes = Convert.FromHexString(row.GetProperty("out").GetProperty("rec").GetString()!);
        var name = row.GetProperty("case").GetString(); var corrected = 0;
        var entry = new AiKnowledgeEntry(new(7, 1), input.TryGetProperty("flags", out var flags) ? (AiFact)AiInt(flags) : 0,
            input.TryGetProperty("mask", out var mask) ? (AiFact)AiInt(mask) : 0);
        if (input.TryGetProperty("tick", out var tick))
        {
            entry.Tick(AiInt(tick));
            var expectedMask = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(18));
            if ((entry.Flags & AiFact.Detected) == 0 || AiInt(tick) % 100 == 0) { expectedMask &= unchecked((ushort)~128); }
            if ((entry.Flags & AiFact.Detected) != 0 && AiInt(tick) % 100 != 0 && (AiInt(input.GetProperty("mask")) & 128) != 0) { expectedMask |= 128; }
            corrected = expectedMask != BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(18)) ? 1 : 0;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(18), expectedMask);
        }
        else
        {
            if (name is "reschedule-same" or "reschedule-other") { entry.Schedule(AiFact.Spotted, true, 4); }
            entry.Schedule((AiFact)AiInt(input.GetProperty("flag")), AiBool(input, "val"), AiInt(input.GetProperty("period")));
        }
        Require((int)entry.Pending == BinaryPrimitives.ReadUInt16LittleEndian(bytes) && (entry.PendingValue ? 1 : 0) == bytes[2]
            && entry.Period == BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)) && (int)entry.Flags == BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(16))
            && (int)entry.Checked == BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(18)), label + "/таймер знаний");
        return corrected;
    }
    private static void CheckAiTokens(JsonElement row, string label)
    {
        var input = row.GetProperty("in"); var output = row.GetProperty("out"); var before = input.GetProperty("queue_before");
        var hold = input.TryGetProperty("min_hold", out var minimum) ? AiInt(minimum) : 0;
        var queue = new AiActivity(before.EnumerateArray().Select(h => new AiActivity.Holder(new(AiInt(h[0]), 1),
            (byte)AiInt(h[1]), AiInt(h[2]), AiInt(h[3]))).ToArray(), hold);
        if (row.GetProperty("addr").GetString() == "0x1008A010")
        { AiEqual(queue.HasCapacity, output.GetProperty("al"), label); return; }
        var reference = new ObjectReference(AiInt(input.GetProperty("owner")), 1);
        if (row.GetProperty("addr").GetString() == "0x1008B270") { queue.Release(reference); }
        else
        { AiEqual(queue.Request(reference, (byte)AiInt(input.GetProperty("prio")), AiInt(input.GetProperty("tick"))), output.GetProperty("al"), label); }
        var after = output.GetProperty("queue_after"); Require(after.GetArrayLength() == queue.Holders.Count, label + "/capacity");
        for (var i = 0; i < queue.Holders.Count; i++)
        {
            var holder = queue.Holders[i]; var expected = after[i];
            Require(holder.Owner.Index == AiInt(expected.GetProperty("owner")) && holder.Priority == AiInt(expected.GetProperty("prio"))
                && holder.Acquired == AiInt(expected.GetProperty("t1")) && holder.Confirmed == AiInt(expected.GetProperty("t2")), label + "/holder");
        }
    }
    private static void CheckAiStuck(AiStuck stuck, JsonElement expected, string label)
    { Require(stuck.Counter == AiInt(expected.GetProperty("counter")), label + "/counter"); AiNear(stuck.Best, expected.GetProperty("best"), label + "/best"); }
}
