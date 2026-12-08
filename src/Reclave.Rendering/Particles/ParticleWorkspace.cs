using System.Numerics;

namespace Reclave.Rendering;

/// <summary>
/// The shared buffer every Particles system computes its particles in, the original's SoA block at
/// dword_1021CE28 (0x1690 bytes, one per process; analysis/work/stage57/research-particles.md §2.3):
/// a batch of up to 64 particles goes through the stages of 10118740 together; a removed particle
/// trades places with the last one, which fixes the order of the vertices. Beside the batch it keeps
/// the frame's values the stages read (the original's globals 1021DE48…1021DED4) and the vertices of
/// the system being drawn, which go to the frame's geometry once the system is done. One per frame
/// (<see cref="ProceduralFrame.Particles"/>); systems are drawn one after another.
/// </summary>
public sealed class ParticleWorkspace
{
    /// <summary>Particles in a batch.</summary>
    public const int BatchSize = 64;

    // The SSE paths read and step four seeds at a time, past the batch's last particle.
    private const int Room = BatchSize + 4;

    /// <summary>+64: the particle's number among the births, its level-of-detail group in bits 0…3.</summary>
    public readonly int[] Id = new int[Room];

    /// <summary>+320: the index of its next random number in the MFloat table.</summary>
    public readonly int[] Seed = new int[Room];

    /// <summary>+576: its time of birth.</summary>
    public readonly float[] Birth = new float[Room];

    /// <summary>+832: its age.</summary>
    public readonly float[] Age = new float[Room];

    /// <summary>+1088: its life L, then τ = age / L.</summary>
    public readonly float[] Tau = new float[Room];

    /// <summary>+1344: how far it went along its direction.</summary>
    public readonly float[] Path = new float[Room];

    /// <summary>+1600: its place.</summary>
    public readonly Vector4[] Position = new Vector4[Room];

    /// <summary>+2624: its direction; at the end its colour as floats (<see cref="ColorF"/> here).</summary>
    public readonly Vector4[] Direction = new Vector4[Room];

    /// <summary>+2624 at the end: the colour, RGBA 0…255.</summary>
    public readonly Vector4[] ColorF = new Vector4[Room];

    /// <summary>+3648: its velocity; x holds the speed of VE until al makes it a vector.</summary>
    public readonly Vector4[] Velocity = new Vector4[Room];

    /// <summary>+4672: its rotation in radians.</summary>
    public readonly float[] Rotation = new float[Room];

    /// <summary>+4928: its size.</summary>
    public readonly float[] Size = new float[Room];

    /// <summary>+5184: its alpha (a float until the colour is packed).</summary>
    public readonly float[] Alpha = new float[Room];

    /// <summary>+5184 at the end: the packed ARGB colour.</summary>
    public readonly uint[] Color = new uint[Room];

    /// <summary>+5440: the speed of VE.</summary>
    public readonly float[] Speed = new float[Room];

    // The vertices of the system being drawn: corners and colours of every batch, in batch order.
    private Vector3[] _corners = new Vector3[1024];
    private uint[] _colors = new uint[256];
    private readonly List<(int FirstParticle, int Count)> _chain = [];
    private int _cornerCount;
    private int _particleCount;

    /// <summary>1021DEB0: particles in the batch.</summary>
    public int Count { get; set; }

    /// <summary>1021DEAC: particles the system drew this frame.</summary>
    public int Total { get; set; }

    /// <summary>1021DEA8: the system reached MP.</summary>
    public bool Overflow { get; set; }

    /// <summary>The emitter's matrix the stages read (the batch buffer's first 64 bytes).</summary>
    public Matrix4x4 Emitter;

    /// <summary>1021DE48: the model's time; 1021DE4C, 1021DE50: the duration and its inverse (0 for none).</summary>
    public float Time;

    public float Duration;

    public float DurationInverse;

    /// <summary>1021DE58: the system's fade.</summary>
    public float Fade;

    /// <summary>1021DE5C…1021DE6C: the level-of-detail factors of the five groups.</summary>
    public readonly float[] Lod = new float[5];

    /// <summary>1021DE70: groups 0…3 that faded out entirely.</summary>
    public int LodMask;

    /// <summary>1021DE74…1021DEA0: the camera's axes in the world (X right, Y down, Z forward) and place.</summary>
    public Vector3 CameraX;

    public Vector3 CameraY;

    public Vector3 CameraZ;

    public Vector3 Eye;

    /// <summary>1021DEA4: the viewport's scale, width / tan(fov / 2).</summary>
    public float ViewportScale;

    /// <summary>1021DED4: the history of the system being drawn, or null.</summary>
    public ParticleHistory? History;

    /// <summary>1021DEB8, 1021DEB4: the newest cell of births and the number of cells drawn.</summary>
    public int Cell;

    public int Cells;

    /// <summary>The shape's last point: tetraid and unknown shapes write none and keep the one before (101185A0).</summary>
    public Vector3 ShapePoint;

    /// <summary>Called on each batch as it reaches the vertex output (101179B0): for tests and the stands that compare it with the original's.</summary>
    public Action<ParticleWorkspace, BatchState>? Output { get; set; }

    /// <summary>The batches of the system drawn last, in the order they were made: first particle and count.</summary>
    public IReadOnlyList<(int FirstParticle, int Count)> Chain => _chain;

    /// <summary>The corners of the particles of the system drawn last, 3 or 4 each, in the order they were made.</summary>
    public ReadOnlySpan<Vector3> Corners => _corners.AsSpan(0, _cornerCount);

    /// <summary>The packed colours of those particles.</summary>
    public ReadOnlySpan<uint> CornerColors => _colors.AsSpan(0, _particleCount);

    /// <summary>Starts a system: no batches, no vertices.</summary>
    internal void BeginSystem()
    {
        _chain.Clear();
        _cornerCount = 0;
        _particleCount = 0;
        Count = 0;
        Total = 0;
        Overflow = false;
    }

    /// <summary>Adds a batch to the chain and gives room for its corners.</summary>
    internal Span<Vector3> AddBatch(int particles, int corners)
    {
        _chain.Add((_particleCount, particles));
        Grow(ref _corners, _cornerCount + (particles * corners));
        Grow(ref _colors, _particleCount + particles);
        for (var i = 0; i < particles; i++)
        {
            _colors[_particleCount + i] = Color[i];
        }

        var span = _corners.AsSpan(_cornerCount, particles * corners);
        _cornerCount += particles * corners;
        _particleCount += particles;
        return span;
    }

    /// <summary>A particle's place in the batch as the original's removals keep it: the last one takes it.</summary>
    internal void Remove(int index)
    {
        var last = Count - 1;
        if (Count > 1)
        {
            Id[index] = Id[last];
            Seed[index] = Seed[last];
            Birth[index] = Birth[last];
            Age[index] = Age[last];
            Tau[index] = Tau[last];
            Path[index] = Path[last];
            Position[index] = Position[last];
            Direction[index] = Direction[last];
            Velocity[index] = Velocity[last];
            Rotation[index] = Rotation[last];
            Size[index] = Size[last];
            Alpha[index] = Alpha[last];
        }

        Count--;
    }

    private static void Grow<T>(ref T[] array, int count)
    {
        if (count > array.Length)
        {
            Array.Resize(ref array, Math.Max(count, array.Length * 2));
        }
    }
}

/// <summary>What a batch's stages have written so far (the local v595 of 10118740).</summary>
[Flags]
public enum BatchState
{
    None = 0,

    /// <summary>The path along the direction.</summary>
    Path = 1,

    /// <summary>The place.</summary>
    Position = 2,

    /// <summary>The velocity as a vector.</summary>
    Velocity = 4,
}
