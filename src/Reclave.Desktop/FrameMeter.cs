using System.Diagnostics;
using System.Globalization;
using System.Text;
using Reclave.Rendering;

namespace Reclave.Desktop;

/// <summary>
/// Frame times of the host (docs/plans/stage-5-7-client-effects.md, step 4): the wall time between
/// frames, the CPU time of the frame's update and of its drawing, the time procedural models took to
/// build their geometry, the device's draw calls, and what the scene drew — models, procedural models,
/// particles, batches. The title shows the last second; with --measure the host records a stretch of
/// frames once in the game and writes a summary.
/// The alloc lines meter the main thread (GC.GetAllocatedBytesForCurrentThread), all but one:
/// "alloc all-thread kb" is the whole process, so the audio decoder's PCM buffer per chunk
/// (PcmStreamingWorker) and the transport thread show there (ReviewV6 #287, R6-5). It reads
/// GC.GetTotalAllocatedBytes without the precise flag, which leaves out what the threads'
/// allocation contexts hold - a few KB a thread - so its mean says more than one frame.
/// </summary>
internal sealed class FrameMeter
{
    private readonly List<Frame> _recorded = [];
    private readonly Queue<Frame> _second = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _lastFrame = -1;
    private long _updateStart;
    private double _update;
    private long _drawStart;
    private long _lastAllocated = -1;
    private long _lastAllocatedAllThreads = -1;
    private long _serverStart = -1;
    private double _serverBytes;
    private double _secondTotal;
    private double _present;
    private double _hostServer;
    private double _hostReceive;

    /// <summary>The frame rate the recording buffers are sized for (<see cref="Start"/>).</summary>
    public const int MaxRecordedFps = 2000;

    public bool Recording { get; private set; }

    /// <summary>Seconds of wall time recorded so far.</summary>
    public double RecordedSeconds { get; private set; }

    /// <summary>The mean wall time of a frame over the last second, in milliseconds.</summary>
    public double LastSecondMean => _second.Count == 0 ? 0 : _secondTotal / _second.Count;

    public void BeginUpdate() => _updateStart = _clock.ElapsedTicks;

    /// <summary>ReviewV4 #242 (#151): the server ticks inside the host frame - their bytes
    /// are metered apart so the frame figure judges the client alone.</summary>
    public void BeginServer() => _serverStart = GC.GetAllocatedBytesForCurrentThread();

    public void EndServer()
    {
        if (_serverStart < 0) { return; }
        _serverBytes += GC.GetAllocatedBytesForCurrentThread() - _serverStart;
        _serverStart = -1;
    }

    public void EndUpdate() => _update = Milliseconds(_clock.ElapsedTicks - _updateStart);

    /// <summary>#26: the wall time of the frame's server part - its reads, ticks and updates - and of the
    /// client's receive (where a world's loading lands), so a measurement shows how long the server holds
    /// the host's frame (Р11).</summary>
    public void HostPhases(double serverMilliseconds, double receiveMilliseconds)
    {
        _hostServer = serverMilliseconds;
        _hostReceive = receiveMilliseconds;
    }

    // ReviewV4 #242: per-phase allocated bytes of the current frame, attributed by the
    // host around client.Frame, the scene render and the HUD; read and reset at EndDraw.
    private double _phaseFrameBytes;
    private double _phaseRenderBytes;
    private double _phaseHudBytes;
    private double _phaseEndBytes;
    private double _phaseUpdateBytes;
    private double _phasePreBytes;
    private double _phasePostBytes;
    private double _phaseVisibilityBytes;
    private double _phaseSinkBytes;
    private double _phaseRenderRestBytes;

    /// <summary>Attributes allocated bytes to a draw phase: 0 client.Frame, 1 client.Render, 2 HUD, 3 renderer End,
    /// 4 update outside the server tick (5 pre + 6 post), and inside the render 7 visibility, 8 the sink, 9 the client's rest.
    /// Main thread only: the audio worker's bytes show in "alloc all-thread kb" alone (ReviewV6 #287, R6-5).</summary>
    public void PhaseAlloc(int phase, long bytes)
    {
        switch (phase)
        {
            case 0: _phaseFrameBytes += bytes; break;
            case 1: _phaseRenderBytes += bytes; break;
            case 2: _phaseHudBytes += bytes; break;
            case 3: _phaseEndBytes += bytes; break;
            case 4: _phaseUpdateBytes += bytes; break;
            case 5: _phasePreBytes += bytes; break;
            case 6: _phasePostBytes += bytes; break;
            case 7: _phaseVisibilityBytes += bytes; break;
            case 8: _phaseSinkBytes += bytes; break;
            case 9: _phaseRenderRestBytes += bytes; break;
        }
    }

    public void BeginDraw() => _drawStart = _clock.ElapsedTicks;

    /// <summary>Время предыдущего Present входит в интервал до конца текущего Draw.</summary>
    public void EndPresent(double milliseconds) => _present = milliseconds;

    /// <summary>The end of a frame's drawing, before the device presents it.</summary>
    public void EndDraw(long drawCalls, long primitives, in SceneStatistics scene)
    {
        var now = _clock.ElapsedTicks;
        var draw = Milliseconds(now - _drawStart);
        var wall = _lastFrame < 0 ? 0 : Milliseconds(now - _lastFrame);
        _lastFrame = now;

        // ReviewV2 №151: байты кадра — дельта выделений потока между концами кадров.
        // ReviewV4 #242: a frame without a wall time (the first after Start) is not recorded,
        // but its bytes and phases still close here - they once landed in the next frame,
        // Start's own buffers with them.
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var frameBytes = _lastAllocated < 0 ? 0 : allocated - _lastAllocated;
        _lastAllocated = allocated;
        var allocatedAllThreads = GC.GetTotalAllocatedBytes();
        var allThreadBytes = _lastAllocatedAllThreads < 0 ? 0 : allocatedAllThreads - _lastAllocatedAllThreads;
        _lastAllocatedAllThreads = allocatedAllThreads;
        var frame = new Frame(wall, _update, draw, _present, scene.GeometryMilliseconds, drawCalls, primitives, scene.Drawn, scene.Procedural, scene.Particles, scene.Batches, scene.FlatRebuilds, frameBytes, allThreadBytes, _serverBytes, _phaseFrameBytes, _phaseRenderBytes, _phaseHudBytes, _phaseEndBytes, _phaseUpdateBytes, _phasePreBytes, _phasePostBytes, _phaseVisibilityBytes, _phaseSinkBytes, _phaseRenderRestBytes, _hostServer, _hostReceive);
        _serverBytes = 0;
        _phaseFrameBytes = 0;
        _phaseRenderBytes = 0;
        _phaseHudBytes = 0;
        _phaseEndBytes = 0;
        _phaseUpdateBytes = 0;
        _phasePreBytes = 0;
        _phasePostBytes = 0;
        _phaseVisibilityBytes = 0;
        _phaseSinkBytes = 0;
        _phaseRenderRestBytes = 0;
        if (wall <= 0)
        {
            return;
        }

        _second.Enqueue(frame);
        _secondTotal += wall;
        while (_secondTotal - _second.Peek().Wall > 1000)
        {
            _secondTotal -= _second.Dequeue().Wall;
        }

        if (Recording)
        {
            _recorded.Add(frame);
            RecordedSeconds += wall / 1000;
        }
    }

    /// <summary>
    /// Starts recording. ReviewV4 #242: the list of recorded frames is sized up front for
    /// <paramref name="seconds"/> at up to <see cref="MaxRecordedFps"/> frames a second, and the
    /// last second's queue for that rate too - grown while recording, they were the largest
    /// allocation of a measured frame (a 200-byte frame record, doubled arrays).
    /// </summary>
    public void Start(double seconds = 0)
    {
        _recorded.Clear();
        _recorded.EnsureCapacity((int)Math.Min(int.MaxValue / 2, Math.Ceiling(Math.Max(0, seconds) * MaxRecordedFps)) + MaxRecordedFps);
        _second.EnsureCapacity(MaxRecordedFps);
        // Первый интервал не должен захватывать прогрев и чтение заголовка сборки.
        _lastFrame = -1;
        RecordedSeconds = 0;
        Recording = true;
    }

    /// <summary>The recorded frames: mean, median, p95, p99 and maximum of each measure.</summary>
    public string Summary(string title)
    {
        var text = new StringBuilder();
        text.AppendLine(title);
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"frames {_recorded.Count}, seconds {RecordedSeconds:0.00}"));
        text.AppendLine("measure               mean   p50    p95    p99    max");
        Line("frame ms", frame => frame.Wall);
        Line("update cpu ms", frame => frame.Update);
        Line("server ms", frame => frame.HostServer);
        Line("client receive ms", frame => frame.HostReceive);
        Line("draw cpu ms", frame => frame.Draw);
        Line("present wait ms", frame => frame.Present);
        Line("geometry cpu ms", frame => frame.Geometry);
        Line("draw calls", frame => frame.DrawCalls);
        Line("primitives", frame => frame.Primitives);
        Line("models", frame => frame.Models);
        Line("effects", frame => frame.Effects);
        Line("particles", frame => frame.Particles);
        Line("batches", frame => frame.Batches);
        Line("flat rebuilds", frame => frame.FlatRebuilds);
        Line("alloc kb/frame", frame => frame.AllocBytes / 1024);
        Line("alloc all-thread kb", frame => frame.AllThreadAllocBytes / 1024);
        Line("server alloc kb", frame => frame.ServerAllocBytes / 1024);
        Line("frame w/o server kb", frame => (frame.AllocBytes - frame.ServerAllocBytes) / 1024);
        Line("alloc client-frame kb", frame => frame.PhaseFrameBytes / 1024);
        Line("alloc scene-render kb", frame => frame.PhaseRenderBytes / 1024);
        Line("alloc render-vis kb", frame => frame.PhaseVisibilityBytes / 1024);
        Line("alloc render-sink kb", frame => frame.PhaseSinkBytes / 1024);
        Line("alloc render-rest kb", frame => frame.PhaseRenderRestBytes / 1024);
        Line("alloc hud kb", frame => frame.PhaseHudBytes / 1024);
        Line("alloc renderer-end kb", frame => frame.PhaseEndBytes / 1024);
        Line("alloc update kb", frame => frame.PhaseUpdateBytes / 1024);
        Line("alloc update-pre kb", frame => frame.PhasePreBytes / 1024);
        Line("alloc update-post kb", frame => frame.PhasePostBytes / 1024);
        // #26: how many frames the server alone held past one and two frames of 60 Hz.
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"server over 16.7 ms: {_recorded.Count(frame => frame.HostServer > 1000 / 60.0)} frames, over 33.3 ms: {_recorded.Count(frame => frame.HostServer > 1000 / 30.0)}"));
        return text.ToString();

        void Line(string name, Func<Frame, double> measure)
        {
            var values = _recorded.Select(measure).Order().ToArray();
            if (values.Length == 0)
            {
                return;
            }

            text.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{name,-20} {values.Average(),6:0.###} {Percentile(values, 0.5),6:0.###} {Percentile(values, 0.95),6:0.###} {Percentile(values, 0.99),6:0.###} {values[^1],6:0.###}"));
        }
    }

    // The nearest rank of a sorted list.
    private static double Percentile(double[] sorted, double rank) => sorted[Math.Clamp((int)Math.Ceiling(rank * sorted.Length) - 1, 0, sorted.Length - 1)];

    private static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private readonly record struct Frame(
        double Wall, double Update, double Draw, double Present, double Geometry, double DrawCalls, double Primitives, double Models, double Effects, double Particles, double Batches, double FlatRebuilds, double AllocBytes, double AllThreadAllocBytes, double ServerAllocBytes, double PhaseFrameBytes, double PhaseRenderBytes, double PhaseHudBytes, double PhaseEndBytes, double PhaseUpdateBytes, double PhasePreBytes, double PhasePostBytes, double PhaseVisibilityBytes, double PhaseSinkBytes, double PhaseRenderRestBytes, double HostServer, double HostReceive);
}
