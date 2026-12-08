using System.Diagnostics;
using Reclave.Media;
using Reclave.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Videos;
using Reclave.Game;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int SceneSeed(string directory, string id, string output)
    {
        var definition = CampaignDefinition.Load(Path.Combine(directory, "Registry", "Campaign.xrg"));
        Require(definition.Challenge(id)?.GetValue("TYPE")?.Equals("cutscene", StringComparison.OrdinalIgnoreCase) == true,
            "Нет исходного ролика " + id);
        var state = definition.NewGame(id.StartsWith("d_", StringComparison.OrdinalIgnoreCase) ? "Dark" : "Light", 1);
        state.Find("CAMPAIGN")!.SetValue(id, "");
        CampaignSave.Save(output, state);
        Console.WriteLine("Диагностическое открытие ролика " + id + ": " + output);
        return 0;
    }

    private static int SceneMatrixCheck(string directory, string output)
    {
        var files = new ResourceManager(directory);
        var definition = CampaignDefinition.Load(files.FindFile(@"Registry\Campaign.xrg")!);
        var text = TextLocalization.Load(files);
        var scenes = new JsonArray(); var books = new JsonArray(); var starts = new JsonArray();
        foreach (var scene in definition.Challenges.Where(c => c.GetValue("TYPE")?.Equals("cutscene", StringComparison.OrdinalIgnoreCase) == true))
        {
            var references = new JsonArray();
            foreach (var challenge in definition.Challenges)
            {
                foreach (var key in new[] { "CUTSCENE_SELECT", "CUTSCENE_WIN" })
                {
                    if ((challenge.GetValue(key) ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
                        .Contains(scene.Key, StringComparer.OrdinalIgnoreCase)) { references.Add((JsonNode?)JsonValue.Create(challenge.Key + ":" + key)); }
                }
            }
            var row = new JsonObject { ["Scene"] = scene.Key, ["World"] = scene.GetValue("MAP"),
                ["Book"] = scene.GetValue("CUTSCENE_STORYBOOKID"), ["Length"] = scene.GetValue("CUTSCENE_LENGTH"),
                ["Camera"] = scene.GetValue("CUTSCENE_CAMERATARGET"), ["References"] = references };
            if (scene.GetValue("MAP") is { Length: > 0 } map)
            {
                var logs = new List<string>(); var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
                var world = new ServerWorld(classes, files, new ServerOptions { Seed = 1, PauseUntilLoaded = false }) { Log = logs.Add };
                world.ChangeWorld("Campaign"); world.AddPlayer(0);
                world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientConnected, 0));
                var game = (GameObject)world[ServerWorld.GameObjectIndex]!;
                var campaign = scene.Key.StartsWith("d_", StringComparison.OrdinalIgnoreCase) ? "Dark" : "Light";
                var state = definition.NewGame(campaign, 1); state.Find("CAMPAIGN")!.SetValue(scene.Key, "");
                game.LoadCampaign(new CampaignProgress(definition, state));
                world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientEntered, 0));
                Require(game.SelectCampaignChallenge(0, scene.Key), "Не выбран ролик " + scene.Key);
                world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientEntered, 0));
                var begin = world.Tick; var seconds = ObjectPlacement.ParseFloat(scene.GetValue("CUTSCENE_LENGTH") ?? "0");
                var deadline = (int)Math.Ceiling(seconds * 20) + 24;
                for (var tick = 0; tick < deadline && game.CampaignPhase == 6; tick++) { world.Simulate(); }
                row["NaturalCompleted"] = game.Campaign!.IsCompleted(scene.Key);
                row["Ticks"] = world.Tick - begin; row["FinalPhase"] = game.CampaignPhase;
                row["TimeLeap"] = game.State.TimeLeap; row["Gold"] = game.Campaign.Gold;
                row["Warnings"] = new JsonArray(logs.Distinct(StringComparer.Ordinal).Select(l => JsonValue.Create(l)).ToArray());
                Require(game.Campaign.IsCompleted(scene.Key) && game.CampaignPhase == 5 && !game.State.TimeLeap,
                    "Не завершилась исходная сцена " + scene.Key);
                Require(files.GetWorld(map) is not null, "Нет мира " + map);
            }
            scenes.Add((JsonNode)row);
        }
        foreach (var path in Directory.EnumerateFiles(Path.Combine(directory, "Videos"), "*.xrg").Order(StringComparer.OrdinalIgnoreCase))
        {
            var book = new StorybookData(RegistryText.Load(path)); var videoPath = files.FindFile(@"Videos\" + book.Video + ".bik")!;
            var info = BinkInfo.Load(videoPath); var intervals = new JsonArray();
            foreach (var subtitle in book.Subtitles)
            {
                var line = text.Format(subtitle.Key);
                Require(line.Length > 0 && line != subtitle.Key, "Нет строки " + subtitle.Key);
                intervals.Add((JsonNode)new JsonObject { ["Key"] = subtitle.Key, ["Start"] = subtitle.Start, ["End"] = subtitle.End, ["Text"] = line });
            }
            books.Add((JsonNode)new JsonObject { ["Book"] = Path.GetFileNameWithoutExtension(path), ["Video"] = book.Video,
                ["Path"] = videoPath, ["SHA256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(videoPath))),
                ["Frames"] = info.Frames, ["Duration"] = info.Duration, ["AudioID"] = info.SelectAudio(1)?.Id,
                ["CreditsKind"] = book.CreditsKind, ["Subtitles"] = intervals });
        }
        var worlds = Path.Combine(directory, "Worlds");
        foreach (var path in Directory.EnumerateFiles(worlds, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.ChangeExtension(Path.GetRelativePath(worlds, path), null);
            var original = files.GetWorld(name)!;
            for (var index = 0; index < original.Objects.Count; index++)
            {
                foreach (var spawned in files.Templates.Spawn(original.Objects[index])) { Visit(spawned.Keys, ""); }
                void Visit(RegistryNode node, string prefix)
                {
                    foreach (var child in node.Children)
                    {
                        if (child.Value.Contains("0x1008", StringComparison.OrdinalIgnoreCase))
                        { starts.Add((JsonNode)new JsonObject { ["World"] = name, ["Object"] = index, ["Target"] = node.GetValue("TARGETNAME"), ["Key"] = prefix + child.Key, ["Message"] = child.Value }); }
                        Visit(child, prefix + child.Key + "/");
                    }
                }
            }
        }
        Require(scenes.Count > 0 && books.Count > 0 && starts.Count > 0, "Пустая матрица сцен.");
        File.WriteAllText(output, new JsonObject { ["Seed"] = 1, ["Diagnostic"] = true,
            ["Scenes"] = scenes, ["Books"] = books, ["DirectStarts"] = starts }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Scenes={scenes.Count}; Books={books.Count}; DirectStarts={starts.Count}; исходные таймеры/строки проверены.");
        return 0;
    }

    private static int VideoSeekCheck(string path, string ffmpeg)
    {
        const double requested = 4;
        var info = BinkInfo.Load(path); Require(info.Duration > requested + 1, "Слишком короткий ролик для позднего входа.");
        var position = Math.Floor(requested * info.FrameRate) / info.FrameRate;
        var firstFrame = (int)Math.Round(position * info.FrameRate);
        string? referenceFrame = null, soughtFrame = null;
        using var referenceHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var soughtHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long referenceBytes = 0, soughtBytes = 0;
        Decode(false); Decode(true);
        Require(referenceFrame is not null && referenceFrame == soughtFrame && referenceBytes == soughtBytes
            && referenceHash.GetHashAndReset().AsSpan().SequenceEqual(soughtHash.GetHashAndReset()), "Поздний RGBA/PCM не совпадает с исходным суффиксом.");
        Console.WriteLine($"Seek: seconds={position:R}; frame={firstFrame}; RGBA={referenceFrame}; PCM={referenceBytes}; PASS");
        return 0;

        void Decode(bool seek)
        {
            using var decoder = new BinkDecoder(ffmpeg, path, startSeconds: seek ? position : 0);
            var frame = 0; long bytes = 0;
            var skip = decoder.AudioTrack is { } track ? (long)Math.Round(position * track.SampleRate) * track.Channels * 2 : 0;
            var watch = Stopwatch.StartNew();
            while (!decoder.VideoFinished || !decoder.AudioFinished)
            {
                Require(watch.Elapsed.TotalSeconds < 180 && decoder.Error is null, "Ошибка/таймаут декодера: " + decoder.Error);
                if (decoder.TakeVideo(out var image))
                {
                    try
                    {
                        if (frame == (seek ? 0 : firstFrame))
                        {
                            var hash = Convert.ToHexString(SHA256.HashData(image.Bytes.AsSpan(0, image.Count)));
                            if (seek) { soughtFrame = hash; } else { referenceFrame = hash; }
                        }
                        frame++;
                    }
                    finally { BinkDecoder.ReturnVideo(image); }
                }
                if (decoder.TakeAudio(out var pcm))
                {
                    var offset = seek ? 0 : (int)Math.Clamp(skip - bytes, 0, pcm.Count); bytes += pcm.Count;
                    if (seek) { soughtHash.AppendData(pcm.Bytes, offset, pcm.Count - offset); soughtBytes += pcm.Count - offset; }
                    else { referenceHash.AppendData(pcm.Bytes, offset, pcm.Count - offset); referenceBytes += pcm.Count - offset; }
                }
                Thread.Sleep(1);
            }
            Require(decoder.Error is null && frame == info.Frames - (seek ? firstFrame : 0), "Неполные кадры позднего входа.");
        }
    }
}
