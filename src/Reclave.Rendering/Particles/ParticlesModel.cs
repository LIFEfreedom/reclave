using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_Particles (GameClasses.dll, class "Particles"; analysis/work/stage57/
/// research-particles.md): a system of particles born in cells of time from a parameter string, each
/// one's life, place, motion, size, rotation and colour drawn from the MFloat table by its seed, so
/// that every client sees the same picture for the same time and anim0. The frame (slot 32, 1011E060)
/// works out the level of detail, the emitter's matrix and history and the cells to draw, the births
/// (1011DF40) fill batches of 64, and each batch goes through the stages of 10118740 to its vertices:
/// a triangle per particle, or a quad, facing the camera or stretched along the velocity. Р15, row 9:
/// the formulas are the original's, the byte-wide seed steps of its SSE paths included, except τ,
/// which is age / L exactly instead of the 12-bit rcpps.
/// </summary>
public sealed partial class ParticlesModel : ProceduralModel
{
    // 1011E060: the distances of the five level-of-detail groups and the inverse widths of their fades.
    private static ReadOnlySpan<float> LodDistances => [300, 650, 1000, 2000, 4000];

    private static ReadOnlySpan<float> LodRates => [0.0099999998f, 0.0099999998f, 0.0066666668f, 0.0049999999f, 0.0033333334f];

    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;
    private string? _materialName;

    /// <summary>The keys of the system; the frame may add nh and qd for good, as the original's does.</summary>
    public ParticleParameters Parameters { get; private set; } = new();

    /// <summary>GetParam(10): by its carrier's time, unless ct says by the clock.</summary>
    public override bool TakesCarrierTime => (Parameters.Flags & ParticleFlags.ClientTime) == 0;

    /// <summary>Slot 28, 10115700: a history of the emitter unless the system has nh.</summary>
    public override IModelInstance? CreateInstance(in ModelInstanceRequest request) =>
        (Parameters.Flags & ParticleFlags.NoHistory) != 0 ? null : new ParticleHistory(Parameters.HistoryStep, this);

    /// <summary>
    /// Slot 14, 101169D0: where a particle can get from its emitter (the server's box, Р15 row 10), about
    /// every place the history has the emitter at. Unlike the original's (ReviewV11 R11-2), in the axes of
    /// <paramref name="matrix"/> and not in those DR or WR turn it to, which made such trails blink; and
    /// since a particle flies off as its emitter was turned at its birth, a turned one reaches as far
    /// in every direction.
    /// </summary>
    public override Box3 Box(in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var box = Box(animation);
        var turns = Parameters.Rotate != Vector3.Zero || (Parameters.Flags & ParticleFlags.WorldRotation) != 0;
        var (min, max) = (Vector3.Zero, Vector3.Zero);
        if (animation.Instance is ParticleHistory history)
        {
            (min, max, var turned) = history.Span(matrix);
            turns |= turned;
        }

        if (turns)
        {
            var reach = new Vector3(Vector3.Max(Vector3.Abs(box.Min), Vector3.Abs(box.Max)).Length());
            box = new Box3(-reach, reach);
        }

        return new Box3(box.Min + min, box.Max + max);
    }

    /// <summary>
    /// Slot 31, 10117BE0: the emitter's matrix and the model's time as the class takes them — the world's
    /// rotation with wr, the time (time + TO)·TS, then DR's turns per second about Z, Y and X.
    /// </summary>
    public void Shape(ref Matrix4x4 matrix, ref float time)
    {
        var p = Parameters;
        if ((p.Flags & ParticleFlags.WorldRotation) != 0)
        {
            matrix.M11 = 1;
            matrix.M12 = 0;
            matrix.M13 = 0;
            matrix.M21 = 0;
            matrix.M22 = 1;
            matrix.M23 = 0;
            matrix.M31 = 0;
            matrix.M32 = 0;
            matrix.M33 = 1;
        }

        time = (float)((double)p.TimeOffset + time);
        time = (float)((double)time * p.TimeScale);
        if (p.Rotate != Vector3.Zero)
        {
            Turn(ref matrix, time);
        }
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var workspace = frame.Particles;
        workspace.BeginSystem();
        if (!Simulate(workspace, frame.View, animation, matrix))
        {
            return;
        }

        Emit(frame, workspace, animation, matrix);
    }

    protected override void OnCreate(string parameters)
    {
        Parameters = ParticleParameters.Parse(parameters);
        AddSurface(Parameters.Surface);
    }

    /// <summary>
    /// 1011E060 up to the vertices: the system's particles of a frame into <paramref name="workspace"/>'s
    /// chain, batch by batch. False when the system draws nothing this frame.
    /// </summary>
    internal bool Simulate(ParticleWorkspace workspace, in GeometryView view, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var p = Parameters;
        workspace.ViewportScale = view.ViewportScale;
        workspace.CameraX = view.Right;
        workspace.CameraY = -view.Up;
        workspace.CameraZ = view.Forward;
        workspace.Eye = view.Eye;

        // The level of detail by the emitter's distance (1003BAA0 with the engine's lod offset 0 and scale 1).
        if ((p.Flags & ParticleFlags.NoLod) != 0)
        {
            workspace.Lod.AsSpan().Fill(1);
            workspace.LodMask = 0;
        }
        else
        {
            var distance = (matrix.Translation - view.Eye).Length();
            if (distance > 4000)
            {
                return false;
            }

            workspace.LodMask = 0;
            for (var g = 0; g < 5; g++)
            {
                workspace.Lod[g] = Clamp01((LodDistances[g] - distance) * (double)LodRates[g]);
                if (g < 4 && workspace.Lod[g] < 0.001)
                {
                    workspace.LodMask |= 1 << g;
                }
            }
        }

        if ((p.Alpha.Mode & ParticleBlockMode.None) != 0)
        {
            return false;
        }

        // 10113580: the carrier's instance as a history; a carrier without one makes the class nh for good.
        var history = animation.Instance as ParticleHistory;
        if (history is null)
        {
            p.Flags |= ParticleFlags.NoHistory;
        }
        else
        {
            history.Step = p.HistoryStep;
        }

        workspace.History = history;
        workspace.Emitter = matrix;
        var time = animation.Time0;
        workspace.Duration = animation.Time1;
        workspace.DurationInverse = workspace.Duration <= 0 ? 0 : (float)(1.0 / workspace.Duration);
        var shaped = matrix;
        Shape(ref shaped, ref time);
        if (history is not null)
        {
            history.Push(shaped, time, animation.Colors3);
        }
        else if ((p.Flags & ParticleFlags.WorldRotation) != 0)
        {
            ref var emitter = ref workspace.Emitter;
            (emitter.M11, emitter.M12, emitter.M13) = (1, 0, 0);
            (emitter.M21, emitter.M22, emitter.M23) = (0, 1, 0);
            (emitter.M31, emitter.M32, emitter.M33) = (0, 0, 1);
        }

        if ((p.Flags & ParticleFlags.Early) != 0)
        {
            time = (float)(time + 0.025);
        }

        if ((p.Flags & ParticleFlags.NoHistory) != 0 && p.Rotate != Vector3.Zero)
        {
            Turn(ref workspace.Emitter, time);
        }

        workspace.Time = time;
        if (p.EmitStop > 0 && p.LifeAverage + p.EmitStop < time)
        {
            return false;
        }

        workspace.Fade = SystemFade(p, time, workspace.Duration);
        if ((p.Flags & ParticleFlags.FadeStill) != 0 && history is not null && history.IsStill())
        {
            return false;
        }

        // The cells of births: the newest one and how many reach back a life.
        workspace.Cell = CellOf((float)(time / (double)p.TimeCell));
        workspace.Cells = Math.Min(workspace.Cell, CellOf((float)(p.LifeAverage / (double)p.TimeCell))) + 1;
        if (Math.Max(Math.Max(p.Size.V0, p.Size.V1), Math.Max(p.Size.V2, p.Size.V3)) > 15)
        {
            p.Flags |= ParticleFlags.Quads;
        }

        Births(workspace, animation.Anim0);
        return workspace.Chain.Count > 0;
    }

    // The fade of the whole system (1021DE58): in over 2·FI from 0, out over 2·FI before the duration.
    private static float SystemFade(ParticleParameters p, float time, float duration)
    {
        var u = (float)(time / (double)p.TimeScale);
        var left = (float)(duration - (double)u);
        var fadeIn = u <= 0 ? 0 : u >= p.SystemFadeIn ? 1 : (float)(u / (double)p.SystemFadeIn);
        var fade = 1f;
        if (duration > 0)
        {
            fade = left <= 0 ? 0 : left < p.SystemFadeOut ? (float)(left / (double)p.SystemFadeOut) : 1;
        }

        return Math.Min(fadeIn, fade);
    }

    // 1011DF40: the cells from the newest back, PP particles each; a particle of a faded-out group is
    // not born. Its seed is cell + 100·k + anim0, its time of birth the cell's start plus up to TCS of
    // the cell by its first random number. The newest MostBirths of them: the rest of a system that asks
    // for more is not born (docs/decisions.md, 67).
    private void Births(ParticleWorkspace workspace, short anim0)
    {
        var p = Parameters;
        var spread = (float)((double)p.TimeCellSpread * p.TimeCell);
        var births = p.ParticlesPerCell > 0 ? ParticleParameters.MostBirths : 0;
        for (var j = 0; j < workspace.Cells && births > 0; j++)
        {
            var cell = workspace.Cell - j;
            for (var k = 0; k < p.ParticlesPerCell && births > 0; k++, births--)
            {
                var id = k + (p.ParticlesPerCell * cell);
                if ((workspace.LodMask & id) != 0)
                {
                    continue;
                }

                var seed = cell + (100 * k) + anim0;
                var birth = (float)((cell * (double)p.TimeCell) + (MFloatRandom.GetRand(seed) * (double)spread));
                var n = workspace.Count;
                workspace.Id[n] = id;
                workspace.Birth[n] = birth;
                workspace.Age[n] = (float)(workspace.Time - (double)birth);
                workspace.Seed[n] = seed;
                workspace.Count = n + 1;
                if (workspace.Count == ParticleWorkspace.BatchSize)
                {
                    if (!Batch(workspace))
                    {
                        return;
                    }

                    workspace.Count = 0;
                }
            }
        }

        if (workspace.Count > 0)
        {
            Batch(workspace);
        }
    }

    // The draw: the chain's batches into the frame's geometry with the system's surface and priority
    // (1011E060's end): the surface's priority and the transparent base of the emitter, plus SU's
    // number · 0.01 and the surface's DRAWORDER · 0.001. The chain is drawn from its last batch back,
    // as the renderer walks it from its head (VB+152) — an assumption for systems of over 64 particles.
    private void Emit(ProceduralFrame frame, ParticleWorkspace workspace, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var p = Parameters;
        var surface = workspace.Overflow && (p.Flags & ParticleFlags.ShowOverflow) != 0 ? "$$$DEFAULT$$$" : p.Surface;
        if (!ReferenceEquals(_materials, frame.Materials) || _materialName != surface)
        {
            _materials = frame.Materials;
            _materialName = surface;
            _material = frame.Materials.Surface(surface);
        }

        var offset = (float)((p.SurfacePriority * 0.0099999998) + ((_material?.DrawOrder ?? 0) * 0.001));
        var transparent = _material?.Transparent ?? true;
        var geometry = frame.Geometry;
        geometry.Begin(_material, new DrawPriority(transparent, offset, matrix.Translation), animation.Time0);
        var quads = (p.Flags & ParticleFlags.Quads) != 0;
        var corners = quads ? 4 : 3;
        var normal = -frame.View.Forward;
        var all = workspace.Corners;
        var colors = workspace.CornerColors;
        var chain = workspace.Chain;
        for (var b = chain.Count - 1; b >= 0; b--)
        {
            var (first, count) = chain[b];
            for (var i = first; i < first + count; i++)
            {
                var at = geometry.Reserve(corners);
                var c = all.Slice(i * corners, corners);
                var color = colors[i];
                if (quads)
                {
                    geometry.Vertex(c[0], Vector2.Zero, color, normal);
                    geometry.Vertex(c[1], Vector2.UnitX, color, normal);
                    geometry.Vertex(c[2], Vector2.One, color, normal);
                    geometry.Vertex(c[3], Vector2.UnitY, color, normal);
                    geometry.Triangle(at, at + 1, at + 3);
                    geometry.Triangle(at + 3, at + 1, at + 2);
                }
                else
                {
                    geometry.Vertex(c[0], Vector2.Zero, color, normal);
                    geometry.Vertex(c[1], new Vector2(2, 0), color, normal);
                    geometry.Vertex(c[2], new Vector2(0, 2), color, normal);
                    geometry.Triangle(at, at + 1, at + 2);
                }
            }
        }

        geometry.CountParticles(workspace.Total);
    }

    // The emitter's turns: t·DR about Z, then Y, then X (1002F310, 1002F280, 1002F1F0).
    private void Turn(ref Matrix4x4 matrix, float time)
    {
        var r = Parameters.Rotate;
        RotateZ(ref matrix, (float)(time * (double)r.Z));
        RotateY(ref matrix, (float)(r.Y * (double)time));
        RotateX(ref matrix, (float)(time * (double)r.X));
    }

    private static void RotateZ(ref Matrix4x4 m, float turns)
    {
        var (s, c) = SinCos(turns);
        (m.M11, m.M12) = ((float)((c * m.M11) + (s * m.M12)), (float)((c * m.M12) - (s * m.M11)));
        (m.M21, m.M22) = ((float)((s * m.M22) + (c * m.M21)), (float)((c * m.M22) - (s * m.M21)));
        (m.M31, m.M32) = ((float)((c * m.M31) + (s * m.M32)), (float)((c * m.M32) - (s * m.M31)));
    }

    private static void RotateY(ref Matrix4x4 m, float turns)
    {
        var (s, c) = SinCos(turns);
        s = -s;
        (m.M11, m.M13) = ((float)((c * m.M11) + (s * m.M13)), (float)((c * m.M13) - (s * m.M11)));
        (m.M21, m.M23) = ((float)((s * m.M23) + (c * m.M21)), (float)((c * m.M23) - (s * m.M21)));
        (m.M31, m.M33) = ((float)((c * m.M31) + (s * m.M33)), (float)((c * m.M33) - (s * m.M31)));
    }

    private static void RotateX(ref Matrix4x4 m, float turns)
    {
        var (s, c) = SinCos(turns);
        (m.M12, m.M13) = ((float)((c * m.M12) + (s * m.M13)), (float)((c * m.M13) - (s * m.M12)));
        (m.M22, m.M23) = ((float)((c * m.M22) + (s * m.M23)), (float)((c * m.M23) - (s * m.M22)));
        (m.M32, m.M33) = ((float)((c * m.M32) + (s * m.M33)), (float)((c * m.M33) - (s * m.M32)));
    }

    // x87 fsin and fcos of turns · 6.2831855 (float), the sine stored as a float.
    private static (double Sin, double Cos) SinCos(float turns)
    {
        var angle = turns * (double)6.2831855f;
        return ((float)Math.Sin(angle), Math.Cos(angle));
    }

    /// <summary>
    /// The cell of a time as 1011E060 rounds it: fistp of x − 0.5 (x + 0.5 below 0), to the nearest even —
    /// on an exact odd integer one less than the integer.
    /// </summary>
    internal static int CellOf(float x) => X87.Cell(x);

    // fistp under the default control word: to the nearest, ties to even; out of range the integer indefinite.
    internal static int Fistp(double value) => X87.Fistp(value);

    // (|x| − |x − 1| + 1) / 2.
    private static float Clamp01(double x) => (float)((Math.Abs(x) - Math.Abs(x - 1) + 1) * 0.5);
}
