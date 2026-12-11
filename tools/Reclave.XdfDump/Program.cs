using System.Globalization;
using Reclave.Diagnostics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Images;
using Reclave.Formats.Models;
using Reclave.Formats.Registry;
using Reclave.Formats.Skies;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private const string Usage = """
        usage:
          xdfdump campaign-check <Sbz1 dir> проверить кампании, миры и совместимость сохранений
          xdfdump music-check <Sbz1 dir> проверить ресурсы и воспроизведение музыки (громкость 0)
          xdfdump audio-check <Sbz1 dir> [--seconds N] [--volume V] [--blocked-ms N] [--expect-unavailable]
          xdfdump audio-device-check <Sbz1 dir> [--cold-state] [--expect-unavailable]
          xdfdump music-loop-check <Sbz1 dir> проверить два полных PCM-цикла всех 17 музыкальных волн
          xdfdump gui-check <Sbz1 dir> [--save FILE] проверить деревья окон, текстуры и сохранение GUI-маршрута
          xdfdump credits-seed <Sbz1 dir> Light|Dark <FILE> создать отдельный диагностический профиль финального ролика
          xdfdump video-check <Sbz1 dir> проверить заголовки Bink, ID звуковых дорожек и расписания сторибуков
          xdfdump video-decode-check <bik> <ffmpeg> полностью декодировать RGBA/PCM и проверить досрочное закрытие
          xdfdump scene-matrix-check <Sbz1 dir> <output.json> матрица кампанийных сцен, сторибуков и исходных 0x1008
          xdfdump cheatmenu-check <Sbz1 dir> <output.json> исходный секрет и две активные кнопки
          xdfdump userportal-check <Sbz1 dir> <output.json> состояние порталов и обход исходных миров
          xdfdump source-links-check <Sbz1 dir> <output.json> исходные ссылки AI/PARENT/чекпоинтов и переходные классы
          xdfdump scene-seed <Sbz1 dir> <scene ID> <save> отдельный диагностический профиль открытого ролика
          xdfdump video-seek-check <bik> <ffmpeg> проверить точный RGBA/PCM позднего входа на 4 секунды
          xdfdump server-measure <Sbz1 dir> [--worlds A,B] [--ticks N] [--warmup N] [--boss]
          xdfdump presentation-check <Sbz1 dir> [--world name] [--clients N] [--ticks N]
                                            проверить голос, HUD, камеру и fade через loopback
          xdfdump cutscene-check <Sbz1 dir> [--clients N]
                                            целиком пройти Csd01/Cam01 (1280 тиков)
          chain-check/net-check: --presentation, --cutscene name включают те же сценарии;
                                для net-check --cutscene Cam01 укажите --world Csd01
                                --effects проверяет локальные искры и их удаление
          ai-check: --network добавляет очередь и два UDP-зеркала к сценарию босса
          chain-check: --server-only --server-log FILE --character|--fight
                       сервер без зеркал/соединений; SHA-256 на каждый (мир, такт)
          xdfdump tree <file> [--depth N]   print the entry tree of one MOS DATAFILE2.0 file
          xdfdump check <dir>               parse every MOS DATAFILE2.0 file under <dir> and verify
                                            that nodes and data cover each file exactly
          xdfdump xtc-list <file.xtc> [substring]
                                            list the textures of a texture container
          xdfdump xtc-export <file.xtc> <name> <outdir> [--all-mips]
                                            export a texture: PNG for raw and DXT mips,
                                            the colour and alpha JPEG streams as they are
          xdfdump xtc-verify <file.xtc>     decode every mip of every texture
          xdfdump xrg-check <dir>           parse every text .xrg under <dir>
          xdfdump objects <file.xw>         list the objects (OBJECTATTRIBS) of a world
          xdfdump objects <file.xw> <index> показать исходные ключи выбранного объекта
          xdfdump classes <Sbz1 dir>        resolve every object's CLASSNAME through the server
                                            templates (registry\Sv.xrg) and count the results
          xdfdump spawn-check <Sbz1 dir> [--remainders] [--output FILE]
                                            перепись базовых классов, сообщений игры и выходов;
                                            evaluate every level object through the templates as
                                            Object_Create does and count what gets created
          xdfdump world-check <dir>         read the BSP models of every .xw under <dir> and check
                                            that face vertices lie on their planes
          xdfdump navgrid-check <Sbz1 dir>  проверить сетки 0x200 и графы всех миров
          xdfdump ai-check <Sbz1 dir> [--census] [--output FILE] [--vectors DIR] [--motion] [--scripts] [--combat] [--celadia] [--dragon] [--durzu] [--vatar] [--zurana]
                                            --measure: print cold/steady tick times for boss resource routes
                                            перепись AI_* всех миров с наследованием шаблонов;
                                            --scripts: команды данных и 100 серверных тактов
                                            каждого мира с журналом необработанных импульсов
          xdfdump nav-check <Sbz1 dir> <golden dir> [--grid|--graph|--requests]
                                            сверить исправленную навигацию с локальным эталоном
          xdfdump dialogue-check <Sbz1 dir>
                                            load every dialogue of Dialogues with its parents and
                                            look up the sounds of its items in the catalog
          xdfdump sound-census <Sbz1 dir>   every sound name of the levels, registries, dialogues and
                                            code against the catalog; every name without an SFX with
                                            its sources, references and the keys that play it
          xdfdump sky-check <skies dir>     read every Sky_*.xrg and Surf_Sky_*.xtx and count what
                                            the layers and surfaces use
          xdfdump xmd-check <Models dir>    read every level of detail of every .xmd model
          xdfdump surface-check <Sbz1 dir>  read every SURFACES entry of the worlds and of
                                            surfaces\CompiledSurfaces.xsu and count what they use
          xdfdump xsa-check <Anim dir>      read every .xsa animation set, evaluate every sequence
                                            and check every cell of the animation lists
          xdfdump skeleton-check <Models dir>
                                            read the skeletons and bone weights of every .xmd and
                                            check the rest pose and posed node matrices
          xdfdump rpg-check <Sbz1 dir>       create every RPG template and the RPG objects of level
                                            characters/items; count classes, failures and inventories
          xdfdump pickup-check <Sbz1 dir> [--world NAME]
                                            проверить проход через монеты и зелья всех миров,
                                            подбор физическим касанием и применение зелья
          xdfdump melee-check <Sbz1 dir> [--distances a,b,c] [--moving] [--trace]
                                           real sword/axe/hammer/dagger XSA and XMD against a level NPC;
                                           player attack controls must play the animation and damage the NPC;
                                           --distances: diagnostic sweep, hit/miss per distance instead of
                                           the single 32-unit pass/fail; --moving: attack while moving
                                           forward; --trace: dump the sweep segments of a missed attack
                                           (attacker-relative coordinates)
          xdfdump effect-check <Sbz1 dir>    resolve the part-2 effect/projectile templates and every
                                            weapon -> projectile -> effect/attachment chain
          xdfdump model-check <Sbz1 dir> [--output FILE]
                                            перепись строк моделей: объекты 148 миров после шаблонов,
                                            предметы RPG и шаблоны, достижимые ссылками (цепочки
                                            effect-check); процедурные классы с ключами параметров
                                            (1003B7B0), носители и их ключи анимации, неизвестные
                                            классы, отсутствующие XMD/BSP, wallmark, бабочки, emitter
          xdfdump destroy-check <Sbz1 dir>   bomb waves against each real trigger_destroy volume;
                                            reset the level for each volume, print waves required
          xdfdump trigger-check <Sbz1 dir>   box, arrow, bomb and stationary point against six
                                            Zuranas volumes; scripts, spawn, bounce and selection
          xdfdump projectile-check <Sbz1 dir>
                                            original projectile templates on five BSP levels: walls,
                                            posed XMD body hits and flight after owner slot reuse;
                                            then player weapon cycles with targets 1024 units away
                                            and 400 ticks of observation, including lifetime cleanup
          xdfdump collision-check <Sbz1 dir>
                                            build every BSP model for physics, probe floors of every
                                            world with lines, boxes and spheres against a test of
                                            every face, and check that player starts stand on a floor
          xdfdump pvs-check <Sbz1 dir>      decode every PVS row of every world, check that a leaf sees
                                            itself and the leaves behind its portals and that player
                                            starts lie in portal leaves; print what a start sees,
                                            the worlds with FOGPORTALS and who could create
                                            Func_Portal or Func_Mirror
          xdfdump chain-check <Sbz1 dir> [--ticks N] [--no-probe] [--world NAME] [--link] [--character] [--fight] [--emit] [--allow-misses N]
                              [--clients N] [--no-pvs] [--prediction-log FILE] [--no-smoothing] [--no-hold]
                                            raise every world (or one) on a server, join a client
                                            through the in-memory queue, run N ticks (default 100) and
                                            check after every update that the client's copies equal
                                            the server; meanwhile the host's player probe visits
                                            everything that listens for characters, two ticks each
                                            (more ticks when there are many), so triggers, doors and
                                            teleports run. --link: the client over a spoiled link
                                            (0.08 s each way, jitter 0.04 s, stalls of 0.3 s) by the
                                            network clock; --character: no probe, the client plays
                                            the character the game gives it by a fixed walk with the
                                            updates held two back, so it predicts, and the misses
                                            are counted: a world fails with more than N of them
                                            (default 2 — what the prediction cannot know, a trigger's
                                            teleport, a death by falling) or with none checked while
                                            the client predicted. A lagging client is checked every
                                            10 ticks, once it caught up. A NAME no world has fails.
                                            --clients N: N clients (1-16), each checked as it gets the
                                            objects; their characters appear at the start or next to it,
                                            and where they stood is counted. A client gets the objects of
                                            its player's PVS (step 7) — --no-pvs: all of them
                                            --fight: damage every NPC, finish scripted immune/friendly
                                            cases, collect each drop, and fire the level inventories'
                                            ranged/staff weapons; check effect lifetimes and print totals
                                            --emit: pulse every level emitter once
          xdfdump net-check <Sbz1 dir> [--ticks N] [--world NAME] [--clients N] [--link] [--character] [--fight] [--emit]
                                            the chain between processes: a server with its own client
                                            through the in-memory queue starts N copies of this program
                                            (default 1) that join it over UDP on 127.0.0.1; every world
                                            goes in one session, and after every update each client's
                                            digest of its copies, sounds and messages must equal the
                                            server's for that client. --link: the joined over a spoiled
                                            link, the server in real time; --character: the joined walk,
                                            attack, block, switch weapons and predict; --fight runs the
                                            NPC death/drop/pickup and ranged/staff weapon cycles; --emit
                                            pulses every level emitter once
          xdfdump net-join <Sbz1 dir> <address:port> [--name NAME] [--link | --profile P] [--character] [--measure]
                                            one joined client of net-check (net-measure with --measure);
                                            it writes its digests or measurements to the output
          xdfdump net-measure <Sbz1 dir> [--profile lan|city|far] [--clients N] [--seconds S] [--warmup S] [--worlds A,B] [--no-pvs] [--fight] [--no-hold]
                                            a server in real time and N clients (default 2) over UDP and
                                            the link of the profile, walking their characters S seconds
                                            (30) in each world (five levels by default): load, bytes a
                                            second, the record budget, frames a tick, the network clock,
                                            prediction misses, the camera outside the eye's PVS;
                                            --fight: ranged/staff cycles, tick times, peak objects and PVS sets;
                                            --no-hold (also chain-check): the original's rule of frames a
                                            tick, no frame kept back from a bunch of records (#21)
        """;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        try
        {
            return args switch
            {
                ["tree", var file] => Tree(file, int.MaxValue),
                ["tree", var file, "--depth", var depth] => Tree(file, int.Parse(depth, CultureInfo.InvariantCulture)),
                ["check", var dir] => Check(dir),
                ["xtc-list", var file] => XtcList(file, ""),
                ["xtc-list", var file, var filter] => XtcList(file, filter),
                ["xtc-export", var file, var name, var outDir] => XtcExport(file, name, outDir, allMips: false),
                ["xtc-export", var file, var name, var outDir, "--all-mips"] => XtcExport(file, name, outDir, allMips: true),
                ["xtc-verify", var file] => XtcVerify(file),
                ["xrg-check", var dir] => XrgCheck(dir),
                ["objects", var file] => Objects(file),
                ["objects", var file, var index] => Objects(file, int.Parse(index, CultureInfo.InvariantCulture)),
                ["classes", var dir] => Classes(dir),
                ["spawn-check", var dir, .. var options] => SpawnCheck(dir, options),
                ["world-check", var dir] => WorldCheck(dir),
                ["ai-check", var dir, .. var options] => AiCheck(dir, options),
                ["navgrid-check", var dir] => NavGridCheck(dir),
                ["nav-check", var dir, var golden, .. var options] => NavCheck(dir, golden, options),
                ["sky-check", var dir] => SkyCheck(dir),
                ["dialogue-check", var dir] => DialogueCheck(dir),
                ["sound-census", var dir] => SoundCensus(dir),
                ["presentation-check", var dir, .. var options] => ChainCheck(dir, ["--presentation", .. options]),
                ["cutscene-check", var dir, .. var options] => ChainCheck(dir, ["--world", "Csd01", "--cutscene", "Cam01", .. options]),
                ["surface-check", var dir] => SurfaceCheck(dir),
                ["xmd-check", var dir] => XmdCheck(dir),
                ["xsa-check", var dir] => XsaCheck(dir),
                ["skeleton-check", var dir] => SkeletonCheck(dir),
                ["campaign-check", var dir] => CampaignCheck(dir),
                ["music-check", var dir] => MusicCheck(dir),
                ["audio-check", var dir, .. var options] => AudioCheck(dir, options),
                ["audio-device-check", var dir, .. var options] => AudioDeviceCheck(dir, options),
                ["music-loop-check", var dir] => MusicLoopCheck(dir),
                ["gui-check", var dir] => GuiCheck(dir),
                ["credits-seed", var dir, var campaign, var output] => CreditsSeed(dir, campaign, output),
                ["video-check", var dir] => VideoCheck(dir),
                ["video-decode-check", var video, var ffmpeg] => VideoDecodeCheck(video, ffmpeg),
                ["scene-matrix-check", var dir, var output] => SceneMatrixCheck(dir, output),
                ["source-links-check", var dir, var output] => SourceLinksCheck(dir, output),
                ["cheatmenu-check", var dir, var output] => CheatMenuCheck(dir, output),
                ["userportal-check", var dir, var output] => UserPortalCheck(dir, output),
                ["scene-seed", var dir, var scene, var output] => SceneSeed(dir, scene, output),
                ["video-seek-check", var video, var ffmpeg] => VideoSeekCheck(video, ffmpeg),
                ["gui-check", var dir, "--save", var save] => GuiCheck(dir, save),
                ["rpg-check", var dir] => RpgCheck(dir),
                ["pickup-check", var dir, .. var options] => PickupCheck(dir, options),
                ["melee-check", var dir, .. var options] => MeleeCheck(dir, options),
                ["effect-check", var dir] => EffectCheck(dir),
                ["model-check", var dir, .. var options] => ModelCheck(dir, options),
                ["destroy-check", var dir] => DestroyCheck(dir),
                ["trigger-check", var dir] => ProjectileTriggerCheck(dir),
                ["projectile-check", var dir] => ProjectileCheck(dir),
                ["collision-check", var dir] => CollisionCheck(dir),
                ["pvs-check", var dir] => PvsCheck(dir),
                ["chain-check", var dir, .. var options] => ChainCheck(dir, options),
                ["net-check", var dir, .. var options] => NetCheck(dir, options),
                ["net-join", var dir, .. var options] => NetJoin(dir, options),
                ["net-measure", var dir, .. var options] => NetMeasure(dir, options),
                ["server-measure", var dir, .. var options] => ServerMeasure(dir, options),
                _ => Fail(Usage),
            };
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or FormatException)
        {
            return Fail(e.Message);
        }
    }

    private static int Tree(string path, int maxDepth)
    {
        using var file = DataFile.Open(path);
        Console.WriteLine(Invariant($"{Path.GetFileName(path)}: {file.Length} bytes, {file.NodeCount} nodes"));
        foreach (var (entry, depth) in file.EnumerateEntries())
        {
            if (depth > maxDepth)
            {
                continue;
            }

            Console.WriteLine(Invariant(
                $"{new string(' ', depth * 2)}{entry}  node=0x{entry.NodeOffset:X} data=0x{entry.DataOffset:X}+0x{entry.DataSize:X} u0=0x{entry.UserData0:X} u1=0x{entry.UserData1:X}"));
        }

        return 0;
    }

    private static int Check(string root)
    {
        var stats = new SortedDictionary<string, (int Files, long Bytes)>(StringComparer.Ordinal);
        int parsed = 0, failed = 0, skipped = 0;
        Span<byte> head = stackalloc byte[16];
        foreach (var path in FilesOf(root, "*", recursive: true))
        {
            if (Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal))
            {
                skipped++;
                continue;
            }

            using (var probe = File.OpenRead(path))
            {
                if (probe.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length || !DataFile.HasSignature(head))
                {
                    continue;
                }
            }

            try
            {
                using var file = DataFile.Open(path);
                VerifyCoverage(file);
                var ext = Path.GetExtension(path).ToLowerInvariant();
                var (files, bytes) = stats.GetValueOrDefault(ext);
                stats[ext] = (files + 1, bytes + file.Length);
                parsed++;
            }
            catch (Exception e) when (e is InvalidDataException or IOException)
            {
                Console.WriteLine($"FAIL {path}: {e.Message}");
                failed++;
            }
        }

        foreach (var (ext, (files, bytes)) in stats)
        {
            Console.WriteLine(Invariant($"{ext,-6} files={files,5} bytes={bytes,12}"));
        }

        Console.WriteLine(Invariant($"parsed {parsed}, failed {failed}, skipped AppleDouble ._* files {skipped}"));
        return failed == 0 ? 0 : 1;
    }

    // Nodes plus data blocks must tile the file with no gap and no overlap.
    private static void VerifyCoverage(DataFile file)
    {
        var spans = new List<(long Start, long End)>(file.NodeCount + 1) { (0, DataFile.NodeSize) };
        foreach (var (entry, _) in file.EnumerateEntries())
        {
            spans.Add((entry.NodeOffset, entry.NodeOffset + DataFile.NodeSize));
            if (entry.DataSize > 0)
            {
                spans.Add((entry.DataOffset, (long)entry.DataOffset + entry.DataSize));
            }
        }

        spans.Sort();
        long end = 0;
        foreach (var (start, stop) in spans)
        {
            if (start != end)
            {
                throw new InvalidDataException(Invariant($"{(start < end ? "overlap" : "gap")} at 0x{Math.Min(start, end):X}"));
            }

            end = stop;
        }

        if (end != file.Length)
        {
            throw new InvalidDataException(Invariant($"{file.Length - end} trailing bytes not covered by any node"));
        }
    }

    private static int XtcList(string path, string filter)
    {
        using var container = TextureContainer.Open(path);
        foreach (var t in container.Textures)
        {
            if (t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine(Invariant($"{t.Index,5} {t.Name,-24} {t.Width,4}x{t.Height,-4} mips={t.MipCount,2} {t.Storage,-4} {t.Format}"));
            }
        }

        return 0;
    }

    private static int XtcExport(string path, string name, string outDir, bool allMips)
    {
        using var container = TextureContainer.Open(path);
        var texture = container.Find(name);
        if (texture is null)
        {
            return Fail($"No texture '{name}'.");
        }

        Directory.CreateDirectory(outDir);
        for (var level = 0; level < (allMips ? texture.MipCount : 1); level++)
        {
            var mip = container.ReadMip(texture, level);
            var stem = Path.Combine(outDir, allMips ? Invariant($"{texture.Name}_mip{level}") : texture.Name);
            if (mip.Storage == ImageStorage.Jpeg)
            {
                File.WriteAllBytes(stem + ".color.jpg", mip.Data);
                File.WriteAllBytes(stem + ".alpha.jpg", mip.AlphaJpeg!);
                Console.WriteLine($"{stem}.color.jpg, {stem}.alpha.jpg");
            }
            else
            {
                PngWriter.WriteRgba(stem + ".png", mip.Width, mip.Height, ImageDecoder.ToRgba(mip));
                Console.WriteLine(Invariant($"{stem}.png ({mip.Width}x{mip.Height} {mip.Storage} {mip.Format}{(mip.Storage == ImageStorage.Dxt ? " " + mip.Dxt : "")})"));
            }
        }

        return 0;
    }

    private static int XtcVerify(string path)
    {
        using var container = TextureContainer.Open(path);
        var stats = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var mips = 0;
        foreach (var texture in container.Textures)
        {
            for (var level = 0; level < texture.MipCount; level++)
            {
                // Storage may change along the chain (JPEG textures keep their small mips raw).
                var mip = container.ReadMip(texture, level);
                var expected = (Math.Max(1, texture.Width >> level), Math.Max(1, texture.Height >> level));
                if ((mip.Width, mip.Height) != expected || mip.Format != texture.Format || (level == 0 && mip.Storage != texture.Storage))
                {
                    throw new InvalidDataException(Invariant($"'{texture.Name}' mip {level}: {mip.Width}x{mip.Height} {mip.Storage} {mip.Format}"));
                }

                if (mip.Storage != ImageStorage.Jpeg)
                {
                    _ = ImageDecoder.ToRgba(mip);
                }

                var key = mip.Storage == ImageStorage.Dxt
                    ? Invariant($"{mip.Storage} {mip.Dxt} {mip.Format}")
                    : Invariant($"{mip.Storage} {mip.Format}");
                stats[key] = stats.GetValueOrDefault(key) + 1;
                mips++;
            }
        }

        Console.WriteLine("mips by storage and format:");
        foreach (var (key, count) in stats)
        {
            Console.WriteLine(Invariant($"  {key,-24} {count,6}"));
        }

        Console.WriteLine(Invariant($"{container.Textures.Count} textures, {mips} mips decoded"));
        return 0;
    }

    private static int XrgCheck(string root)
    {
        int parsed = 0, failed = 0, binary = 0, nodes = 0;
        foreach (var path in FilesOf(root, "*.xrg", recursive: true))
        {
            var bytes = File.ReadAllBytes(path);
            var utf16 = bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]);
            if (!utf16 && bytes.AsSpan().Contains((byte)0))
            {
                binary++;
                continue;
            }

            try
            {
                nodes += Count(RegistryText.Parse(RegistryText.Decode(bytes))) - 1;
                parsed++;
            }
            catch (InvalidDataException e)
            {
                Console.WriteLine($"FAIL {path}: {e.Message}");
                failed++;
            }
        }

        Console.WriteLine(Invariant($"parsed {parsed} files ({nodes} nodes), failed {failed}, skipped binary {binary}"));
        return failed == 0 ? 0 : 1;

        static int Count(RegistryNode node) => 1 + node.Children.Sum(Count);
    }

    private static int Objects(string path, int? index = null)
    {
        using var file = DataFile.Open(path);
        var entry = file.Find("OBJECTATTRIBS") ?? throw new InvalidDataException("No OBJECTATTRIBS entry.");
        var objects = RegistryBinary.ReadTrees(file.ReadData(entry), entry.UserData0);
        if (index is { } selected) { ArgumentOutOfRangeException.ThrowIfNegative(selected); ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(selected, objects.Length); }
        for (var i = 0; i < objects.Length; i++)
        {
            if (index is not null && index != i) { continue; }
            var o = objects[i];
            Console.WriteLine(Invariant(
                $"{i,4} {o.GetValue("CLASSNAME") ?? "?",-28} {o.GetValue("NAME") ?? "",-24} origin=({o.GetValue("ORIGIN") ?? ""}) keys={o.Children.Count}"));
            if (index is not null) { foreach (var key in o.Children) { Console.WriteLine($"  {key.Key}={key.Value}"); } }
        }

        return 0;
    }

    private static int Classes(string sbz1)
    {
        var templates = TemplateLibrary.Load(sbz1);
        var finals = new Dictionary<string, (int Objects, SortedSet<string> Chains)>(StringComparer.OrdinalIgnoreCase);
        var objects = 0;
        foreach (var path in FilesOf(At(sbz1, "Worlds"), "*.xw", recursive: true))
        {
            using var file = DataFile.Open(path);
            var entry = file.Find("OBJECTATTRIBS");
            if (entry is null)
            {
                continue;
            }

            foreach (var o in RegistryBinary.ReadTrees(file.ReadData(entry), entry.UserData0))
            {
                var chain = templates.Chain(o);
                var final = chain[^1].ToLowerInvariant();
                var (count, chains) = finals.GetValueOrDefault(final, (0, new SortedSet<string>(StringComparer.Ordinal)));
                chains.Add(string.Join(" > ", chain));
                finals[final] = (count + 1, chains);
                objects++;
            }
        }

        Console.WriteLine(Invariant($"{templates.Count} templates, {objects} objects, {finals.Count} final class names"));
        foreach (var (final, (count, chains)) in finals.OrderByDescending(pair => pair.Value.Objects))
        {
            Console.WriteLine(Invariant($"{count,6} {final,-28} e.g. {chains.First()}"));
        }

        return 0;
    }

    private static int SpawnCheck(string sbz1, string[] options)
    {
        string? output = null;
        var remainders = false;
        for (var i = 0; i < options.Length; i++)
        {
            if (options[i] == "--remainders") { remainders = true; }
            else if (options[i] == "--output" && i + 1 < options.Length) { output = options[++i]; }
            else { return Fail("spawn-check: ожидается --remainders или --output FILE"); }
        }
        var templates = TemplateLibrary.Load(sbz1);
        var registry = new Reclave.Engine.Server.ServerClassRegistry();
        Reclave.Game.Server.GameServerClasses.Register(registry);
        var census = new DeliveryCensus();
        var censusFiles = new Reclave.Engine.ResourceManager(sbz1, templates);
        var models = At(sbz1, "Models");
        int worlds = 0, objects = 0, instances = 0, created = 0, fromBlocks = 0, notCreated = 0, failed = 0;
        int overridingBlocks = 0, addedBlocks = 0, rotatedBspModels = 0, modelFiles = 0, missingModels = 0;
        var classes = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var blockClasses = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var keptTemplateValues = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in FilesOf(At(sbz1, "Worlds"), "*.xw", recursive: true))
        {
            using var file = DataFile.Open(path);
            var entry = file.Find("OBJECTATTRIBS");
            if (entry is null)
            {
                continue;
            }

            worlds++;
            var sourceOrdinal = 0;
            foreach (var o in RegistryBinary.ReadTrees(file.ReadData(entry), entry.UserData0))
            {
                sourceOrdinal++;
                objects++;
                if (o.GetValue("BSPMODELINDEX") is not null && ObjectPlacement.FromKeys(o) with { Translation = default } != System.Numerics.Matrix4x4.Identity)
                {
                    rotatedBspModels++;
                }

                List<SpawnedObject> spawned;
                try
                {
                    spawned = templates.Spawn(o);
                }
                catch (InvalidDataException e)
                {
                    Console.WriteLine(Invariant($"{Path.GetFileName(path)}: {e.Message}"));
                    failed++;
                    continue;
                }

                var template = templates.Find(o.GetValue("CLASSNAME") ?? "");
                if (template is not null)
                {
                    instances++;
                    notCreated += spawned.Exists(s => s.Keys.Key == o.Key) ? 0 : 1;
                    var evaluatedTemplate = templates.Evaluate(template);
                    foreach (var key in o.Children)
                    {
                        if (key.Children.Count > 0 && evaluatedTemplate.Find(key.Key) is null)
                        {
                            addedBlocks++;
                        }
                        else if (key.Children.Count > 0)
                        {
                            overridingBlocks++;
                        }
                        else if (key.Value.Length == 0 && evaluatedTemplate.GetValue(key.Key) is { Length: > 0 })
                        {
                            keptTemplateValues[key.Key] = keptTemplateValues.GetValueOrDefault(key.Key) + 1;
                        }
                    }
                }

                var partOrdinal = 0;
                foreach (var s in spawned)
                {
                    census.Add(Path.ChangeExtension(Path.GetRelativePath(At(sbz1, "Worlds"), path), null), s, registry, sourceOrdinal, partOrdinal++);
                    census.AddPrefab(Path.ChangeExtension(Path.GetRelativePath(At(sbz1, "Worlds"), path), null), s, registry, censusFiles, $"{sourceOrdinal}.{partOrdinal - 1}");
                    created++;
                    classes[s.ClassName] = classes.GetValueOrDefault(s.ClassName) + 1;
                    if (s.Keys.Key != o.Key)
                    {
                        fromBlocks++;
                        blockClasses[s.ClassName] = blockClasses.GetValueOrDefault(s.ClassName) + 1;
                    }

                    if (s.ClassName.ToUpperInvariant() is "MODEL" or "ANIMMODEL" or "ENGINE_PATH" &&
                        s.Keys.GetValue("MODEL")?.Trim() is { Length: > 0 } model && !model.Contains(':'))
                    {
                        if (File.Exists(At(models, model + ".xmd")))
                        {
                            modelFiles++;
                        }
                        else
                        {
                            missingModels++;
                        }
                    }
                }
            }
        }

        if (remainders) { CheckRemainderDialogues(sbz1, census); }
        census.Print(output);
        Console.WriteLine(Invariant($"{templates.Count} templates, {worlds} worlds, {objects} objects ({instances} template instances), {failed} failed"));
        Console.WriteLine(Invariant($"created {created}: {created - fromBlocks} level objects + {fromBlocks} from template blocks; {notCreated} instances not created (no class at the end of the chain)"));
        Console.WriteLine(Invariant($"instance blocks: {overridingBlocks} merge into a template block, {addedBlocks} are new; {rotatedBspModels} BSP-model objects are rotated"));
        Console.WriteLine(Invariant($"model/animmodel/engine_path MODEL files: {modelFiles} found, {missingModels} missing (procedural names included)"));
        Console.WriteLine("empty instance values that keep the template's: " + string.Join(", ", keptTemplateValues.Select(p => Invariant($"{p.Key} {p.Value}"))));
        Console.WriteLine("created from template blocks: " + string.Join(", ", blockClasses.Select(p => Invariant($"{p.Key} {p.Value}"))));
        foreach (var (name, count) in classes.OrderByDescending(pair => pair.Value).Take(40))
        {
            Console.WriteLine(Invariant($"{count,6} {name}"));
        }

        return failed == 0 ? 0 : 1;
    }

    private static int WorldCheck(string root)
    {
        int worlds = 0, failed = 0;
        long models = 0, faces = 0, surfaces = 0, offPlane = 0, brushes = 0, splineFaces = 0, outOfBounds = 0;
        long litFaces = 0, sizeMatches = 0, outsideLuxels = 0, splineVertices = 0, splineTriangles = 0;
        long pathWorlds = 0, pathElements = 0, pathSequences = 0, pathKeys = 0;
        var worst = 0f;
        foreach (var path in FilesOf(root, "*.xw", recursive: true))
        {
            try
            {
                var world = World.Open(path);
                worlds++;
                var lightmaps = world.Models.Count > 0 ? world.Models[0].Lightmaps : null;
                foreach (var model in world.Models)
                {
                    foreach (var face in model.Faces.Where(face => face.Lightmap >= 0 && lightmaps is not null))
                    {
                        litFaces++;
                        var mapping = model.Mappings[face.Mapping];
                        var st = Enumerable.Range(0, face.VertexCount)
                            .Select(k => mapping.Evaluate(model.Vertices[model.VertexIndices[face.FirstIndex + k]]))
                            .ToArray();
                        var min = st.Aggregate(System.Numerics.Vector2.Min);
                        var max = st.Aggregate(System.Numerics.Vector2.Max);
                        var placement = lightmaps!.Placements[face.Lightmap];
                        var lightmap = lightmaps.Lightmaps[face.Lightmap];
                        var width = Math.Min(128, (int)MathF.Floor(((max.X - min.X) / placement.Scale) + 0.5f) + 2);
                        var height = Math.Min(128, (int)MathF.Floor(((max.Y - min.Y) / placement.Scale) + 0.5f) + 2);
                        sizeMatches += width == lightmap.Width && height == lightmap.Height ? 1 : 0;
                        foreach (var point in st)
                        {
                            var texel = lightmaps.PageTexel(face.Lightmap, point, min) - new System.Numerics.Vector2(placement.X, placement.Y);
                            outsideLuxels += texel.X < 0.49f || texel.Y < 0.49f || texel.X > lightmap.Width - 0.49f || texel.Y > lightmap.Height - 0.49f ? 1 : 0;
                        }
                    }

                    models++;
                    surfaces += model.Surfaces.Count;
                    foreach (var brush in model.SplineBrushes)
                    {
                        brushes++;
                        for (var f = 0; f < brush.Faces.Count; f++)
                        {
                            splineFaces++;
                            var face = brush.Faces[f];
                            var excess = 0f;
                            for (var i = 0; i <= 8; i++)
                            {
                                for (var j = 0; j <= 8; j++)
                                {
                                    var p = brush.Evaluate(f, i / 8f, j / 8f);
                                    var below = System.Numerics.Vector3.Max(face.BoundsMin - p, System.Numerics.Vector3.Zero);
                                    var above = System.Numerics.Vector3.Max(p - face.BoundsMax, System.Numerics.Vector3.Zero);
                                    excess = Math.Max(excess, Math.Max(below.Length(), above.Length()));
                                }
                            }

                            var patch = brush.Tessellate(f);
                            splineVertices += patch.Positions.Length;
                            splineTriangles += patch.Triangles().Count;
                            worst = Math.Max(worst, excess);
                            outOfBounds += excess > 0.5f ? 1 : 0;
                        }
                    }

                    foreach (var face in model.Faces)
                    {
                        faces++;
                        var plane = model.Planes[face.Plane];
                        for (var k = 0; k < face.VertexCount; k++)
                        {
                            var vertex = model.Vertices[model.VertexIndices[face.FirstIndex + k]];
                            if (Math.Abs(System.Numerics.Vector3.Dot(plane.Normal, vertex) + plane.D) > 0.5f)
                            {
                                offPlane++;
                                break;
                            }
                        }
                    }
                }
                // ReviewV4 №246 (#204): the baked paths are RESOURCES record 0. World.Paths
                // swallows a corrupt path record into null, so a world would silently lose its
                // paths: a record with the path header that does not parse is a failure.
                if (world.Resources.Count > 0 && world.Resources[0].Length >= 4 &&
                    BitConverter.ToInt32(world.Resources[0], 0) == PathLibrary.Version)
                {
                    var baked = world.Paths(0);
                    if (baked is null)
                    {
                        Console.WriteLine($"FAIL {path}: path record 0 has the path header but does not parse.");
                        failed++;
                    }
                    else
                    {
                        pathWorlds++;
                        pathElements += baked.Elements.Count;
                        foreach (var element in baked.Elements)
                        {
                            pathSequences += element?.Sequences.Count ?? 0;
                            foreach (var sequence in element?.Sequences ?? [])
                            {
                                pathKeys += sequence.Count;
                            }
                        }
                    }
                }
            }
            catch (InvalidDataException e)
            {
                Console.WriteLine($"FAIL {path}: {e.Message}");
                failed++;
            }
        }

        Console.WriteLine(Invariant($"{worlds} worlds, {models} models, {faces} faces ({offPlane} with a vertex off its plane), {surfaces} surfaces, failed {failed}"));
        Console.WriteLine(Invariant($"{brushes} spline brushes, {splineFaces} spline faces, {outOfBounds} leave their bounds by more than 0.5 (worst {worst:0.###}); tessellated at level 0.5: {splineVertices} vertices, {splineTriangles} triangles"));
        Console.WriteLine(Invariant($"{litFaces} lit faces: lightmap size rule matches {sizeMatches}, {outsideLuxels} vertices fall outside the luxel centres"));
        Console.WriteLine(Invariant($"{pathWorlds} of {worlds} worlds carry baked paths ({pathElements} elements, {pathSequences} sequences, {pathKeys} keys)"));
        return failed == 0 ? 0 : 1;
    }

    private static int SkyCheck(string root)
    {
        var layers = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var surfaceKeys = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var layerKeys = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int skies = 0, surfaceFiles = 0, surfaces = 0, missing = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parsed = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var path in FilesOf(root, "Surf_Sky_*.xtx"))
        {
            foreach (var surface in SurfaceText.Load(path))
            {
                foreach (var layer in surface.Sequences[0].KeyFrames[0].Layers)
                {
                    var key = Invariant($"{layer.RasterMode} ops={string.Join('+', layer.Operations.Select(operation => operation.Name))}");
                    parsed[key] = parsed.GetValueOrDefault(key) + 1;
                }
            }

            surfaceFiles++;
            foreach (var block in EntityText.Load(path).Children)
            {
                foreach (var surface in block.FindAll(""))
                {
                    surfaces++;
                    names.Add(surface.GetValue("NAME") ?? "");
                    foreach (var pair in surface.Children.Where(child => child.Key.Length > 0))
                    {
                        surfaceKeys[pair.Key.ToUpperInvariant()] = surfaceKeys.GetValueOrDefault(pair.Key.ToUpperInvariant()) + 1;
                    }

                    foreach (var pair in surface.FindAll("").SelectMany(layer => layer.Children))
                    {
                        layerKeys[pair.Key.ToUpperInvariant()] = layerKeys.GetValueOrDefault(pair.Key.ToUpperInvariant()) + 1;
                    }
                }
            }
        }

        foreach (var path in FilesOf(root, "Sky_*.xrg"))
        {
            SkyDefinition sky;
            try
            {
                sky = SkyDefinition.Load(path);
            }
            catch (InvalidDataException e)
            {
                Console.WriteLine($"{Path.GetFileName(path)}: {e.Message}");
                continue;
            }

            skies++;
            foreach (var layer in sky.Layers)
            {
                foreach (var key in layer.Keys)
                {
                    var name = Invariant($"{layer.Type} flags={key.Flags}");
                    layers[name] = layers.GetValueOrDefault(name) + 1;
                    if (!names.Contains(key.Surface))
                    {
                        missing++;
                        Console.WriteLine($"{Path.GetFileName(path)}: no surface '{key.Surface}'");
                    }
                }
            }
        }

        Console.WriteLine(Invariant($"{skies} skies, {surfaceFiles} surface files, {surfaces} surfaces, {missing} keys name a missing surface"));
        foreach (var (name, count) in layers)
        {
            Console.WriteLine(Invariant($"  layer {name,-24} {count,4}"));
        }

        Console.WriteLine("surface keys: " + string.Join(", ", surfaceKeys.Select(pair => Invariant($"{pair.Key} {pair.Value}"))));
        Console.WriteLine("layer keys: " + string.Join(", ", layerKeys.Select(pair => Invariant($"{pair.Key} {pair.Value}"))));
        foreach (var (key, count) in parsed.OrderByDescending(pair => pair.Value))
        {
            Console.WriteLine(Invariant($"  first keyframe layer {key,-40} {count,4}"));
        }
        return 0;
    }

    private static int XmdCheck(string root)
    {
        int files = 0, failed = 0;
        long levels = 0, clusters = 0, vertices = 0, triangles = 0;
        foreach (var path in FilesOf(root, "*.xmd", recursive: true))
        {
            if (Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                var model = XmdModel.Open(path, allLevels: true);
                files++;
                foreach (var level in model.Levels)
                {
                    levels++;
                    clusters += level.Clusters.Count;
                    vertices += level.Clusters.Sum(cluster => cluster.Positions.Length);
                    triangles += level.Clusters.Sum(cluster => cluster.Triangles);
                }
            }
            catch (InvalidDataException e)
            {
                Console.WriteLine($"FAIL {path}: {e.Message}");
                failed++;
            }
        }

        Console.WriteLine(Invariant($"{files} models, {levels} levels of detail, {clusters} clusters, {vertices} vertices, {triangles} triangles, failed {failed}"));
        return failed == 0 ? 0 : 1;
    }

    private static int SurfaceCheck(string sbz1)
    {
        var all = new List<Surface>();
        foreach (var path in FilesOf(At(sbz1, "Worlds"), "*.xw", recursive: true))
        {
            all.AddRange(World.Open(path).Models.SelectMany(model => model.Surfaces));
        }

        var worldSurfaces = all.Count;
        all.AddRange(SurfaceContainer.ReadCompiled(At(sbz1, "surfaces", "CompiledSurfaces.xsu")));
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Count(string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
        var records = 0;
        foreach (var surface in all.SelectMany(surface => surface.Versions()))
        {
            records++;
            foreach (var layer in surface.Sequences.SelectMany(sequence => sequence.KeyFrames).SelectMany(frame => frame.Layers))
            {
                Count(Invariant($"rastermode {layer.RasterMode}"));
                Count(Invariant($"mapping {layer.Mapping}"));
                foreach (var operation in layer.Operations)
                {
                    Count(Invariant($"operation {operation.Name}"));
                }
            }
        }

        Console.WriteLine(Invariant($"{worldSurfaces} world surfaces + {all.Count - worldSurfaces} compiled, {records} records with chained versions"));
        foreach (var (key, count) in counts)
        {
            Console.WriteLine(Invariant($"  {key,-32} {count,6}"));
        }

        return 0;
    }

    /// <summary>The files a check reads. A folder without one is a wrong path, not a check passed (ReviewV11 T11-6).</summary>
    private static List<string> FilesOf(string root, string pattern, bool recursive = false)
    {
        var files = DataPath.EnumerateFiles(root, pattern, recursive).ToList();
        Require(files.Count > 0, $"No {pattern} under {root}");
        return files;
    }

    /// <summary>A file or folder of the game, whose names differ in case from one copy to another (ReviewV12 T12-5).</summary>
    private static string At(string root, params string[] parts) =>
        DataPath.Find(root, string.Join('/', parts)) ?? Path.Combine([root, .. parts]);

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
