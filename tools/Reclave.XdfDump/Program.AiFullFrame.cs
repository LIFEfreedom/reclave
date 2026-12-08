using System.Diagnostics;
using Reclave.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int CheckAiFullFrame(string sbz1, string[] options)
    {
        try { return RunAiFullFrame(sbz1, options); }
        catch (Exception error) when (error is InvalidOperationException or TimeoutException or JsonException or KeyNotFoundException or ArgumentException or System.ComponentModel.Win32Exception)
        { return Fail("full-frame: " + error.Message); }
    }

    private static int RunAiFullFrame(string sbz1, string[] options)
    {
        string? stand = null, output = null, scenario = null;
        var python = "python"; var map = "Deserted_Temple"; var ticks = 32; var players = 1; var lead = -1;
        var random = false; uint randomSeed = 1; int? randomPhase = null; string? randomScenario = null;
        var comparePhases = false; var leadActor = false;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--full-frame": break;
                case "--stand" when i + 1 < options.Length: stand = options[++i]; break;
                case "--python" when i + 1 < options.Length: python = options[++i]; break;
                case "--map" when i + 1 < options.Length: map = options[++i]; break;
                case "--output" when i + 1 < options.Length: output = options[++i]; break;
                case "--scenario" when i + 1 < options.Length: scenario = options[++i]; break;
                case "--ticks" when i + 1 < options.Length: ticks = int.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--players" when i + 1 < options.Length: players = int.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--lead" when i + 1 < options.Length: lead = int.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--rng": random = true; break;
                case "--compare-phases": comparePhases = true; break;
                case "--lead-actor": leadActor = true; break;
                case "--rng-seed" when i + 1 < options.Length: randomSeed = uint.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--rng-phase" when i + 1 < options.Length: randomPhase = int.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--rng-scenario" when i + 1 < options.Length: randomScenario = options[++i]; break;
                default: return Fail($"Неизвестный параметр --full-frame: {options[i]}");
            }
        }
        Require(stand is not null && File.Exists(stand), "--full-frame требует --stand SCRIPT.py");
        Require(output is not null, "--full-frame требует --output FILE.jsonl");
        Require(ticks is > 0 and <= 10000 && players is >= 1 and <= 4, "Требуются 1..10000 тактов и 1..4 игрока");
        Require(random || randomScenario is null && randomPhase is null && randomSeed == 1, "Параметры RNG требуют --rng");
        Require(randomScenario is null or "survive" or "choose", "Сценарий RNG: survive или choose");
        Require(!comparePhases || random && randomScenario != "choose", "--compare-phases требует --rng без отдельного chooser");
        Require(scenario is null || AiCorpusScene.Names.Contains(scenario), "Неизвестный сценарий корпуса");
        Require(scenario is null || random && randomScenario is null && comparePhases && players <= 2
            && map == (scenario.StartsWith("celadia", StringComparison.Ordinal) ? "Celadia_Village_L" : "Deserted_Temple"),
            "Корпус требует подходящего мира, --rng --compare-phases и 1–2 игроков");
        Require(!leadActor || scenario is not null && lead == -1, "--lead-actor требует сценария без --lead");
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
        var world = new ServerWorld(classes, new ResourceManager(sbz1), new ServerOptions { PauseUntilLoaded = false });
        if (scenario == "celadia-cinematic")
        {
            world.ChangeWorld("Csd01");
            for (var t = 0; t < 250; t++) { world.Simulate(); }
            world.Send(world.Objects.OfType<CharacterObject>().First().Index, new ObjectMessage(0x1008));
            Require(AiWorld.Of(world).ScriptOnly, "Катсцена не включила ScriptOnly");
        }
        world.ChangeWorld(map);
        Require(scenario != "celadia-cinematic" || !AiWorld.Of(world).ScriptOnly, "ScriptOnly не сброшен при смене мира");
        if (randomScenario is not null)
        {
            var anchor = world.Objects.OfType<CharacterObject>().First(c => c.PlayerNumber < 0 && AiWorld.Valid(c));
            var position = world.WorldMatrix(anchor.Index).Translation;
            RegistryNode Actor(string name, Vector3 point)
            {
                var keys = new RegistryNode(name, ""); keys.SetValue("CLASSNAME", "Character"); keys.SetValue("TARGETNAME", name);
                keys.SetValue("ORIGIN", FormattableString.Invariant($"{point.X},{point.Y},{point.Z}"));
                keys.SetValue("PHYS_NOGRAVITY", "1"); keys.SetValue("AI_ACTIVATED", "1"); keys.SetValue("AI_BEHAVIOUR", "Survive"); keys.SetValue("TEAM", "0");
                return keys;
            }
            var spawn = new RegistryNode("world", ""); spawn.SetValue("CLASSNAME", "WORLDSPAWN"); spawn.SetValue("BSPMODELINDEX", "0");
            world.ChangeWorld(map, [spawn, Actor("rng-first", position), Actor("rng-second", position + new Vector3(0, 64, 0))]);
        }
        var npcs = world.Objects.OfType<CharacterObject>().Where(c => c.PlayerNumber < 0).ToArray();
        Require(npcs.Length > 0, "В мире нет NPC");
        var start = world.Objects.FirstOrDefault(o => o.ClassName.Equals("info_player_start", StringComparison.OrdinalIgnoreCase));
        var origin = start is null ? world.WorldMatrix(npcs[0].Index).Translation + new Vector3(96, 0, 0) : world.WorldMatrix(start.Index).Translation;
        for (var p = 0; p < players; p++)
        {
            var player = world.AddPlayer(p);
            if (scenario is not null)
            {
                world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientConnected, player.Slot));
                world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientEntered, player.Slot));
                Require(world[player.Object] is CharacterObject character && AiWorld.Valid(character), "Сценарный игрок не размещён");
                continue;
            }
            var point = origin + new Vector3(p * 32, 0, 0);
            point = world.Navigation?.Queries.Snap(point, 10, 1) ?? point;
            Require(point != new Vector3(float.MaxValue), "Игрок вне навигационной сетки");
            var body = world.Create(GameObject.DefaultCharacter, Matrix4x4.CreateTranslation(point + Vector3.UnitZ), parameters: [player.Slot]);
            Require(world[body] is CharacterObject c && AiWorld.Valid(c), "Игрок не размещён");
            world.SetPlayerObject(player.Slot, body);
            world.Send(body, new ObjectMessage(GameMessages.SetTeam, scenario is null ? -2 : 0));
        }
        var scene = scenario is null ? null : new AiCorpusScene(world, scenario);
        if (scene is not null) { scene.Prepare(); }
        else { foreach (var npc in npcs) { npc.Brain.Wake(); } }
        if (leadActor) { lead = scene!.Actor?.Index ?? throw new InvalidOperationException("В сценарии нет ведущего NPC"); }
        Require(lead == -1 || npcs.Any(c => c.Index == lead && (AiWorld.Valid(c) || leadActor && c == scene!.Actor)), "--lead должен указывать на NPC этого мира");
        var rng = random ? new AiRandomTrace(randomSeed, world.WorldName) : null;
        if (rng is not null)
        {
            world.DiagnosticRandomFraction = rng.Remake;
            if (randomPhase is { } phase) { foreach (var npc in npcs) { npc.Brain.AlignDiagnosticTick(phase); } }
        }
        using var bridge = new AiFrameBridge(python, Path.GetFullPath(stand!), world, rng);
        using var journal = new StreamWriter(output!, false, new UTF8Encoding(false));
        var remakeFrames = new SortedDictionary<int, string>();
        var applied = new SortedDictionary<int, string>();
        var originalFrames = new Dictionary<int, ControlFrame>();
        var beforeAiTicks = new Dictionary<int, int>();
        var completedAi = new HashSet<int>();
        world.DiagnosticAiCompleted = index => completedAi.Add(index);
        var messages = new List<(int Source, int Target, ObjectMessage Message, string Scope, int AiTick, int BeforeAiTick)>();
        foreach (var npc in npcs)
        {
            npc.AiControlFrame = frame =>
            {
                remakeFrames[npc.Index] = EncodeAiFrame(frame);
                if (npc.Index != lead) { return frame; }
                Require(originalFrames.TryGetValue(npc.Index, out _), "Стенд не вернул кадр выбранного NPC");
                var replacement = originalFrames[npc.Index];
                applied[npc.Index] = EncodeAiFrame(replacement);
                return replacement;
            };
        }
        using var ready = bridge.Exchange(AiJson(w =>
        {
            w.WriteStartObject(); w.WriteString("kind", "init"); w.WriteNumber("version", 1);
            w.WriteBoolean("random", random);
            w.WriteString("scenario", scenario ?? randomScenario ?? map);
            w.WriteString("sbz1", Path.GetFullPath(sbz1)); WriteAiWorld(w, world); w.WriteEndObject();
        }), "ready");
        journal.WriteLine(AiJson(w =>
        { w.WriteStartObject(); w.WriteString("kind", "init"); w.WriteNumber("version", 1); w.WritePropertyName("stand"); ready.RootElement.WriteTo(w); w.WriteEndObject(); }));
        var npcIndices = npcs.Select(c => c.Index).ToHashSet();
        var alignedSpawns = npcs.Where(AiWorld.Valid).Select(c => c.Index).ToHashSet();
        world.DiagnosticMessage = (target, message) =>
        {
            var source = message.Code == PhysicsMessages.Impact && message.Data is CollisionInfo ? message.Sender
                : message.Code is GameMessages.CharacterSound or GameMessages.PlayerControl or >= 0x6000 and <= 0x6018
                    && message.Sender > 0 && world[message.Sender] is not null ? message.Sender
                : world.DiagnosticMessageObject >= 0 ? world.DiagnosticMessageObject
                : world.DiagnosticRefreshingObject >= 0 ? world.DiagnosticRefreshingObject : message.Sender;
            var aiCommand = message.Code is 0x110 or 0x111 or GameMessages.CharacterSound or >= 0x6000 and <= 0x6018;
            // RPG обновляется до Brain.Refresh; его урон относится к общей границе персонажа.
            var beforeAiDamage = message.Code == GameMessages.Damage && message.Data is DamageInfo && message.Sender == source
                && beforeAiTicks.TryGetValue(source, out var aiTick) && world[source] is CharacterObject owner && owner.Brain.Tick == aiTick;
            var scope = bridge.IsAnswering ? "stand-query"
                : beforeAiDamage || completedAi.Contains(source) && !aiCommand && message.Code != GameMessages.PlayerControl ? "shared-character" : "ai";
            messages.Add((source, target, message, scope, world[source] is CharacterObject actor ? actor.Brain.Tick : -1,
                beforeAiTicks.GetValueOrDefault(source, -1)));
            if (!comparePhases || !npcIndices.Contains(target)
                || message.Code != GameMessages.AiImpulse && !(scene is not null && message.Code == GameMessages.Damage)) { return; }
            // Команды собственного ИИ оригинал порождает сам; пересылаются только общие внешние входы.
            if (message.Code == GameMessages.AiImpulse && npcIndices.Contains(source)) { return; }
            Require(scene is null || world.IsSimulating, "Сценарное событие должно доставляться внутри Simulate");
            using var answer = bridge.Exchange(AiJson(w =>
            {
                w.WriteStartObject(); w.WriteString("kind", "message"); w.WriteNumber("version", 1);
                w.WriteNumber("target", target); w.WriteNumber("code", message.Code == GameMessages.Damage ? 300 : message.Code);
                w.WriteNumber("param0", message.Data is DamageInfo damage ? damage.Amount : message.Param0);
                w.WriteNumber("param1", message.Data is DamageInfo info ? (int)info.Type : message.Param1); w.WriteNumber("sender", message.Sender);
                if (message.Data is string text) { w.WriteString("text", text); }
                WriteAiWorld(w, world, nextTick: !world.IsSimulating); w.WriteEndObject();
            }), "message-applied");
        };
        if (comparePhases)
        {
            world.DiagnosticBeforeRefresh = obj =>
            {
                if (obj is not CharacterObject character || !AiWorld.Valid(character)) { return; }
                if (character.PlayerNumber >= 0)
                {
                    beforeAiTicks[character.Index] = character.Brain.Tick;
                    using var passive = bridge.Exchange(AiJson(w =>
                    {
                        w.WriteStartObject(); w.WriteString("kind", "passive"); w.WriteNumber("version", 1); w.WriteNumber("npc", character.Index);
                        WriteAiWorld(w, world, nextTick: false); w.WriteEndObject();
                    }), "passive-applied");
                    return;
                }
                if (randomPhase is { } phase && alignedSpawns.Add(character.Index)) { character.Brain.AlignDiagnosticTick(phase); }
                beforeAiTicks[character.Index] = character.Brain.Tick;
                using var step = bridge.Exchange(AiJson(w =>
                {
                    w.WriteStartObject(); w.WriteString("kind", "tick"); w.WriteNumber("version", 1); w.WriteNumber("npc", character.Index);
                    WriteAiWorld(w, world, nextTick: false); w.WriteEndObject();
                }), "result");
                var actors = step.RootElement.GetProperty("npcs");
                Require(step.RootElement.GetProperty("tick").GetInt32() == world.Tick && actors.GetArrayLength() == 1
                    && actors[0].GetProperty("index").GetInt32() == character.Index, "Нарушена фаза выбранного OnRefresh");
                Require(originalFrames.TryAdd(character.Index, DecodeAiFrame(actors[0].GetProperty("frame").GetString()!, character.Index == lead)), "Повтор OnRefresh NPC");
            };
        }
        for (var t = 0; t < ticks; t++)
        {
            remakeFrames.Clear(); applied.Clear(); originalFrames.Clear(); beforeAiTicks.Clear(); completedAi.Clear();
            messages.Clear();
            rng?.BeginTick(world.Tick + 1);
            scene?.BeforeTick(t + 1);
            foreach (var player in scene is null ? world.Players.OfType<Player>() : [])
            {
                var record = ControlRecord.Buttons(ControlButtons.None); record.Time = 50;
                player.Receive(record);
            }
            var expected = world.Objects.OfType<CharacterObject>().Where(c => c.PlayerNumber < 0 && AiWorld.Valid(c)
                && (c.Core.Flags & ObjectFlags.NoRefresh) == 0 && c.NextRefreshTick <= world.Tick + 1).Select(c => c.Index).Order().ToArray();
            using var original = comparePhases ? null : bridge.Exchange(AiJson(w =>
            {
                w.WriteStartObject(); w.WriteString("kind", "tick"); w.WriteNumber("version", 1);
                if (randomScenario == "choose") { WriteAiChoices(w, npcs[0].Index, t); }
                WriteAiWorld(w, world); w.WriteEndObject();
            }), "result");
            JsonElement result = default;
            if (original is not null)
            {
                result = original.RootElement;
                Require(result.GetProperty("tick").GetInt32() == world.Tick + 1, "Неверный такт стенда");
                foreach (var npc in result.GetProperty("npcs").EnumerateArray())
                {
                    var index = npc.GetProperty("index").GetInt32();
                    Require(originalFrames.TryAdd(index, DecodeAiFrame(npc.GetProperty("frame").GetString()!, index == lead)), "Повтор NPC в ответе");
                }
                Require(expected.SequenceEqual(originalFrames.Keys.Order()), "Стенд пропустил или добавил живого NPC");
            }
            Require(!world.Simulate() && world.WorldName == map, "Мир сменился во время окна");
            alignedSpawns.RemoveWhere(index => world[index] is not CharacterObject character || !AiWorld.Valid(character));
            using var aligned = comparePhases ? bridge.Exchange(AiJson(w =>
            {
                w.WriteStartObject(); w.WriteString("kind", "snapshot"); w.WriteNumber("version", 1);
                WriteAiWorld(w, world, nextTick: false); w.WriteEndObject();
            }), "result") : null;
            if (aligned is not null)
            {
                result = aligned.RootElement; expected = originalFrames.Keys.Order().ToArray();
                Require(result.GetProperty("tick").GetInt32() == world.Tick
                    && expected.SequenceEqual(result.GetProperty("npcs").EnumerateArray().Select(n => n.GetProperty("index").GetInt32()).Order()), "Неверный итоговый снимок OnRefresh");
            }
            if (scene is { Trigger: >= 0 })
            {
                // TriggerExt проверяет контакт тела: центр может оставаться за границей объёма.
                scene.Entered |= messages.Any(m => m.Target == scene.ReleasePath && m.Message.Code == ObjectMessages.Impulse
                    && m.Message.Param0 == 1 && m.Message.Param1 == scene.Trigger);
            }
            var choices = result.TryGetProperty("choices", out var originalChoices) ? CheckAiChoices(world, originalChoices) : null;
            journal.WriteLine(AiJson(w =>
            {
                w.WriteStartObject(); w.WriteNumber("version", 1); w.WriteString("world", world.WorldName); w.WriteNumber("tick", world.Tick);
                w.WriteNumber("lead", lead); w.WriteString("phase", comparePhases ? "before-each-onrefresh/snapshot-after-simulate" : "snapshot-before-simulate");
                w.WriteString("scenario", scenario ?? randomScenario ?? map); w.WriteBoolean("entered", scene?.Entered ?? false);
                if (scene is not null) { w.WritePropertyName("scene"); scene.Write(w); }
                w.WritePropertyName("scheduled"); w.WriteStartArray(); foreach (var index in expected) { w.WriteNumberValue(index); } w.WriteEndArray();
                w.WritePropertyName("original"); result.WriteTo(w);
                if (rng is not null) { w.WritePropertyName("random"); rng.Write(w); }
                if (choices is not null) { w.WritePropertyName("choices"); using var data = JsonDocument.Parse(choices); data.RootElement.WriteTo(w); }
                w.WritePropertyName("remake"); w.WriteStartObject();
                w.WriteString("snapshot", Convert.ToHexString(SHA256.HashData(AiSnapshot(world))));
                WriteAiWorld(w, world, nextTick: false); WriteAiFrames(w, "frames", remakeFrames); WriteAiFrames(w, "applied", applied);
                w.WritePropertyName("messages"); w.WriteStartArray();
                foreach (var (source, target, message, scope, aiTick, beforeAiTick) in messages)
                {
                    w.WriteStartObject(); w.WriteNumber("source", source); w.WriteNumber("target", target); w.WriteNumber("code", message.Code);
                    w.WriteString("scope", scope);
                    w.WriteNumber("sourceAiTick", aiTick); w.WriteNumber("beforeAiTick", beforeAiTick); w.WriteString("dataType", message.Data?.GetType().Name);
                    w.WriteNumber("param0", message.Param0); w.WriteNumber("param1", message.Param1); w.WriteNumber("sender", message.Sender);
                    if (message.Data is string text) { w.WriteString("text", text); }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject(); w.WriteEndObject();
            }));
        }
        bridge.Finish();
        journal.WriteLine(AiJson(w =>
        { w.WriteStartObject(); w.WriteString("kind", "complete"); w.WriteNumber("version", 1); w.WriteNumber("ticks", ticks); w.WriteEndObject(); }));
        Console.WriteLine($"ai-check full-frame: {map}, {npcs.Length} NPC, {players} игроков, {ticks} тактов, lead={lead}; журнал {output}");
        return 0;
    }

    private static void WriteAiChoices(Utf8JsonWriter writer, int npc, int tick)
    {
        writer.WritePropertyName("choices"); writer.WriteStartArray();
        for (var i = 0; i < 3; i++)
        {
            var number = tick * 3 + i;
            var personality = (AiPersonalityKind)(96 + number % 5); var current = number / 5 % 6;
            var movement = number / 30 % 6; var facing = number / 180 % 5 + 1;
            var configured = Enumerable.Range(0, 6).Select(n => number % 17 == 0 ? 0 : (number * 7 + n * 13) % 100).ToArray();
            var multipliers = AiCombatRules.Multipliers(personality, movement, facing);
            writer.WriteStartObject(); writer.WriteNumber("npc", npc); writer.WriteNumber("personality", (int)personality);
            writer.WriteNumber("current", current); writer.WriteNumber("movement", movement); writer.WriteNumber("facing", facing);
            writer.WritePropertyName("configured"); writer.WriteStartArray(); foreach (var value in configured) { writer.WriteNumberValue(value); } writer.WriteEndArray();
            writer.WritePropertyName("weights"); writer.WriteStartArray();
            for (var n = 0; n < 6; n++) { writer.WriteNumberValue(unchecked((byte)(configured[n] * multipliers[n]))); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
    private static string CheckAiChoices(ServerWorld world, JsonElement choices) => AiJson(writer =>
    {
        writer.WriteStartArray();
        foreach (var choice in choices.EnumerateArray())
        {
            var result = AiCombatRules.Choose((AiPersonalityKind)choice.GetProperty("personality").GetInt32(),
                (AiManeuver)choice.GetProperty("current").GetInt32(), choice.GetProperty("movement").GetInt32(), choice.GetProperty("facing").GetInt32(),
                choice.GetProperty("configured").EnumerateArray().Select(v => v.GetInt32()).ToArray(),
                () => world.RandomFraction("AiCombatRules.Choose", choice.GetProperty("npc").GetInt32()));
            Require((int)result == choice.GetProperty("result").GetInt32(), "Разошёлся выбор приёма");
            writer.WriteStartObject(); writer.WriteNumber("npc", choice.GetProperty("npc").GetInt32()); writer.WriteNumber("result", (int)result); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    });

    private static string AiJson(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream(); using (var writer = new Utf8JsonWriter(buffer)) { write(writer); }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
    private static void WriteAiPoint(Utf8JsonWriter w, string name, Vector3 p)
    { w.WritePropertyName(name); w.WriteStartArray(); w.WriteNumberValue(p.X); w.WriteNumberValue(p.Y); w.WriteNumberValue(p.Z); w.WriteEndArray(); }
    private static void WriteAiFrames(Utf8JsonWriter w, string name, IEnumerable<KeyValuePair<int, string>> frames)
    {
        w.WritePropertyName(name); w.WriteStartArray();
        foreach (var pair in frames) { w.WriteStartObject(); w.WriteNumber("index", pair.Key); w.WriteString("frame", pair.Value); w.WriteEndObject(); }
        w.WriteEndArray();
    }
    private static void WriteAiWorld(Utf8JsonWriter w, ServerWorld world, bool nextTick = true)
    {
        w.WriteString("world", world.WorldName); w.WriteNumber("worldNumber", world.WorldNumber); w.WriteNumber("tick", world.Tick + (nextTick ? 1 : 0));
        w.WritePropertyName("objects"); w.WriteStartArray();
        foreach (var obj in world.Objects) { WriteAiObject(w, obj); }
        w.WriteEndArray();
        WriteAiPlayers(w, world);
    }
    private static void WriteAiPlayers(Utf8JsonWriter w, ServerWorld world)
    {
        w.WritePropertyName("players"); w.WriteStartArray();
        foreach (var player in world.Players.OfType<Player>())
        {
            w.WriteStartObject(); w.WriteNumber("slot", player.Slot); w.WriteNumber("client", player.Client); w.WriteNumber("object", player.Object);
            w.WriteString("frame", EncodeAiFrame(player.Frame)); w.WriteNumber("remainder", player.Queue.Remainder);
            w.WriteNumber("queueMilliseconds", player.Queue.Milliseconds); w.WriteNumber("cutRecords", player.CutRecords); w.WriteNumber("dropped", player.Dropped);
            w.WritePropertyName("queue"); w.WriteStartArray();
            for (var i = 0; i < player.Queue.Count; i++)
            {
                var record = player.Queue[i]; w.WriteStartObject(); w.WriteNumber("type", (byte)record.Type);
                w.WriteNumber("time", record.Time); w.WriteNumber("number", record.Number); w.WriteBase64String("data", record.DataArray()); w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
        }
        w.WriteEndArray();
    }
    private static void WriteAiObject(Utf8JsonWriter w, ServerObject obj)
    {
        w.WriteStartObject(); w.WriteNumber("index", obj.Index); w.WriteNumber("generation", obj.Generation); w.WriteNumber("guid", obj.Guid);
        w.WriteString("name", obj.Name); w.WriteString("class", obj.ClassName); w.WriteNumber("flags", (uint)obj.Core.Flags);
        w.WriteString("template", obj.TemplateName);
        w.WriteNumber("nextRefreshTick", obj.NextRefreshTick);
        w.WriteBoolean("refresh", (obj.Core.Flags & ObjectFlags.NoRefresh) == 0 && obj.NextRefreshTick <= obj.World.Tick + 1);
        var matrix = obj.World.WorldMatrix(obj.Index);
        WriteAiPoint(w, "position", matrix.Translation); WriteAiPoint(w, "velocity", obj.Core.Velocity);
        w.WritePropertyName("matrix"); w.WriteStartArray();
        foreach (var n in new[] { matrix.M11, matrix.M12, matrix.M13, matrix.M14, matrix.M21, matrix.M22, matrix.M23, matrix.M24,
            matrix.M31, matrix.M32, matrix.M33, matrix.M34, matrix.M41, matrix.M42, matrix.M43, matrix.M44 }) { w.WriteNumberValue(n); }
        w.WriteEndArray();
        if (obj is AttachObject path) { w.WriteNumber("pathTime", path.PathTime); }
        if (obj is EnginePathObject) { WriteAiPoint(w, "aiMotion", AiWorld.Of(obj.World).Motion(obj)); }
        var bounds = obj.World.Physics.Bounds(obj.Index);
        WriteAiPoint(w, "boundsMin", bounds.Min - matrix.Translation); WriteAiPoint(w, "boundsMax", bounds.Max - matrix.Translation);
        if (obj is CharacterObject c)
        {
            WriteAiPoint(w, "eyeOffset", (c.Core.Flags & CharacterFlags.Crouching) != 0 ? c.State.CameraCrouchHead : c.State.CameraStandHead);
            WriteAiPoint(w, "aiMotion", AiWorld.Of(obj.World).Motion(c));
            w.WriteBoolean("valid", AiWorld.Valid(c)); w.WriteNumber("player", c.PlayerNumber); w.WriteNumber("team", c.Team);
            w.WriteString("coreType", c.Ai.CoreType); w.WriteNumber("activation", c.Brain.Activation);
            w.WriteNumber("aiTick", c.Brain.Tick); w.WriteNumber("lod", c.Brain.Lod); w.WriteNumber("priority", c.Brain.PriorityCache);
            w.WriteNumber("cost", c.Brain.Cost); w.WriteNumber("behaviour", (int)c.Brain.Behaviour);
            w.WriteNumber("target", c.Brain.Target.Index); w.WriteNumber("engageTarget", c.Brain.EngageTarget.Index);
            w.WriteNumber("pathState", c.Brain.PathState); WriteAiPoint(w, "goal", c.Brain.Goal);
            WriteAiPoint(w, "look", c.Motion.Look); w.WriteNumber("buttons", (uint)c.State.Buttons);
            WriteAiPoint(w, "move", c.State.Move);
            w.WriteNumber("health", c.Rpg.Attributes.GetValueOrDefault("HEALTH")?.Current ?? 0);
            w.WriteNumber("speedForward", c.State.SpeedForward);
            w.WriteNumber("bodyWidth", c.State.Width); w.WriteNumber("bodyHeight", c.State.Height); w.WriteNumber("bodyCrouchHeight", c.State.CrouchHeight);
            w.WritePropertyName("keys"); w.WriteStartObject();
            foreach (var pair in c.Ai.Keys.OrderBy(p => p.Key, StringComparer.Ordinal)) { w.WriteString(pair.Key, pair.Value); }
            w.WriteEndObject();
            w.WritePropertyName("ai"); c.Brain.WriteDiagnostics(w);
            w.WritePropertyName("rpg"); w.WriteStartObject();
            w.WritePropertyName("attributes"); w.WriteStartObject();
            foreach (var (name, value) in c.Rpg.Attributes.OrderBy(p => p.Key, StringComparer.Ordinal))
            { w.WritePropertyName(name); w.WriteStartArray(); w.WriteNumberValue(value.Value); w.WriteNumberValue(value.Current); w.WriteEndArray(); }
            w.WriteEndObject(); w.WritePropertyName("inventories"); w.WriteStartArray();
            foreach (var inventory in c.Rpg.Inventories)
            {
                w.WriteStartObject(); w.WriteNumber("selected", inventory.Selected?.ItemType ?? -1); w.WriteNumber("equipped", inventory.Equipped?.ItemType ?? -1);
                w.WritePropertyName("items"); w.WriteStartArray();
                foreach (var item in inventory.Items)
                { w.WriteStartObject(); w.WriteString("name", item.Name); w.WriteString("class", item.ClassName); w.WriteNumber("itemType", item.ItemType); w.WriteString("aiType", item.AiType);
                    w.WriteNumber("flags", (int)item.Flags); w.WriteNumber("numItems", item.NumItems); w.WriteEndObject(); }
                w.WriteEndArray(); w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
            using var data = new MemoryStream(); using (var binary = new BinaryWriter(data, Encoding.UTF8, true)) { c.Brain.WriteDiagnostics(binary); }
            w.WriteBase64String("diagnostics", data.ToArray());
        }
        w.WriteEndObject();
    }
    // Формат оригинала имеет четырёхбайтовый заголовок записи; сетевой ushort Number не копируем как ABI.
    private static string EncodeAiFrame(ControlFrame? frame)
    {
        using var stream = new MemoryStream(); stream.WriteByte(1); stream.WriteByte((byte)(frame?.Bytes ?? 0));
        if (frame is not null)
        {
            foreach (var record in frame.Records)
            { stream.WriteByte((byte)record.Type); stream.WriteByte(record.Size); stream.WriteByte(record.Time); stream.WriteByte((byte)record.Number); stream.Write(record.DataArray()); }
        }
        return Convert.ToBase64String(stream.ToArray());
    }
    private static ControlFrame DecodeAiFrame(string encoded, bool retain = true)
    {
        var bytes = Convert.FromBase64String(encoded);
        Require(bytes.Length >= 2 && bytes[0] == 1 && bytes[1] <= 250 && bytes[1] == bytes.Length - 2, "Повреждён заголовок кадра");
        var frame = new ControlFrame();
        for (var p = 2; p < bytes.Length;)
        {
            Require(p + 4 <= bytes.Length, "Оборван заголовок записи"); var size = bytes[p + 1];
            Require(size <= ControlRecord.MaxData && p + 4 + size <= bytes.Length, "Оборваны данные записи");
            Require(!retain || frame.TryAdd(new ControlRecord((ControlType)bytes[p], bytes.AsSpan(p + 4, size), bytes[p + 2], bytes[p + 3])), "Кадр оригинала превышает вместимость ремейка");
            p += 4 + size;
        }
        return frame;
    }

    private sealed class AiFrameBridge : IDisposable
    {
        private readonly Process _process;
        private readonly ServerWorld _world;
        private readonly RegistryNode _registry;
        private readonly AiRandomTrace? _random;
        private readonly Task<string> _errors;
        private int _queryId;
        public bool IsAnswering { get; private set; }
        public AiFrameBridge(string python, string stand, ServerWorld world, AiRandomTrace? random)
        {
            _world = world;
            _random = random;
            _registry = RegistryText.Load(Path.Combine(world.Files.Sbz1Directory, "registry", "Sv.xrg"));
            var start = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-u"); start.ArgumentList.Add(stand);
            _process = Process.Start(start) ?? throw new InvalidOperationException("Стенд не запущен");
            _process.StandardInput.AutoFlush = true;
            _errors = _process.StandardError.ReadToEndAsync();
        }
        public JsonDocument Exchange(string request, string expected)
        {
            _process.StandardInput.WriteLine(request);
            while (true)
            {
                var line = _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
                if (line is null)
                {
                    var error = _errors.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    throw new InvalidOperationException("Стенд закрыл stdout: " + error);
                }
                var document = JsonDocument.Parse(line);
                if (document.RootElement.GetProperty("version").GetInt32() != 1) { document.Dispose(); throw new InvalidOperationException("Неверная версия протокола стенда"); }
                var kind = document.RootElement.GetProperty("kind").GetString();
                if (kind == expected) { return document; }
                using (document)
                {
                    Require(kind == "query", "Неожиданный ответ стенда: " + line);
                    var query = document.RootElement;
                    var id = query.GetProperty("id").GetInt32(); Require(id == ++_queryId, "Нарушен порядок запросов стенда");
                    IsAnswering = true;
                    try
                    {
                        _process.StandardInput.WriteLine(AiJson(w =>
                        { w.WriteStartObject(); w.WriteString("kind", "answer"); w.WriteNumber("version", 1); w.WriteNumber("id", id); Answer(w, query); w.WriteEndObject(); }));
                    }
                    finally { IsAnswering = false; }
                }
            }
        }
        private void Answer(Utf8JsonWriter w, JsonElement q)
        {
            switch (q.GetProperty("op").GetString())
            {
                case "random":
                    Require(_random is not null, "Стенд запросил случайность без --rng");
                    w.WriteNumber("raw", _random!.Original(q.GetProperty("npc").GetInt32(), q.GetProperty("site").GetString()!));
                    break;
                case "object":
                    w.WritePropertyName("object");
                    if (_world[q.GetProperty("index").GetInt32()] is { } obj) { WriteAiObject(w, obj); } else { w.WriteNullValue(); }
                    break;
                case "players": WriteAiPlayers(w, _world); break;
                case "registry":
                    var ai = AiWorld.Of(_world); var fallback = q.GetProperty("default").GetInt32();
                    var key = q.GetProperty("key").GetString() ?? "";
                    var value = key.ToUpperInvariant() switch
                    { "CHAR_AI" => ai.Enabled ? 1 : 0, "CHAR_MOVE" => ai.MoveEnabled ? 1 : 0, "AI_SCRIPTONLY" => ai.ScriptOnly ? 1 : 0,
                      "AI_NUMPURSUITS" => ai.PursuitCount, "AI_NUMMELEE" => ai.MeleeCount - 1,
                      _ => _registry.GetValue(key) is { } text ? KeyFlags.Number(text) : fallback };
                    w.WriteNumber("value", value); break;
                case "line":
                    var info = CollisionInfo.Create(); info.TraceMode = q.GetProperty("traceMode").GetByte();
                    var hit = _world.Physics.IntersectLine(Point(q.GetProperty("from")), Point(q.GetProperty("to")),
                        (CollisionFlags)q.GetProperty("objectFlags").GetInt32(), (CollisionFlags)q.GetProperty("intersectionFlags").GetInt32(),
                        (MediumFlags)q.GetProperty("mask").GetUInt32(), q.GetProperty("exclude").GetInt32(), true, ref info);
                    w.WriteBoolean("hit", hit); w.WriteBoolean("isHit", info.IsHit); w.WriteNumber("object", info.Object); w.WriteNumber("time", info.Time);
                    w.WriteNumber("distance", info.Distance); WriteAiPoint(w, "point", info.Point); WriteAiPoint(w, "normal", info.Plane.Normal); w.WriteNumber("planeD", info.Plane.D);
                    break;
                case "animation-reference":
                    w.WriteNumber("value", AnimationReferences.Parse(_world.Resources, q.GetProperty("text").GetString()!));
                    break;
                case "area-contains":
                    w.WriteNumber("value", _world.Send(q.GetProperty("target").GetInt32(),
                        new ObjectMessage(0x6501, Data: Point(q.GetProperty("point")))));
                    break;
                case "message":
                    var code = q.GetProperty("code").GetInt32(); var target = q.GetProperty("target").GetInt32();
                    var p0 = q.GetProperty("param0").GetInt32(); var p1 = q.GetProperty("param1").GetInt32();
                    var sender = q.GetProperty("sender").GetInt32();
                    Require(code is 0x2006 or 0x1022 or 0x141 or 0x210 or 0x6401 or 0x103E, "Сообщение стенда не является разрешённым запросом");
                    if (code == GameMessages.RpgQuery)
                    {
                        var box = new StrongBox<RpgObject?>();
                        w.WriteNumber("value", _world.Send(target, new ObjectMessage(code, p0, p1, sender, Data: box)));
                        w.WriteBoolean("rpg", box.Value is not null);
                    }
                    else if (code == 0x141)
                    {
                        var limits = AiWorld.Of(_world);
                        w.WriteNumber("value", target == ServerWorld.GameObjectIndex ? p0 == 0 ? limits.PursuitCount : limits.MeleeCount - 1 : 0);
                    }
                    else if (code == 0x210)
                    {
                        var path = _world[target] as AttachObject;
                        w.WriteNumber("value", path is null ? 0 : 1); w.WriteNumber("time", path?.PathTime ?? 0);
                    }
                    else
                    {
                        var time = new PathQuery();
                        w.WriteNumber("value", _world.Send(target, new ObjectMessage(code, p0, p1, sender, Data: code == 0x210 ? time : null)));
                        if (code == 0x210) { w.WriteNumber("time", time.Time); }
                    }
                    break;
                default: throw new InvalidOperationException("Неизвестный запрос стенда: " + q);
            }
        }
        private static Vector3 Point(JsonElement p) => new(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
        public void Finish()
        {
            using var result = Exchange("{\"kind\":\"stop\",\"version\":1}", "stopped");
            _process.StandardInput.Close();
            Require(_process.WaitForExit(10000), "Стенд не завершился");
            Require(_process.ExitCode == 0 && _errors.GetAwaiter().GetResult().Length == 0, "Ошибка стенда: " + _errors.GetAwaiter().GetResult());
        }
        public void Dispose()
        {
            try { if (!_process.HasExited) { _process.Kill(entireProcessTree: true); _process.WaitForExit(10000); } }
            finally { _process.Dispose(); }
        }
    }
}
