using System.Reflection;
using Reclave.Audio;
using Reclave.Formats.Sounds;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV4 #247: audio nits (stretch overflow, loop lookup, late errors, music retry).</summary>
public class SoundSystemTests
{
    private static SoundCatalog CatalogWithTestSound()
    {
        var catalog = (SoundCatalog)typeof(SoundCatalog)
            .GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(IReadOnlyList<WaveContainer>)])!
            .Invoke([Array.Empty<WaveContainer>()]);
        var sounds = (Dictionary<string, (WaveContainer, SoundDescription)>)typeof(SoundCatalog)
            .GetField("_sounds", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(catalog)!;
        sounds["test"] = (null!, new SoundDescription("test", ["w"], 100, 10, 0, 0, 1, 1, 0, 1, 0, 0, 0));
        return catalog;
    }

    private static Func<int, (WaveContainer Container, SoundDescription Sound)?> LoopFindOf(SoundSystem system) =>
        (Func<int, (WaveContainer Container, SoundDescription Sound)?>)typeof(SoundSystem)
            .GetMethod("Find", BindingFlags.NonPublic | BindingFlags.Instance)!
            .CreateDelegate(typeof(Func<int, (WaveContainer Container, SoundDescription Sound)?>), system);

    [Fact]
    public void StretchedByteCountComputesInLong()
    {
        // ReviewV4 №247 (R4-2): 2.2M frames × 256 (pitch byte 0) × stereo × 2 bytes wraps
        // in int but fits in long; past int.MaxValue Decode refuses the copy.
        Assert.Equal(16L, SoundSystem.StretchedByteCount(2, 2, 2));
        Assert.Equal(2_252_800_000L, SoundSystem.StretchedByteCount(2_200_000, 256, 2));
    }

    [Fact]
    public void LoopFindAllocatesNothingAndMatchesCaseInsensitively()
    {
        // ReviewV4 №247 (R4-3): the per-loop catalog lookup runs on a name slice, so the hot
        // path allocates nothing; the alternate lookup keeps the ordinal-ignore-case match.
        using var first = new SoundSystem(CatalogWithTestSound(), _ => "SND:TEST");
        var find = LoopFindOf(first);
        var hit = find(7);
        Assert.NotNull(hit);
        Assert.Equal("test", hit.Value.Sound.Name);
        using var second = new SoundSystem(CatalogWithTestSound(), _ => "SND:missing");
        using var third = new SoundSystem(CatalogWithTestSound(), _ => "CLS:x");
        Assert.Null(LoopFindOf(second)(7));
        Assert.Null(LoopFindOf(third)(7));

        // Windowed (FrameAllocationTests.Measure), not one 1000-call sum: in the parallel suite a
        // late tier-up once landed 3336 B in it; what a lookup allocates every time shows in each window.
        var (silent, report) = FrameAllocationTests.Measure(() => find(7), warmup: 100);
        Assert.True(silent, report);
    }

    [Fact]
    public void FailedStreamRecordsTheErrorAndCompletes()
    {
        // ReviewV4 №247 (R4-7): Fail writes the message before marking the stream completed,
        // so Pump can log a failure that lands between its Error and Completed reads.
        // PcmStream itself holds no thread or handle (the worker owns those): Fail alone is enough.
        var stream = new PcmStream("missing.xwc", new WaveInfo("w", 0, 100, 0, 0), 1, false);
        stream.Fail(new InvalidDataException("boom"));
        Assert.Contains("boom", stream.Error);
        Assert.True(stream.Completed);
    }

    [Fact]
    public void UnplayableStreamWaveLogsOnceAndStaysSilent()
    {
        // ReviewV5 #264 (R5-3): like the _waves negative cache for static waves - an
        // unplayable stream format stays unplayable, so UpdateLoops retrying every
        // frame while the listener is in radius must log once, not spam the journal.
        using var system = new SoundSystem(CatalogWithTestSound(), _ => "SND:test");
        var log = new List<string>();
        system.Log = log.Add;
        var start = typeof(SoundSystem).GetMethod(PrivateMembers.SoundSystem.StartVoice,
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        var wave = new WaveInfo("w", 0, 100, 0, (4000u << 14) | (1u << 6) | 2u);
        var container = (WaveContainer)typeof(WaveContainer)
            .GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
                [typeof(string), typeof(WaveInfo[]), typeof(SoundDescription[])])!
            .Invoke(["bad.xwc", new[] { wave }, Array.Empty<SoundDescription>()]);
        var sound = new SoundDescription("broken", ["w"], 100, 10, 0, 0, 1, 1, 0, 1, 0, 0, 0);
        object?[] voice = [2, container, sound, 1f, false, new System.Numerics.Vector3(), true, false];
        Assert.Null(start.Invoke(system, voice));
        Assert.Null(start.Invoke(system, voice));
        var line = Assert.Single(log);
        Assert.Contains("unplayable", line);
    }

    [Fact]
    public void UnplayableStreamChannelsLogOnceAndStaysSilent()
    {
        // ReviewV6 #287 (#257 rest): the rate here is playable (22050) - only
        // the channel count (3) refuses the stream. A gate that checked the
        // rate alone used to let this through to the device.
        using var system = new SoundSystem(CatalogWithTestSound(), _ => "SND:test");
        var log = new List<string>();
        system.Log = log.Add;
        var start = typeof(SoundSystem).GetMethod(PrivateMembers.SoundSystem.StartVoice,
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        var wave = new WaveInfo("w", 0, 100, 0, (22050u << 14) | (3u << 6) | 2u);
        var container = (WaveContainer)typeof(WaveContainer)
            .GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
                [typeof(string), typeof(WaveInfo[]), typeof(SoundDescription[])])!
            .Invoke(["bad.xwc", new[] { wave }, Array.Empty<SoundDescription>()]);
        var sound = new SoundDescription("broken", ["w"], 100, 10, 0, 0, 1, 1, 0, 1, 0, 0, 0);
        object?[] voice = [2, container, sound, 1f, false, new System.Numerics.Vector3(), true, false];
        Assert.Null(start.Invoke(system, voice));
        Assert.Null(start.Invoke(system, voice));
        var line = Assert.Single(log);
        Assert.Contains("unplayable", line);
        Assert.Contains("channels 3", line);
    }

    [Fact]
    public void RefusedStaticWaveIsReadOnceAndItsRetriesCostNothing()
    {
        // ReviewV6 #287 (R6-2): a loop in reach retries its start every frame. A static
        // wave Decode refuses (three Vorbis channels behind a stereo WAVEDESC) is read
        // once: the refusal is cached, so the retries neither read, log nor allocate -
        // the file is gone before them, and a re-read would log its absence. Nothing
        // here reaches the device, so the answer is the same with or without one.
        var path = Path.Combine(Path.GetTempPath(), "reclave-static-wave-" + Guid.NewGuid() + ".xwc");
        var ogg = Convert.FromBase64String(ThreeChannelOgg);
        File.WriteAllBytes(path, [.. new byte[WaveInfo.StreamOffset], .. ogg]);
        try
        {
            using var system = new SoundSystem(CatalogWithTestSound(), _ => "SND:test");
            var log = new List<string>();
            system.Log = log.Add;
            var start = typeof(SoundSystem).GetMethod(PrivateMembers.SoundSystem.StartVoice,
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            var wave = new WaveInfo("w", 0, WaveInfo.StreamOffset + ogg.Length, 0, (22050u << 14) | (2u << 6));
            Assert.False(wave.IsStream);
            var container = (WaveContainer)typeof(WaveContainer)
                .GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
                    [typeof(string), typeof(WaveInfo[]), typeof(SoundDescription[])])!
                .Invoke([path, new[] { wave }, Array.Empty<SoundDescription>()]);
            var sound = new SoundDescription("surround", ["w"], 100, 10, 0, 0, 1, 1, 0, 1, 0, 0, 0);
            object?[] voice = [2, container, sound, 1f, false, new System.Numerics.Vector3(), true, false];
            Assert.Null(start.Invoke(system, voice));
            File.Delete(path);
            // A bound delegate (the private Voice returns as object), not Invoke: the
            // retries are measured without the reflection call's own bytes.
            var retry = start.CreateDelegate<Func<int, WaveContainer, SoundDescription, float, bool, System.Numerics.Vector3, bool, bool, object?>>(system);
            Assert.Null(retry(2, container, sound, 1f, false, default, true, false));
            var (silent, report) = FrameAllocationTests.Measure(() => retry(2, container, sound, 1f, false, default, true, false));
            Assert.Empty(log);
            Assert.True(silent, report);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DecodeRefusesThreeChannelVorbis()
    {
        // ReviewV6 #287 (R7-5 rest): Decode itself refuses a 3-channel stream -
        // without the gate it came back as a stereo effect with the third
        // channel folded into the layout. The fixtures are 0.05 s of a 440 Hz
        // tone at 22050 Hz (libsndfile Vorbis), the mono one as the control.
        using var mono = SoundSystem.Decode(Convert.FromBase64String(MonoOgg), 1);
        Assert.NotNull(mono);
        Assert.Null(SoundSystem.Decode(Convert.FromBase64String(ThreeChannelOgg), 1));
    }

    [Fact]
    public void DecodeStopsAtItsSampleLimit()
    {
        // ReviewV9 muse-2: the samples grew without a limit and their count was checked only
        // after the whole stream: a broken static wave of silent packets decoded to gigabytes.
        // MonoOgg's audio 300 times over is 498,944 samples; 50,000 of them refuse it once
        // they are decoded, before the rest, and the whole stream comes through within its own.
        var ogg = RepeatedAudio(Convert.FromBase64String(MonoOgg), 300);
        long Allocated(Action decode)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            decode();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Assert.Null(SoundSystem.Decode(ogg, 1, 498_943));
        Microsoft.Xna.Framework.Audio.SoundEffect? whole = null;
        var all = Allocated(() => whole = SoundSystem.Decode(ogg, 1, 498_944));
        using (whole)
        {
            Assert.NotNull(whole);
            Assert.Equal(TimeSpan.FromSeconds(498_944 / 22050.0).TotalMilliseconds, whole.Duration.TotalMilliseconds, 1);
        }

        var refused = Allocated(() => Assert.Null(SoundSystem.Decode(ogg, 1, 50_000)));
        Assert.True(refused * 3 < all, $"refused at 50,000 samples after {refused} bytes, the whole stream {all}");
        Assert.True(SoundSystem.MaxStaticSamples >= 567_808 * 4, "the game's longest static wave is 567,808 samples");
    }

    // An Ogg Vorbis stream whose audio pages follow its headers `times` times: page numbers run on,
    // the end-of-stream flag goes to the last page, each page's CRC is computed again. Every
    // repeat but the first decodes more than the original's granule span (its first packet
    // overlaps the previous one), so granule positions run twice as fast, ahead of the samples:
    // NVorbis 0.10.4 trims nothing then, and an end granule far behind them hangs its ReadSamples.
    internal static byte[] RepeatedAudio(byte[] ogg, int times)
    {
        var pages = new List<(byte[] Page, long Granule)>();
        for (var at = 0; at < ogg.Length;)
        {
            var segments = ogg[at + 26];
            var size = 27 + segments;
            for (var i = 0; i < segments; i++) { size += ogg[at + 27 + i]; }
            pages.Add((ogg[at..(at + size)], BitConverter.ToInt64(ogg, at + 6)));
            at += size;
        }

        var headers = pages.TakeWhile(page => page.Granule == 0).ToList();
        var audio = pages.Skip(headers.Count).ToList();
        var length = audio[^1].Granule;
        var output = new List<byte>();
        var sequence = 0;
        foreach (var (page, _) in headers)
        {
            output.AddRange(Renumbered(page, sequence++, 0, last: false));
        }

        for (var round = 0; round < times; round++)
        {
            for (var i = 0; i < audio.Count; i++)
            {
                var last = round == times - 1 && i == audio.Count - 1;
                output.AddRange(Renumbered(audio[i].Page, sequence++, (round + 1) * length * 2, last));
            }
        }

        return [.. output];

        static byte[] Renumbered(byte[] source, int sequence, long granule, bool last)
        {
            var page = (byte[])source.Clone();
            page[5] = (byte)((page[5] & ~4) | (last ? 4 : 0));
            BitConverter.TryWriteBytes(page.AsSpan(6), granule);
            BitConverter.TryWriteBytes(page.AsSpan(18), sequence);
            Recrc(page);
            return page;
        }
    }

    // An Ogg page's checksum computed again: CRC-32, polynomial 0x04C11DB7, no reflection.
    internal static void Recrc(Span<byte> page)
    {
        page.Slice(22, 4).Clear();
        var crc = 0u;
        foreach (var value in page)
        {
            crc ^= (uint)value << 24;
            for (var bit = 0; bit < 8; bit++) { crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1; }
        }

        BitConverter.TryWriteBytes(page[22..], crc);
    }

    // 0.05 s, 440 Hz, 22050 Hz mono Vorbis (libsndfile).
    internal const string MonoOgg =
            "T2dnUwACAAAAAAAAAADMvp9LAAAAABWHAwUBHgF2b3JiaXMAAAAAASJWAAAAAAAAN7AAAAAAAACpAU9nZ1MAAAAAAAAAAAAAzL6f" +
            "SwEAAAAENFr4Dlr////////////////FA3ZvcmJpczQAAABYaXBoLk9yZyBsaWJWb3JiaXMgSSAyMDIwMDcwNCAoUmVkdWNpbmcg" +
            "RW52aXJvbm1lbnQpAQAAABIAAABFTkNPREVSPWxpYnNuZGZpbGUBBXZvcmJpcyJCQ1YBAEAAABhCECoFrWOOOsgVIYwZoqBCyinH" +
            "HULQIaMkQ4g6xjXHGGNHuWSKQsmB0JBVAABAAACkHFdQckkt55xzoxhXzHHoIOecc+UgZ8xxCSXnnHOOOeeSco4x55xzoxhXDnIp" +
            "Leecc4EUR4pxpxjnnHOkHEeKcagY55xzbTG3knLOOeecc+Ygh1JyrjXnnHOkGGcOcgsl55xzxiBnzHHrIOecc4w1t9RyzjnnnHPO" +
            "Oeecc84555xzjDHnnHPOOeecc24x5xZzrjnnnHPOOeccc84555xzIDRkFQCQAACgoSiK4igOEBqyCgDIAAAQQHEUR5EUS7Ecy9Ek" +
            "DQgNWQUAAAEACAAAoEiGpEiKpViOZmmeJnqiKJqiKquyacqyLMuy67ouEBqyCgBIAABQURTFcBQHCA1ZBQBkAAAIYCiKoziO5FiS" +
            "pVmeB4SGrAIAgAAABAAAUAxHsRRN8STP8jzP8zzP8zzP8zzP8zzP8zzP8zwNCA1ZBQAgAAAAgihkGANCQ1YBAEAAAAghGhlDnVIS" +
            "XAoWQhwRQx1CzkOppYPgKYUlY9JTrEEIIXzvPffee++B0JBVAAAQAABhFDiIgcckCCGEYhQnRHGmIAghhOUkWMp56CQI3YMQQric" +
            "e8u59957IDRkFQAACADAIIQQQgghhBBCCCmklFJIKaaYYoopxxxzzDHHIIMMMuigk046yaSSTjrKJKOOUmsptRRTTLHlFmOttdac" +
            "c69BKWOMMcYYY4wxxhhjjDHGGCMIDVkFAIAAABAGGWSQQQghhBRSSCmmmHLMMcccA0JDVgEAgAAAAgAAABxFUiRHciRHkiTJkixJ" +
            "kzzLszzLszxN1ERNFVXVVW3X9m1f9m3f1WXf9mXb1WVdlmXdtW1d1l1d13Vd13Vd13Vd13Vd13Vd14HQkFUAgAQAgI7kOI7kOI7k" +
            "SI6kSAoQGrIKAJABABAAgKM4iuNIjuRYjiVZkiZplmd5lqd5mqiJHhAasgoAAAQAEAAAAAAAgKIoiqM4jiRZlqZpnqd6oiiaqqqK" +
            "pqmqqmqapmmapmmapmmapmmapmmapmmapmmapmmapmmapmmapmkCoSGrAAAJAAAdx3EcR3Ecx3EkR5IkIDRkFQAgAwAgAABDURxF" +
            "cizHkjRLszzL00TP9FxRNnVTV20gNGQVAAAIACAAAAAAAADHczzHczzJkzzLczzHkzxJ0zRN0zRN0zRN0zRN0zRN0zRN0zRN0zRN" +
            "0zRN0zRN0zRN0zRN0zRN0zRNA0JDVgIAZAAAEJOQSk6xV0YpxiS0XiqkFJPUe6iYYkw67alCBikHuYdKIaWg094ypZBSDHunmELI" +
            "GOqhg5AxhbDX2nPPvfceCA1ZEQBEAQAAxiDGEGPIMSYlgxIxxyRkUiLnnJROSialpFZazKSEmEqLkXNOSiclk1JaC6llkkprJaYC" +
            "AAACHAAAAiyEQkNWBABRAACIMUgppBRSSjGnmENKKceUY0gp5ZxyTjnHmHQQKucYdA5KpJRyjjmnnHMSMgeVcw5CJp0AAIAABwCA" +
            "AAuh0JAVAUCcAACAkHOKMQgRYxBCCSmFUFKqnJPSQUmpg5JSSanFklKMlXNSOgkpdRJSKinFWFKKLaRUY2kt19JSjS3GnFuMvYaU" +
            "Yi2p1Vpaq7nFWHOLNffIOUqdlNY6Ka2l1mpNrdXaSWktpNZiaS3G1mLNKcacMymthZZiK6nF2GLLNbWYc2kt1xRjzynGnmusucec" +
            "gzCt1ZxayznFmHvMseeYcw+Sc5Q6Ka11UlpLrdWaWqs1k9Jaaa3GkFqLLcacW4sxZ1JaLKnFWFqKMcWYc4st19BarinGnFOLOcda" +
            "g5Kx9l5aqznFmHuKreeYczA2x547SrmW1nourfVecy5C1tyLaC3n1GoPKsaec87B2NyDEK3lnGrsPcXYe+45GNtz8K3W4FvNRcic" +
            "g9C5+KZ7MEbV2oPMtQiZcxA66CJ08Ml4lGoureVcWus91hp8zTkI0VruKcbeU4u9156bsL0HIVrLPcXYg4ox+JpzMDrnYlStwcec" +
            "g5C1FqF7L0rnIJSqtQeZa1Ay1yJ08MXooIsvAABgwAEAIMCEMlBoyIoAIE4AgEHIOaUYhEopCKGElEIoKVWMSciYg5IxJ6WUUloI" +
            "JbWKMQiZY1Iyx6SEEloqJbQSSmmplNJaKKW1llqMKbUWQymphVJaK6W0llqqMbVWY8SYlMw5KZljUkoprZVSWqsck5IxKKmDkEop" +
            "KcVSUouVc1Iy6Kh0EEoqqcRUUmmtpNJSKaXFklJsKcVUW4u1hlJaLKnEVlJqMbVUW4sx14gxKRlzUjLnpJRSUiultJY5J6WDjkrm" +
            "oKSSUmulpBQz5qR0DkrKIKNSUootpRJTKKW1klJspaTWWoy1ptRaLSW1VlJqsZQSW4sx1xZLTZ2U1koqMYZSWmsx5ppaizGUElsp" +
            "KcaSSmytxZpbbDmGUlosqcRWSmqx1ZZja7Hm1FKNKbWaW2y5xpRTj7X2nFqrNbVUY2ux5lhbb7XWnDsprYVSWislxZhai7HFWHMo" +
            "JbaSUmylpBhbbLm2FmMPobRYSmqxpBJjazHmGFuOqbVaW2y5ptRirbX2HFtuPaUWa4ux5tJSjTXX3mNNORUAADDgAAAQYEIZKDRk" +
            "JQAQBQAAGMMYYxAapZxzTkqDlHPOScmcgxBCSplzEEJIKXNOQkotZc5BSKm1UEpKrcUWSkmptRYLAAAocAAACLBBU2JxgEJDVgIA" +
            "UQAAiDFKMQahMUYp5yA0xijFGIRKKcack1ApxZhzUDLHnINQSuaccxBKCSGUUkpKIYRSSkmpAACAAgcAgAAbNCUWByg0ZEUAEAUA" +
            "ABhjnDPOIQqdpc5SJKmj1lFrKKUaS4ydxlZ767nTGnttuTeUSo2p1o5ry7nV3mlNPbccCwAAO3AAADuwEAoNWQkA5AEAEMYoxZhz" +
            "zhmFGHPOOecMUow555xzijHnnIMQQsWYc85BCCFzzjkIoYSSOecchBBK6JyDUEoppXTOQQihlFI65yCEUkopnXMQSimllAIAgAoc" +
            "AAACbBTZnGAkqNCQlQBAHgAAYAxCzklprWHMOQgt1dgwxhyUlGKLnIOQUou5RsxBSCnGoDsoKbUYbPCdhJRaizkHk1KLNefeg0ip" +
            "tZqDzj3VVnPPvfecYqw1595zLwAAd8EBAOzARpHNCUaCCg1ZCQDkAQAQCCnFmHPOGaUYc8w554xSjDHmnHOKMcacc85BxRhjzjkH" +
            "IWPMOecghJAx5pxzEELonHMOQgghdM45ByGEEDrnoIMQQgidcxBCCCGEAgCAChwAAAJsFNmcYCSo0JCVAEA4AAAAIYQQQgghhBBC" +
            "CCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBC" +
            "CCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEELonHPOOeecc84555xzzjnnnHPOOScAyLfCAcD/wcYZVpLOCkeDCw1Z" +
            "CQCEAwAACkEopWIQSiklkk46KZ2TUEopkYNSSumklFJKCaWUUkoIpZRSSggdlFJCKaWUUkoppZRSSimllFI6KaWUUkoppZTKOSml" +
            "k1JKKaVEzkkpIZRSSimlhFJKKaWUUkoppZRSSimllFJKKaWEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQCALgb" +
            "HAAgEmycYSXprHA0uNCQlQBASAAAoBRzjkoIKZSQUqiYoo5CKSmkUkoKEWPOSeochVBSKKmDyjkIpaSUQiohdc5BByWFkFIJIZWO" +
            "OugolFBSKiWU0jkopYQUSkoplZBCSKl0lFIoJZWUQiohlVJKSCWVEEoKnaRUSgqppFRSCJ10kEInJaSSSgqpk5RSKiWllEpKJXRS" +
            "QioppRBCSqmUEEpIKaVOUkmppBRCKCGFlFJKJaWSSkohlVRCCaWklFIooaRUUkoppZJSKQAA4MABACDACDrJqLIIG0248AAUGrIS" +
            "ACADAECUdNZpp0kiCDFFmScNKcYgtaQswxBTkonxFGOMOShGQw4x5JQYF0oIoYNiPCaVQ8pQUbm31DkFxRZjfO+xFwEAAAgCAASE" +
            "BAAYICiYAQAGBwgjBwIdAQQObQCAgQiZCQwKocFBJgA8QERIBQCJCYrShS4IIYJ0EWTxwIUTN5644YQObRAAAAAAABAA8AEAkFAA" +
            "ERHRzFVYXGBkaGxwdHh8gIQEAAAAAAAIAHwAACQiQERENHMVFhcYGRobHB0eHyAhAQAAAAAAAAAAQEBAAAAAAAAgAAAAQEBPZ2dT" +
            "AAROBAAAAAAAAMy+n0sCAAAAjNNUAgQXGx1NXKuRCeUbvv3lAAAAACeuc7ViYGlpaQB6umo7EQBy2FUAAAAAAICacgRAFi6985In" +
            "hgBeqip3ggZ4vsMuAfZ/f7QAAAAAjiOI3pa9Pmp1AN752V11BkAOJHoA+/2/xH2wbScAAOa67vOkWUHjNr3y01fG+cU3jfOLNo3j" +
            "haYUnjSl8KJN43jRpnG8aNM4XrRpHC/amegbikfxKB4A";

    // The same tone in three channels.
    internal const string ThreeChannelOgg =
            "T2dnUwACAAAAAAAAAAAcpR1sAAAAAHxWey0BHgF2b3JiaXMAAAAAAyJWAAAAAAAApRACAAAAAACpAU9nZ1MAAAAAAAAAAAAAHKUd" +
            "bAEAAAB8yTEkDlr////////////////FA3ZvcmJpczQAAABYaXBoLk9yZyBsaWJWb3JiaXMgSSAyMDIwMDcwNCAoUmVkdWNpbmcg" +
            "RW52aXJvbm1lbnQpAQAAABIAAABFTkNPREVSPWxpYnNuZGZpbGUBBXZvcmJpcyJCQ1YBAEAAABhCECoFrWOOOsgVIYwZoqBCyinH" +
            "HULQIaMkQ4g6xjXHGGNHuWSKQsmB0JBVAABAAACkHFdQckkt55xzoxhXzHHoIOecc+UgZ8xxCSXnnHOOOeeSco4x55xzoxhXDnIp" +
            "Leecc4EUR4pxpxjnnHOkHEeKcagY55xzbTG3knLOOeecc+Ygh1JyrjXnnHOkGGcOcgsl55xzxiBnzHHrIOecc4w1t9RyzjnnnHPO" +
            "Oeecc84555xzjDHnnHPOOeecc24x5xZzrjnnnHPOOeccc84555xzIDRkFQCQAACgoSiK4igOEBqyCgDIAAAQQHEUR5EUS7Ecy9Ek" +
            "DQgNWQUAAAEACAAAoEiGpEiKpViOZmmeJnqiKJqiKquyacqyLMuy67ouEBqyCgBIAABQURTFcBQHCA1ZBQBkAAAIYCiKoziO5FiS" +
            "pVmeB4SGrAIAgAAABAAAUAxHsRRN8STP8jzP8zzP8zzP8zzP8zzP8zzP8zwNCA1ZBQAgAAAAgihkGANCQ1YBAEAAAAghGhlDnVIS" +
            "XAoWQhwRQx1CzkOppYPgKYUlY9JTrEEIIXzvPffee++B0JBVAAAQAABhFDiIgcckCCGEYhQnRHGmIAghhOUkWMp56CQI3YMQQric" +
            "e8u59957IDRkFQAACADAIIQQQgghhBBCCCmklFJIKaaYYoopxxxzzDHHIIMMMuigk046yaSSTjrKJKOOUmsptRRTTLHlFmOttdac" +
            "c69BKWOMMcYYY4wxxhhjjDHGGCMIDVkFAIAAABAGGWSQQQghhBRSSCmmmHLMMcccA0JDVgEAgAAAAgAAABxFUiRHciRHkiTJkixJ" +
            "kzzLszzLszxN1ERNFVXVVW3X9m1f9m3f1WXf9mXb1WVdlmXdtW1d1l1d13Vd13Vd13Vd13Vd13Vd14HQkFUAgAQAgI7kOI7kOI7k" +
            "SI6kSAoQGrIKAJABABAAgKM4iuNIjuRYjiVZkiZplmd5lqd5mqiJHhAasgoAAAQAEAAAAAAAgKIoiqM4jiRZlqZpnqd6oiiaqqqK" +
            "pqmqqmqapmmapmmapmmapmmapmmapmmapmmapmmapmmapmmapmkCoSGrAAAJAAAdx3EcR3Ecx3EkR5IkIDRkFQAgAwAgAABDURxF" +
            "cizHkjRLszzL00TP9FxRNnVTV20gNGQVAAAIACAAAAAAAADHczzHczzJkzzLczzHkzxJ0zRN0zRN0zRN0zRN0zRN0zRN0zRN0zRN" +
            "0zRN0zRN0zRN0zRN0zRN0zRNA0JDVgIAZAAAEJOQSk6xV0YpxiS0XiqkFJPUe6iYYkw67alCBikHuYdKIaWg094ypZBSDHunmELI" +
            "GOqhg5AxhbDX2nPPvfceCA1ZEQBEAQAAxiDGEGPIMSYlgxIxxyRkUiLnnJROSialpFZazKSEmEqLkXNOSiclk1JaC6llkkprJaYC" +
            "AAACHAAAAiyEQkNWBABRAACIMUgppBRSSjGnmENKKceUY0gp5ZxyTjnHmHQQKucYdA5KpJRyjjmnnHMSMgeVcw5CJp0AAIAABwCA" +
            "AAuh0JAVAUCcAACAkHOKMQgRYxBCCSmFUFKqnJPSQUmpg5JSSanFklKMlXNSOgkpdRJSKinFWFKKLaRUY2kt19JSjS3GnFuMvYaU" +
            "Yi2p1Vpaq7nFWHOLNffIOUqdlNY6Ka2l1mpNrdXaSWktpNZiaS3G1mLNKcacMymthZZiK6nF2GLLNbWYc2kt1xRjzynGnmusucec" +
            "gzCt1ZxayznFmHvMseeYcw+Sc5Q6Ka11UlpLrdWaWqs1k9Jaaa3GkFqLLcacW4sxZ1JaLKnFWFqKMcWYc4st19BarinGnFOLOcda" +
            "g5Kx9l5aqznFmHuKreeYczA2x547SrmW1nourfVecy5C1tyLaC3n1GoPKsaec87B2NyDEK3lnGrsPcXYe+45GNtz8K3W4FvNRcic" +
            "g9C5+KZ7MEbV2oPMtQiZcxA66CJ08Ml4lGoureVcWus91hp8zTkI0VruKcbeU4u9156bsL0HIVrLPcXYg4ox+JpzMDrnYlStwcec" +
            "g5C1FqF7L0rnIJSqtQeZa1Ay1yJ08MXooIsvAABgwAEAIMCEMlBoyIoAIE4AgEHIOaUYhEopCKGElEIoKVWMSciYg5IxJ6WUUloI" +
            "JbWKMQiZY1Iyx6SEEloqJbQSSmmplNJaKKW1llqMKbUWQymphVJaK6W0llqqMbVWY8SYlMw5KZljUkoprZVSWqsck5IxKKmDkEop" +
            "KcVSUouVc1Iy6Kh0EEoqqcRUUmmtpNJSKaXFklJsKcVUW4u1hlJaLKnEVlJqMbVUW4sx14gxKRlzUjLnpJRSUiultJY5J6WDjkrm" +
            "oKSSUmulpBQz5qR0DkrKIKNSUootpRJTKKW1klJspaTWWoy1ptRaLSW1VlJqsZQSW4sx1xZLTZ2U1koqMYZSWmsx5ppaizGUElsp" +
            "KcaSSmytxZpbbDmGUlosqcRWSmqx1ZZja7Hm1FKNKbWaW2y5xpRTj7X2nFqrNbVUY2ux5lhbb7XWnDsprYVSWislxZhai7HFWHMo" +
            "JbaSUmylpBhbbLm2FmMPobRYSmqxpBJjazHmGFuOqbVaW2y5ptRirbX2HFtuPaUWa4ux5tJSjTXX3mNNORUAADDgAAAQYEIZKDRk" +
            "JQAQBQAAGMMYYxAapZxzTkqDlHPOScmcgxBCSplzEEJIKXNOQkotZc5BSKm1UEpKrcUWSkmptRYLAAAocAAACLBBU2JxgEJDVgIA" +
            "UQAAiDFKMQahMUYp5yA0xijFGIRKKcack1ApxZhzUDLHnINQSuaccxBKCSGUUkpKIYRSSkmpAACAAgcAgAAbNCUWByg0ZEUAEAUA" +
            "ABhjnDPOIQqdpc5SJKmj1lFrKKUaS4ydxlZ767nTGnttuTeUSo2p1o5ry7nV3mlNPbccCwAAO3AAADuwEAoNWQkA5AEAEMYoxZhz" +
            "zhmFGHPOOecMUow555xzijHnnIMQQsWYc85BCCFzzjkIoYSSOecchBBK6JyDUEoppXTOQQihlFI65yCEUkopnXMQSimllAIAgAoc" +
            "AAACbBTZnGAkqNCQlQBAHgAAYAxCzklprWHMOQgt1dgwxhyUlGKLnIOQUou5RsxBSCnGoDsoKbUYbPCdhJRaizkHk1KLNefeg0ip" +
            "tZqDzj3VVnPPvfecYqw1595zLwAAd8EBAOzARpHNCUaCCg1ZCQDkAQAQCCnFmHPOGaUYc8w554xSjDHmnHOKMcacc85BxRhjzjkH" +
            "IWPMOecghJAx5pxzEELonHMOQgghdM45ByGEEDrnoIMQQgidcxBCCCGEAgCAChwAAAJsFNmcYCSo0JCVAEA4AAAAIYQQQgghhBBC" +
            "CCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBC" +
            "CCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEELonHPOOeecc84555xzzjnnnHPOOScAyLfCAcD/wcYZVpLOCkeDCw1Z" +
            "CQCEAwAACkEopWIQSiklkk46KZ2TUEopkYNSSumklFJKCaWUUkoIpZRSSggdlFJCKaWUUkoppZRSSimllFI6KaWUUkoppZTKOSml" +
            "k1JKKaVEzkkpIZRSSimlhFJKKaWUUkoppZRSSimllFJKKaWEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQCALgb" +
            "HAAgEmycYSXprHA0uNCQlQBASAAAoBRzjkoIKZSQUqiYoo5CKSmkUkoKEWPOSeochVBSKKmDyjkIpaSUQiohdc5BByWFkFIJIZWO" +
            "OugolFBSKiWU0jkopYQUSkoplZBCSKl0lFIoJZWUQiohlVJKSCWVEEoKnaRUSgqppFRSCJ10kEInJaSSSgqpk5RSKiWllEpKJXRS" +
            "QioppRBCSqmUEEpIKaVOUkmppBRCKCGFlFJKJaWSSkohlVRCCaWklFIooaRUUkoppZJSKQAA4MABACDACDrJqLIIG0248AAUGrIS" +
            "ACADAECUdNZpp0kiCDFFmScNKcYgtaQswxBTkonxFGOMOShGQw4x5JQYF0oIoYNiPCaVQ8pQUbm31DkFxRZjfO+xFwEAAAgCAASE" +
            "BAAYICiYAQAGBwgjBwIdAQQObQCAgQiZCQwKocFBJgA8QERIBQCJCYrShS4IIYJ0EWTxwIUTN5644YQObRAAAAAAABAA8AEAkFAA" +
            "ERHRzFVYXGBkaGxwdHh8gIQEAAAAAAAIAHwAACQiQERENHMVFhcYGRobHB0eHyAhAQAAAAAAAAAAQEBAAAAAAAAgAAAAQEBPZ2dT" +
            "AAROBAAAAAAAABylHWwCAAAALFa5OgRJTlrUXKuRCRWNxq6pXUI7Xa6Ab99d8O0vBwD49pcDAHz7ywEAAAAAAACAE9e5WjGwtLQ0" +
            "wIm3P1gxsLS0BHDinYUVA0tLSwPu7+/vAXq6ajsRAHLoPJX3AgCUECkq7wUAKGFX2VV2FQAAAAAAAAAAAAAAAAAAgJpyBAA15QgA" +
            "asoRAFm49M5LnhgCyMLdd1rRKQSQhUvvvOSJIV6qKneCBni+w+apvBeUUE6hIhQpKu8FJVRS5Ijscpe7BNj//dECgP3fHy0A8L8/" +
            "WgAABAAAAAAAAOA4guht2eujVgcAxxFEb0te/7c6ADiOIPrZ1vxf7gA4Ad752V11BkAOk5zdVWUB5HDI2ZxVTgXkQKJHokeiB7Df" +
            "/0vcB4D9/l/iPgDs979nH2zbtm3bOSoKAAAAAJjrus+TZgWN2/QCWN11jx/4luq4TS+Aua77POmroHGbrvz0lXF+8clPXxnnF5/8" +
            "9JVxPH3TOL9o0zimcX7RpnFM4/zim8b3F5pSeNL0ok0pvND0ok3jeNGmFF60aRwvKbzQNI6XFF5oSuGpTeN40aZxbRrHizaNU0nh" +
            "SSWFF20ax4uGF20ax5P8BM5E31Ccib7wKB6PAsUD";

    [Fact]
    public void MusicFailureIsLoggedOncePerPendingPair()
    {
        // ReviewV4 №247 (#151) + ReviewV7 R7-3: the reset in PlayMusic is pinned
        // hermetically - the retry gate is pushed an hour out, so PlayMusic of a
        // new pair resets the latch and returns before any device work; the old
        // version only poked the latch and survived deleting the reset.
        using var system = new SoundSystem(CatalogWithTestSound(), _ => "SND:test");
        Assert.True(system.NoteMusicFailure());
        Assert.False(system.NoteMusicFailure());
        var retryAfter = typeof(SoundSystem).GetField(PrivateMembers.SoundSystem.MusicRetryAfter,
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        retryAfter.SetValue(system, System.Diagnostics.Stopwatch.GetTimestamp() + (System.Diagnostics.Stopwatch.Frequency * 3600));
        system.PlayMusic("new-atmosphere", "new-battle");
        Assert.True(system.NoteMusicFailure());
        Assert.False(system.NoteMusicFailure());
    }

    // ReviewV10 I-12: the pause menu stops the game, and its own buttons were cut with it.
    [AudioDeviceFact]
    public void AButtonOfThePauseMenuSoundsInThePause()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        var path = Path.Combine(Path.GetTempPath(), "reclave-button-" + Guid.NewGuid() + ".xwc");
        try
        {
            using var system = new SoundSystem(Music(path), _ => "SND:theme") { Volume = 0 };
            Assert.True(system.Device.Update());
            system.PlayUi("theme");
            system.PlayOwn("theme", default);
            var channels = (System.Collections.IEnumerable)typeof(SoundSystem).GetField("_channels", Hidden)!.GetValue(system)!;
            var voices = channels.Cast<System.Collections.IEnumerable>().SelectMany(channel => channel.Cast<object>()).ToArray();
            Assert.Equal(2, voices.Length);
            var instances = voices.Select(voice => (Microsoft.Xna.Framework.Audio.SoundEffectInstance)voice.GetType().GetProperty("Instance", Hidden)!.GetValue(voice)!).ToArray();
            foreach (var instance in instances) { instance.Play(); }
            system.Update(default, System.Numerics.Vector3.UnitX, paused: true);
            Assert.NotEqual(Microsoft.Xna.Framework.Audio.SoundState.Paused, instances[0].State);
            Assert.Equal(Microsoft.Xna.Framework.Audio.SoundState.Paused, instances[1].State);
        }
        finally { File.Delete(path); }
    }

    [AudioDeviceFact]
    public void MusicKeepsNoneOfThePcmItHasPlayed()
    {
        // ReviewV11 C11-1: only the speech on a channel reads its amplitude. Music queued every buffer for
        // it and nobody took them back: ~0.6 GB an hour a track.
        var path = Path.Combine(Path.GetTempPath(), "reclave-music-" + Guid.NewGuid() + ".xwc");
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        try
        {
            using var system = new SoundSystem(Music(path), _ => "") { MusicVolume = 0 };
            Assert.True(system.Device.Update());
            system.UpdateMusic("theme;", 0);
            var limit = System.Diagnostics.Stopwatch.StartNew();
            while (system.SubmittedBuffers < 6 && limit.Elapsed < TimeSpan.FromSeconds(10))
            {
                Microsoft.Xna.Framework.FrameworkDispatcher.Update();
                system.Update(default, System.Numerics.Vector3.UnitX);
                Thread.Sleep(5);
            }
            Assert.True(system.SubmittedBuffers >= 6, $"buffers={system.SubmittedBuffers}, voices={system.MusicVoices}");
            var playing = (System.Collections.IDictionary)typeof(SoundSystem).GetField("_musicVoices", Hidden)!.GetValue(system)!;
            var playback = Assert.Single(playing.Values.Cast<object>());
            var voice = playback.GetType().GetProperty("A", Hidden)!.GetValue(playback)!;
            Assert.Null(voice.GetType().GetProperty("Amplitude", Hidden)!.GetValue(voice));
        }
        finally { File.Delete(path); }
    }

    // A catalogue of one streamed sound, "theme", in a file of its own.
    private static SoundCatalog Music(string path)
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        var ogg = Convert.FromBase64String(MonoOgg);
        File.WriteAllBytes(path, [.. new byte[WaveInfo.StreamOffset], .. ogg]);
        WaveInfo[] waves = [new("theme", 0, WaveInfo.StreamOffset + ogg.Length, 1102, (22050u << 14) | (1u << 6) | 2u)];
        SoundDescription[] sounds = [new("theme", ["theme"], 100, 10, 0, 0, 1, 1, 0, 1, 0, 0, 0)];
        var container = (WaveContainer)typeof(WaveContainer).GetConstructor(Hidden, [typeof(string), typeof(WaveInfo[]), typeof(SoundDescription[])])!
            .Invoke([path, waves, sounds]);
        return (SoundCatalog)typeof(SoundCatalog).GetConstructor(Hidden, [typeof(IReadOnlyList<WaveContainer>)])!.Invoke([new[] { container }]);
    }

    [Fact]
    public void DecodeChannelGateRejectsNonMonoStereo()
    {
        // ReviewV7 R7-5: Decode refuses what it cannot lay out, through the same
        // gate StartVoice uses - channels of 3+ used to be silently mapped to
        // Stereo with the rest mixed away.
        Assert.False(SoundSystem.IsSupportedChannels(0));
        Assert.True(SoundSystem.IsSupportedChannels(1));
        Assert.True(SoundSystem.IsSupportedChannels(2));
        Assert.False(SoundSystem.IsSupportedChannels(3));
        Assert.False(SoundSystem.IsSupportedChannels(6));
    }

    [Fact]
    public void AudioDeviceUpdateIsThrottledWithinRetryWindow()
    {
        // ReviewV6 #287 (#247 rest) + ReviewV7 R7-4: no tautology - within the
        // retry window a second Update makes no new attempt and reports the same.
        using var device = new AudioDevice();
        var first = device.Update();
        var attempts = device.Attempts;
        var second = device.Update();
        Assert.Equal(first, second);
        Assert.Equal(attempts, device.Attempts);
    }

    [Fact]
    public void FailedInitializationsLogTheOutageOnce()
    {
        // ReviewV6 #287 (#247 rest): Update's no-device branch with the MonoGame call
        // passed in, so the "log every retry" mutant at the call site dies on any
        // machine - with a sound card, on OpenAL's null backend or with no device.
        using var device = new AudioDevice();
        var log = new List<string>();
        device.Log = log.Add;
        var attempts = device.Attempts;
        static void Fail() => throw new Microsoft.Xna.Framework.Audio.NoAudioHardwareException("test outage");
        Assert.False(device.TryInitialize(Fail));
        Assert.False(device.TryInitialize(Fail));
        Assert.False(device.TryInitialize(Fail));
        Assert.Contains("test outage", Assert.Single(log));
        Assert.Equal(attempts + 3, device.Attempts);
        device.HearDevice();
        Assert.False(device.TryInitialize(Fail));
        Assert.Equal(2, log.Count);
        Assert.True(device.TryInitialize(() => { }));
        Assert.Equal(2, log.Count);
    }

    [Fact]
    public void AnsweringDeviceRearmsTheOutageLog()
    {
        // ReviewV6 #287 (#247 rest): the real Update, so the rearm in its answer branch is
        // watched too. CI runs on OpenAL's null backend and a machine with a sound card
        // has its own - both answer. With neither there is no answer to rearm on, and
        // the test has nothing to check.
        using var device = new AudioDevice();
        Assert.True(device.NoteOutage());
        if (!device.Update()) { return; }
        Assert.True(device.NoteOutage());
    }

    [Fact]
    public void SettledFrameUpdateAllocatesNothing()
    {
        // ReviewV4 #242 (#151): the sound's frame - device poll, music pump, loops out of
        // reach, the voice channels - allocates nothing, with a device or without one (the
        // outage branch walked the voices through SelectMany). The device itself is retried
        // once a second (a name string, without a device an exception), and the warm-up
        // frame takes that retry; the measured frames last far less than a second, and a retry
        // that still lands in one (a busy machine) is one window of the majority rule.
        using var system = new SoundSystem(CatalogWithTestSound(), _ => "SND:test");
        system.Loop(1, 0, 7, new System.Numerics.Vector3(100_000, 0, 0));
        system.Loop(2, 1, 8, new System.Numerics.Vector3(-100_000, 0, 0), System.Numerics.Vector3.UnitX);
        system.Update(System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitX);
        system.Update(System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitX);
        var i = 0;
        var (silent, report) = FrameAllocationTests.Measure(() =>
        {
            system.Update(new System.Numerics.Vector3(i % 100, 0, 0), System.Numerics.Vector3.UnitX, paused: (i & 8) != 0);
            i++;
        });
        Assert.True(silent, report);
        Assert.Equal(0, system.Voices);
    }

    // ReviewV9 I9-5: AudioDevice and GraphicsMeasurement reach private members of MonoGame
    // 3.8.6.1 that no compiler checks; a MonoGame bump that renames or retypes one fails here, not
    // in a player's game at the first lost device.
    [Fact]
    public void TheMonoGameMembersTheCodeReachesStillExist()
    {
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic;
        var state = typeof(Microsoft.Xna.Framework.Audio.SoundEffect).GetField("_systemState", Hidden | System.Reflection.BindingFlags.Static);
        Assert.NotNull(state);
        Assert.True(state.FieldType.IsEnum);
        Assert.Equal(0, Convert.ToInt32(Enum.Parse(state.FieldType, "NotInitialized"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(2, Convert.ToInt32(Enum.Parse(state.FieldType, "FailedToInitialized"), System.Globalization.CultureInfo.InvariantCulture));

        var instance = typeof(Microsoft.Xna.Framework.Audio.SoundEffectInstance);
        Assert.Equal(typeof(int), instance.GetField("SourceId", Hidden | System.Reflection.BindingFlags.Instance)?.FieldType);
        Assert.Equal(typeof(bool), instance.GetField("HasSourceId", Hidden | System.Reflection.BindingFlags.Instance)?.FieldType);
        Assert.Equal(typeof(int), typeof(Microsoft.Xna.Framework.Graphics.Texture).GetField("glTexture", Hidden | System.Reflection.BindingFlags.Instance)?.FieldType);
    }

    // ReviewV9 I9-5: the UnsafeAccessor path itself — Capture reads a playing voice's source and
    // Reopen brings back a voice whose source the device let go. CI runs on OpenAL's null backend;
    // a machine with a sound card plays a second of silence. Without any output there is no voice.
    [Fact]
    public void AVoiceCapturedPlayingPlaysAgainAfterTheDeviceIsReopened()
    {
        using var device = new AudioDevice();
        if (!device.Update()) { return; }
        using var effect = new Microsoft.Xna.Framework.Audio.SoundEffect(new byte[22050 * 2], 22050, Microsoft.Xna.Framework.Audio.AudioChannels.Mono);
        using var voice = effect.CreateInstance();
        voice.IsLooped = true;
        voice.Play();
        device.Track(voice);

        device.Capture();
        Assert.Equal(0x1012, device.SnapshotOf(voice).State); // AL_PLAYING, read through SourceId

        voice.Stop(); // MonoGame hands the source back to its pool: HasSourceId goes false
        Assert.True(device.Reopen());
        Assert.Equal(Microsoft.Xna.Framework.Audio.SoundState.Playing, voice.State);
        voice.Stop();
    }

    [Fact]
    public void OutageLogLatchFiresOnceAndRearmsWhenTheDeviceAnswers()
    {
        // ReviewV6 #287 (#247 rest): hermetic - the latch itself, on any machine; its
        // call sites in Update are watched by FailedInitializationsLogTheOutageOnce and
        // AnsweringDeviceRearmsTheOutageLog.
        using var device = new AudioDevice();
        Assert.True(device.NoteOutage());
        Assert.False(device.NoteOutage());
        device.HearDevice();
        Assert.True(device.NoteOutage());
        Assert.True(AudioDevice.RetryDue(100, 100));
        Assert.False(AudioDevice.RetryDue(99, 100));
        // ReviewV9 I9-6: a healthy device is not reopened for the output it is first heard on.
        Assert.False(AudioDevice.NeedsReopen(true, null, "Speakers"));
        Assert.False(AudioDevice.NeedsReopen(true, "Speakers", "Speakers"));
        Assert.True(AudioDevice.NeedsReopen(true, "Speakers", "Headphones"));
        Assert.True(AudioDevice.NeedsReopen(false, "Speakers", "Speakers"));
    }
}
