using System.Globalization;
using Reclave.Desktop;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class FrameMeterTests
{
    [Fact]
    public void AllThreadLineSeesTheAllocationsOfAnotherThread()
    {
        // ReviewV6 #287 (R6-5): the frame and phase lines meter the main thread only,
        // while the audio decoder allocates a PCM buffer per chunk on its own thread.
        // The all-thread line must show such bytes; the main-thread line must not.
        const int WorkerBytes = 16 << 20;
        var meter = new FrameMeter();
        var scene = default(SceneStatistics);
        meter.Start();
        meter.EndDraw(0, 0, scene);
        Thread.Sleep(2);
        meter.EndDraw(0, 0, scene);
        byte[]? kept = null;
        var worker = new Thread(() => kept = new byte[WorkerBytes]);
        worker.Start();
        worker.Join();
        Thread.Sleep(2);
        meter.EndDraw(0, 0, scene);
        Assert.NotNull(kept);

        var summary = meter.Summary("test");
        Assert.True(Max(summary, "alloc all-thread kb") >= WorkerBytes / 1024, summary);
        Assert.True(Max(summary, "alloc kb/frame") < WorkerBytes / 1024 / 2, summary);
    }

    [Fact]
    public void TheRecordingsOwnBuffersAreNoFramesBytes()
    {
        // ReviewV4 #242: Start sizes its buffers for the whole recording (megabytes), in the
        // frame before the first recorded one; that frame is not recorded and its bytes must
        // not land in the next one.
        var meter = new FrameMeter();
        var scene = default(SceneStatistics);
        meter.EndDraw(0, 0, scene);
        Thread.Sleep(2);
        meter.EndDraw(0, 0, scene);
        meter.Start(seconds: 8);
        for (var frame = 0; frame < 3; frame++)
        {
            meter.EndDraw(0, 0, scene);
            Thread.Sleep(2);
        }

        var summary = meter.Summary("test");
        Assert.True(Max(summary, "alloc kb/frame") < 64, summary);
    }

    [Fact]
    public void TheServersPartOfEachFrameIsRecordedAndItsStallsCounted()
    {
        // #26: how long the server held each host frame, and the client's receive apart from it.
        var meter = new FrameMeter();
        var scene = default(SceneStatistics);
        meter.Start();
        meter.EndDraw(0, 0, scene);
        foreach (var (server, receive) in new[] { (2.0, 0.5), (20.0, 1.0), (40.0, 3.0) })
        {
            Thread.Sleep(2);
            meter.HostPhases(server, receive);
            meter.EndDraw(0, 0, scene);
        }

        var summary = meter.Summary("test");
        Assert.Equal(40, Max(summary, "server ms"));
        Assert.Equal(3, Max(summary, "client receive ms"));
        Assert.Contains("server over 16.7 ms: 2 frames, over 33.3 ms: 1", summary, StringComparison.Ordinal);
    }

    // The last column of a summary line is the maximum.
    private static double Max(string summary, string name)
    {
        var line = summary.Split('\n').Single(line => line.StartsWith(name + " ", StringComparison.Ordinal));
        return double.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1], CultureInfo.InvariantCulture);
    }
}
