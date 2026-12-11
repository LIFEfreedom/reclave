using Reclave.Engine;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Numerics = System.Numerics;

namespace Reclave.Rendering;

/// <summary>
/// The frame's camera as procedural models see it: the eye, the world's directions of the camera's
/// axes, the far plane the draw priorities are measured by, and the depth fog. The original's camera
/// space has X to the right, Y down and Z forward (analysis/engine/client.md); <see cref="ToCamera"/>
/// and <see cref="FromCamera"/> convert to and from it.
/// </summary>
public readonly record struct GeometryView(Numerics.Vector3 Eye, Numerics.Vector3 Right, Numerics.Vector3 Up, Numerics.Vector3 Forward, float Far, DepthFog Fog)
{
    /// <summary>
    /// The viewport's scale CRC_Viewport::Update keeps at +20 (MSystem.dll 1002F6D0): the width in
    /// pixels / tan(horizontal fov / 2), i.e. width · the projection's x scale. Particles thin out
    /// those that grow large on the screen by it; 0 turns that off.
    /// </summary>
    public float ViewportScale { get; init; }

    /// <summary>The view of an XNA view matrix (world to view, looking down −Z) and far plane.</summary>
    public static GeometryView Of(in Matrix view, float far, in DepthFog fog)
    {
        var world = Matrix.Invert(view);
        return new GeometryView(N(world.Translation), N(world.Right), N(world.Up), N(world.Forward), far, fog);
    }

    /// <summary>A world point in the original's camera space.</summary>
    public Numerics.Vector3 ToCamera(Numerics.Vector3 point)
    {
        var d = point - Eye;
        return new Numerics.Vector3(Numerics.Vector3.Dot(d, Right), -Numerics.Vector3.Dot(d, Up), Numerics.Vector3.Dot(d, Forward));
    }

    /// <summary>A point of the original's camera space in the world.</summary>
    public Numerics.Vector3 FromCamera(Numerics.Vector3 point) => Eye + (point.X * Right) - (point.Y * Up) + (point.Z * Forward);

    /// <summary>A direction of the original's camera space in the world.</summary>
    public Numerics.Vector3 DirectionFromCamera(Numerics.Vector3 direction) => (direction.X * Right) - (direction.Y * Up) + (direction.Z * Forward);

    /// <summary>How far a point lies in front of the camera's plane.</summary>
    public float Depth(Numerics.Vector3 point) => Numerics.Vector3.Dot(point - Eye, Forward);

    private static Numerics.Vector3 N(Vector3 v) => new(v.X, v.Y, v.Z);
}

/// <summary>
/// Where a batch of procedural geometry sorts among the frame's draws (MXR.dll 100C8AD0 and the VB
/// queue's qsort, analysis/work/stage57 research-particles §3): batches draw by ascending priority.
/// The opaque base priority is 0; the transparent one is 16 − depth / far of <see cref="Point"/>, so
/// farther transparent batches draw first. <see cref="Offset"/> adds what the model adds — a
/// particle surface's SU#n · 0.01 and DRAWORDER · 0.001. Portal leaf priorities are not ported (the
/// remake's portals only choose what is drawn): they are 0.
/// </summary>
public readonly record struct DrawPriority(bool Transparent, float Offset, Numerics.Vector3 Point)
{
    /// <summary>The transparent base at a point, as CXR_Model_Custom gives every batch of its own (GameClasses.dll 1003BAE0).</summary>
    public static DrawPriority TransparentAt(Numerics.Vector3 point) => new(true, 0, point);

    /// <summary>The sort key in <paramref name="view"/>.</summary>
    public float Key(in GeometryView view) => Transparent ? TransparentBase(view, Point) + Offset : Offset;

    /// <summary>16 − depth / far: the transparent base priority of a point (MXR.dll 100C8AD0, leaf priority 0).</summary>
    public static float TransparentBase(in GeometryView view, Numerics.Vector3 point) =>
        16 - (view.Depth(point) / (view.Far > 0 ? view.Far : 1));
}

/// <summary>
/// A batch of the frame's procedural geometry: vertices and indices of the builder's arrays, the
/// indices numbered from the batch's first vertex. A null material draws nothing (a test, or a
/// surface the installation lacks).
/// </summary>
public readonly record struct GeometryBatch(
    SurfaceMaterial? Material,
    DrawPriority Priority,
    PrimitiveType Primitive,
    float Time,
    Vector4 Tint,
    int FirstVertex,
    int VertexCount,
    int FirstIndex,
    int IndexCount,
    float DepthBias = 0)
{
    public int Primitives => Primitive == PrimitiveType.LineList ? IndexCount / 2 : IndexCount / 3;
}

/// <summary>A point of a camera-facing ribbon (GameClasses.dll 10171B80, 28 bytes): model-space position, ARGB colour, half width, texture v.</summary>
public readonly record struct RibbonPoint(Numerics.Vector3 Position, uint Color, float HalfWidth, float V);

/// <summary>GC:101717B0: начало луча, смещение конца, полуширина и цвета концов.</summary>
public readonly record struct RayPoint(Numerics.Vector3 Position, Numerics.Vector3 Delta, float HalfWidth, uint Color0, uint Color1);

/// <summary>
/// A point of the strips of GameClasses.dll 10172110 (28 bytes): model-space position, ARGB colour, full
/// width, texture v, flags; <see cref="Break"/> starts a new strip at this point.
/// </summary>
public readonly record struct StripPoint(Numerics.Vector3 Position, uint Color, float Width, float V, int Flags)
{
    /// <summary>Flag 2: the strip ends before this point and a new one starts with it.</summary>
    public const int Break = 2;
}

/// <summary>The flags of <see cref="DynamicGeometry.Strips"/> (the last argument of 10172110).</summary>
[Flags]
public enum StripFlags
{
    None = 0,

    /// <summary>1, ALIGNFADE: alpha times (1 - |cos(view, direction)|^8), the sides unsmoothed.</summary>
    AlignFade = 1,

    /// <summary>4: v is the number of the point instead of its own v.</summary>
    PointV = 4,
}

/// <summary>A sprite of GameClasses.dll 10170550 (24 bytes): model-space position, rotation in turns, size, ARGB colour.</summary>
public readonly record struct SpritePoint(Numerics.Vector3 Position, float Rotation, float Size, uint Color);

/// <summary>A point of GameClasses.dll 1016F160 (16 bytes): model-space position, ARGB colour.</summary>
public readonly record struct PointSprite(Numerics.Vector3 Position, uint Color);

/// <summary>Shapes of the sprites of <see cref="DynamicGeometry"/>, the flags of 10170550.</summary>
[Flags]
public enum SpriteFlags
{
    /// <summary>Quads, side = size.</summary>
    None = 0,

    /// <summary>Flags &amp; 3 = 1: one triangle per sprite, (0,0) (2,0) (0,2) in texture space, holding the quad of side size.</summary>
    Triangles = 1,

    /// <summary>Flags &amp; 8: turn each sprite by its rotation.</summary>
    Rotate = 8,
}

/// <summary>
/// The frame's procedural geometry, built on the CPU without a device (the stage 5.7 client effects plan, step 4):
/// models open a batch with its material and priority, add vertices and indices, and close it. The
/// arrays are kept from frame to frame, so a frame allocates nothing once they have grown. Indices are
/// 16-bit and numbered from their batch's first vertex; a batch that would pass 65 536 vertices goes on
/// in a new one (<see cref="Reserve"/>). Shapes of the original's shared output functions — ribbons,
/// sprites — are here, in world space with the <see cref="View"/>'s camera.
/// </summary>
public sealed class DynamicGeometry
{
    /// <summary>Vertices one batch can index.</summary>
    public const int BatchVertices = ushort.MaxValue + 1;

    // 10171B80 and 10170550 give up above these.
    private const int MaxRibbonPoints = 255;
    private const int MaxSprites = 512;

    // 65536 / 2π: a turn's angle to the sine table's 16-bit index (10170550).
    private const double AngleToIndex = 10430.37835047045;

    private readonly List<GeometryBatch> _batches = [];
    private LayerVertex[] _vertices = new LayerVertex[4096];
    private ushort[] _indices = new ushort[8192];
    private int _vertexCount;
    private int _indexCount;

    // The open batch.
    private bool _open;
    private SurfaceMaterial? _material;
    private DrawPriority _priority;
    private PrimitiveType _primitive;
    private float _time;
    private float _depthBias;
    private Vector4 _tint;
    private int _batchVertex;
    private int _batchIndex;

    /// <summary>The camera of the frame.</summary>
    public GeometryView View { get; set; }

    /// <summary>Multiplies the colour of the batches opened from now on (a carrier's alpha).</summary>
    public Vector4 Tint { get; set; } = Vector4.One;

    public int VertexCount => _vertexCount;

    public int IndexCount => _indexCount;

    public ReadOnlySpan<LayerVertex> Vertices => _vertices.AsSpan(0, _vertexCount);

    public ReadOnlySpan<ushort> Indices => _indices.AsSpan(0, _indexCount);

    // The arrays themselves, for the device upload (DynamicBuffers): valid up to the counts.
    internal LayerVertex[] VertexArray => _vertices;

    internal ushort[] IndexArray => _indices;

    public IReadOnlyList<GeometryBatch> Batches => _batches;

    /// <summary>Particles the frame's models drew (the host's frame meter).</summary>
    public int Particles { get; private set; }

    /// <summary>Освобождает массивы и материал предыдущей карты.</summary>
    public void ReleaseWorld()
    {
        Clear(); _material = null;
        _vertices = new LayerVertex[4096]; _indices = new ushort[8192];
    }

    /// <summary>Starts a new frame.</summary>
    public void Clear()
    {
        _batches.Clear();
        _vertexCount = 0;
        _indexCount = 0;
        _open = false;
        Particles = 0;
        Tint = Vector4.One;
    }

    public void CountParticles(int count) => Particles += count;

    /// <summary>Opens a batch: what follows is drawn with <paramref name="material"/> at <paramref name="time"/> seconds of its surface.</summary>
    public void Begin(SurfaceMaterial? material, in DrawPriority priority, float time, PrimitiveType primitive = PrimitiveType.TriangleList, float depthBias = 0)
    {
        if (_open)
        {
            End();
        }

        _open = true;
        _material = material;
        _priority = priority;
        _primitive = primitive;
        _time = time;
        _depthBias = depthBias;
        _tint = Tint;
        _batchVertex = _vertexCount;
        _batchIndex = _indexCount;
    }

    /// <summary>Closes the open batch; an empty one is dropped.</summary>
    public void End()
    {
        if (!_open)
        {
            return;
        }

        _open = false;
        var indices = _indexCount - _batchIndex;
        if (indices == 0)
        {
            _vertexCount = _batchVertex;
            return;
        }

        if (_material?.NeedsTangents == true && _primitive == PrimitiveType.TriangleList)
            SurfaceTangents.Fill(_vertices.AsSpan(_batchVertex, _vertexCount - _batchVertex), _indices.AsSpan(_batchIndex, indices));
        _batches.Add(new GeometryBatch(_material, _priority, _primitive, _time, _tint, _batchVertex, _vertexCount - _batchVertex, _batchIndex, indices, _depthBias));
    }

    /// <summary>
    /// Closes the open batch and opens a continuation carrying its whole render state, so a split
    /// changes nothing but the batch bounds.
    /// </summary>
    private void ContinueBatch()
    {
        var (material, priority, primitive, time, depthBias, tint) = (_material, _priority, _primitive, _time, _depthBias, _tint);
        End();
        Begin(material, priority, time, primitive, depthBias);
        _tint = tint;
    }

    /// <summary>
    /// Makes room for <paramref name="vertices"/> more vertices in the open batch — closing it and
    /// opening a like one when its indices would pass 16 bits — and gives the batch number of the next
    /// vertex. Call it before the vertices of each primitive.
    /// </summary>
    public int Reserve(int vertices)
    {
        if (!_open)
        {
            throw new InvalidOperationException("No open batch.");
        }

        if (vertices > BatchVertices)
        {
            throw new ArgumentOutOfRangeException(nameof(vertices));
        }

        if (_vertexCount - _batchVertex + vertices > BatchVertices)
        {
            ContinueBatch();
        }

        Grow(ref _vertices, _vertexCount + vertices);
        return _vertexCount - _batchVertex;
    }

    /// <summary>Adds a vertex of the open batch and gives its batch number (after <see cref="Reserve"/>).</summary>
    public int Vertex(Numerics.Vector3 position, Numerics.Vector2 uv, uint argb, Numerics.Vector3 normal = default, uint? specular = null,
        Numerics.Vector3 tangent = default, Numerics.Vector3 binormal = default)
    {
        Grow(ref _vertices, _vertexCount + 1);
        _vertices[_vertexCount] = new LayerVertex(X(position), X(normal), new Vector2(uv.X, uv.Y), Vector2.Zero, Argb(argb), specular.HasValue ? Argb(specular.Value) : null, X(tangent), X(binormal));
        return _vertexCount++ - _batchVertex;
    }

    public void Triangle(int a, int b, int c)
    {
        Grow(ref _indices, _indexCount + 3);
        _indices[_indexCount++] = (ushort)a;
        _indices[_indexCount++] = (ushort)b;
        _indices[_indexCount++] = (ushort)c;
    }

    public void Line(int a, int b)
    {
        Grow(ref _indices, _indexCount + 2);
        _indices[_indexCount++] = (ushort)a;
        _indices[_indexCount++] = (ushort)b;
    }

    /// <summary>GC:101729C0, режим 2: по пять вершин поперёк каждой пары кромок ленты оружия.</summary>
    public bool DoubleTrail(ReadOnlySpan<DoubleTrailPoint> points)
    {
        if (points.Length is <= 2 or > 255) return false;
        var first = Reserve(points.Length * 5);
        for (var i = 0; i < points.Length; i++)
        {
            var p = points[i];
            for (var j = 0; j <= 4; j++)
            {
                var w = j * 0.25f;
                var position = ((p.B - p.A) * w) + p.A;
                Vertex(position, new Numerics.Vector2(1 - w, p.V), j == 4 ? p.ColorB : p.ColorA);
            }

            if (i == 0) continue;
            var current = first + (i * 5);
            for (var j = 0; j < 4; j++)
            {
                Triangle(current + j - 5, current + j - 4, current + j);
                Triangle(current + j - 4, current + j, current + j + 1);
            }
        }

        return true;
    }

    /// <summary>A quad of four corners in order, UVs (0,0) (1,0) (1,1) (0,1), as the triangles 0 1 3, 3 1 2 of 10170550.</summary>
    public void Quad(Numerics.Vector3 a, Numerics.Vector3 b, Numerics.Vector3 c, Numerics.Vector3 d, uint argb)
    {
        var first = Reserve(4);
        var normal = -View.Forward;
        Vertex(a, Numerics.Vector2.Zero, argb, normal);
        Vertex(b, Numerics.Vector2.UnitX, argb, normal);
        Vertex(c, Numerics.Vector2.One, argb, normal);
        Vertex(d, Numerics.Vector2.UnitY, argb, normal);
        Triangle(first, first + 1, first + 3);
        Triangle(first + 3, first + 1, first + 2);
    }

    /// <summary>Луч разворачивается к камере, ширина задана от оси до кромки (101717B0).</summary>
    public bool Rays(ReadOnlySpan<RayPoint> points, in Numerics.Matrix4x4 matrix)
    {
        if (points.Length is <= 0 or > 256) return false;
        var drawn = false;
        foreach (var point in points)
        {
            var start = Numerics.Vector3.Transform(point.Position, matrix);
            var delta = Numerics.Vector3.TransformNormal(point.Delta, matrix);
            var side = Numerics.Vector3.Cross(delta, start - View.Eye);
            var length = side.Length();
            if (length <= 0 || !float.IsFinite(length)) continue;
            side *= point.HalfWidth / length;
            var end = start + delta;
            var first = Reserve(4);
            Vertex(start + side, Numerics.Vector2.One, point.Color0);
            Vertex(end + side, Numerics.Vector2.UnitX, point.Color1);
            Vertex(end - side, Numerics.Vector2.Zero, point.Color1);
            Vertex(start - side, Numerics.Vector2.UnitY, point.Color0);
            Triangle(first, first + 1, first + 2);
            Triangle(first, first + 2, first + 3);
            drawn = true;
        }
        return drawn;
    }

    /// <summary>A line of two coloured points (a batch opened with <see cref="PrimitiveType.LineList"/>).</summary>
    public void LineSegment(Numerics.Vector3 a, uint argbA, Numerics.Vector3 b, uint argbB)
    {
        var first = Reserve(2);
        Vertex(a, Numerics.Vector2.Zero, argbA);
        Vertex(b, Numerics.Vector2.UnitX, argbB);
        Line(first, first + 1);
    }

    /// <summary>
    /// A ribbon facing the camera through model-space points (GameClasses.dll 10171B80, Fire's tongues
    /// and the trails). Each point gives two vertices P ± w · normalize(dir × (P − eye)), UV (1, k + v)
    /// and (0, k + v), where dir runs from the point before to the point after (one-sided at the ends
    /// and where the point's alpha is 0). The segment k−1 → k is drawn when either point's alpha is not
    /// 0 and |dir|² &gt; 0.1, so ribbons ending in alpha 0 do not join. With
    /// <paramref name="fadeAlongView"/> (flag 1) alpha is scaled by (255 − |cos(view, dir)| · 255) / 256.
    /// More than 255 points, or none, draw nothing. Gives whether anything was drawn.
    /// </summary>
    public bool Ribbon(ReadOnlySpan<RibbonPoint> points, in Numerics.Matrix4x4 matrix, bool fadeAlongView)
    {
        var n = points.Length;
        if (n is <= 0 or > MaxRibbonPoints)
        {
            return false;
        }

        var start = Reserve(2 * n);
        var firstIndex = _indexCount;
        var origin = matrix.Translation;
        var previousAlpha = 0u;
        for (var k = 0; k < n; k++)
        {
            var point = points[k];
            var alpha = point.Color & 0xFF000000;
            Numerics.Vector3 direction;
            if ((previousAlpha != 0 || alpha != 0) && k > 0)
            {
                direction = alpha == 0 || k == n - 1 ? point.Position - points[k - 1].Position : points[k + 1].Position - points[k - 1].Position;
                if (direction.LengthSquared() > 0.1f)
                {
                    var v = start + (2 * k);
                    Triangle(v - 2, v - 1, v);
                    Triangle(v - 1, v, v + 1);
                }
            }
            else
            {
                // The original reads past the last point here; its vertices are never indexed.
                direction = k + 1 < n ? points[k + 1].Position - point.Position : Numerics.Vector3.Zero;
            }

            direction = Numerics.Vector3.TransformNormal(direction, matrix);
            var local = Numerics.Vector3.TransformNormal(point.Position, matrix);
            var toEye = local + origin - View.Eye;
            var side = Numerics.Vector3.Cross(direction, toEye);
            var length = side.Length();
            side = length > 0 ? side * (point.HalfWidth / length) : Numerics.Vector3.Zero;
            var color = point.Color;
            if (fadeAlongView)
            {
                var cos = Numerics.Vector3.Dot(Normalize(toEye), Normalize(direction));
                var fade = (ulong)(255.0 - (Math.Abs(cos) * 255.0));
                color = (((uint)(fade * (point.Color >> 24)) >> 8) << 24) | (point.Color & 0xFFFFFF);
            }

            var world = local + origin;
            var normal = -View.Forward;
            Vertex(world + side, new Numerics.Vector2(1, k + point.V), color, normal);
            Vertex(world - side, new Numerics.Vector2(0, k + point.V), color, normal);
            previousAlpha = alpha;
        }

        if (_indexCount == firstIndex)
        {
            _vertexCount -= 2 * n;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Sprites in the plane of the screen (GameClasses.dll 10170550 without its axes argument), each
    /// at its model-space point taken to the world by <paramref name="matrix"/>: a quad of side
    /// <c>size</c>, or with <see cref="SpriteFlags.Triangles"/> one triangle holding it. With
    /// <see cref="SpriteFlags.Rotate"/> a sprite turns by its rotation in turns — quads by
    /// (rotation − 1/8), so the corners lie on the diagonals at half the diagonal — with sine and cosine
    /// from the MFloat sine table, read in 16-bit steps of a turn. The colour is the sprite's on every
    /// corner. More than 512 sprites, or none, draw nothing.
    /// </summary>
    public bool Sprites(ReadOnlySpan<SpritePoint> sprites, in Numerics.Matrix4x4 matrix, SpriteFlags flags) =>
        Sprites(sprites, matrix, flags, null);

    /// <summary>
    /// Sprites in a plane of their own (10170550 with its axes argument): the plane of the model axes
    /// Y and Z of <paramref name="axes"/>, taken to the world by <paramref name="matrix"/>; rotation
    /// always applies, by (rotation − 1/8).
    /// </summary>
    public bool Sprites(ReadOnlySpan<SpritePoint> sprites, in Numerics.Matrix4x4 matrix, SpriteFlags flags, in Numerics.Matrix4x4 axes) =>
        Sprites(sprites, matrix, flags, (Numerics.Matrix4x4?)axes);

    private bool Sprites(ReadOnlySpan<SpritePoint> sprites, in Numerics.Matrix4x4 matrix, SpriteFlags flags, Numerics.Matrix4x4? axes)
    {
        if (sprites.Length is <= 0 or > MaxSprites)
        {
            return false;
        }

        var triangles = (flags & SpriteFlags.Triangles) != 0;
        var corners = triangles ? 3 : 4;
        Numerics.Vector3 axisX, axisY;
        if (axes is { } plane)
        {
            // The plane's axes in the original's camera space (10170550 turns them by its model-to-camera matrix).
            axisX = View.ToCamera(Numerics.Vector3.TransformNormal(new Numerics.Vector3(plane.M21, plane.M22, plane.M23), matrix) + View.Eye);
            axisY = View.ToCamera(Numerics.Vector3.TransformNormal(new Numerics.Vector3(plane.M31, plane.M32, plane.M33), matrix) + View.Eye);
        }
        else
        {
            axisX = Numerics.Vector3.UnitX;
            axisY = Numerics.Vector3.UnitY;
        }

        Span<Numerics.Vector3> offsets = stackalloc Numerics.Vector3[4];
        var normal = -View.Forward;
        foreach (var sprite in sprites)
        {
            var center = View.ToCamera(Numerics.Vector3.Transform(sprite.Position, matrix));
            if (axes is not null)
            {
                var (sin, cos) = SineTable((sprite.Rotation - 0.125) * 2 * Math.PI);
                var u = (sin * axisX) + (cos * axisY);
                var v = (cos * axisX) - (sin * axisY);
                PlaneCorners(offsets, triangles, u, v);
            }
            else if (triangles)
            {
                float h, s;
                if ((flags & SpriteFlags.Rotate) != 0)
                {
                    var (sin, cos) = SineTable(sprite.Rotation * 2 * Math.PI);
                    h = cos * sprite.Size * 0.5f;
                    s = sin * sprite.Size * -0.5f;
                }
                else
                {
                    h = sprite.Size * 0.5f;
                    s = 0;
                }

                offsets[0] = new Numerics.Vector3(-(s + h), -(-s + h), 0);
                offsets[1] = new Numerics.Vector3((3 * h) - s, (3 * -s) - h, 0);
                offsets[2] = new Numerics.Vector3((3 * s) - h, (3 * h) + s, 0);
            }
            else
            {
                float a, b;
                if ((flags & SpriteFlags.Rotate) != 0)
                {
                    var (sin, cos) = SineTable((sprite.Rotation - 0.125) * 2 * Math.PI);
                    a = cos * sprite.Size * 0.5f * 1.4142135623731f;
                    b = sin * sprite.Size * -0.5f * 1.4142135623731f;
                }
                else
                {
                    a = sprite.Size * 0.5f;
                    b = -a;
                }

                offsets[0] = new Numerics.Vector3(b, -a, 0);
                offsets[1] = new Numerics.Vector3(a, b, 0);
                offsets[2] = new Numerics.Vector3(-b, a, 0);
                offsets[3] = new Numerics.Vector3(-a, -b, 0);
            }

            var first = Reserve(corners);
            if (triangles)
            {
                Vertex(View.FromCamera(center + offsets[0]), Numerics.Vector2.Zero, sprite.Color, normal);
                Vertex(View.FromCamera(center + offsets[1]), new Numerics.Vector2(2, 0), sprite.Color, normal);
                Vertex(View.FromCamera(center + offsets[2]), new Numerics.Vector2(0, 2), sprite.Color, normal);
                Triangle(first, first + 1, first + 2);
            }
            else
            {
                Vertex(View.FromCamera(center + offsets[0]), Numerics.Vector2.Zero, sprite.Color, normal);
                Vertex(View.FromCamera(center + offsets[1]), Numerics.Vector2.UnitX, sprite.Color, normal);
                Vertex(View.FromCamera(center + offsets[2]), Numerics.Vector2.One, sprite.Color, normal);
                Vertex(View.FromCamera(center + offsets[3]), Numerics.Vector2.UnitY, sprite.Color, normal);
                Triangle(first, first + 1, first + 3);
                Triangle(first + 3, first + 1, first + 2);
            }
        }

        return true;
    }

    /// <summary>
    /// Strips facing the camera through model-space points (GameClasses.dll 10172110: Electric and the
    /// trails of step 7). A strip runs until a point with <see cref="StripPoint.Break"/> or the last
    /// one. The side of a segment is normalize(d x m) in the original's camera space, d the segment and
    /// m its middle seen from the eye,
    /// smoothed as 0.99 of the previous side and 0.01 of the new one (not normalised again) unless
    /// <see cref="StripFlags.AlignFade"/>, which instead fades alpha by the smaller of the segment's and
    /// the previous segment's 1 - |cos|^8. The side of a point is the mean of its two segments' (the
    /// first and the last take the one they have). Each point gives P -/+ side * width / |side| / 2
    /// with UV (0, v) and (1, v); a point at the same place as the next is given again with the next
    /// segment's side. More than 255 points, or none, draw nothing.
    /// </summary>
    public bool Strips(ReadOnlySpan<StripPoint> points, in Numerics.Matrix4x4 matrix, StripFlags flags)
    {
        var n = points.Length;
        if (n is <= 0 or > MaxRibbonPoints)
        {
            return false;
        }

        Span<Numerics.Vector3> p = stackalloc Numerics.Vector3[n];
        for (var k = 0; k < n; k++)
        {
            p[k] = Numerics.Vector3.Transform(points[k].Position, matrix);
        }

        // Room for every point at once, so that a strip never runs into a new batch.
        Reserve(2 * n);
        var eye = View.Eye;
        var align = (flags & StripFlags.AlignFade) != 0;
        var drawn = false;
        var newStrip = true;
        var end = false;
        var duplicate = false;
        var side = Numerics.Vector3.Zero;
        var previous = Numerics.Vector3.Zero;
        var alpha = 1f;
        var previousAlpha = 1f;
        var stripFirst = 0;
        var i = 0;
        while (true)
        {
            if (newStrip)
            {
                end = false;
                side = Numerics.Vector3.Zero;
                duplicate = false;
            }

            var emit = i;
            if (!duplicate)
            {
                previous = side;
                while (true)
                {
                    var d = Numerics.Vector3.Zero;
                    if (i + 1 == n || (points[i + 1].Flags & StripPoint.Break) != 0)
                    {
                        end = true;
                        side = Numerics.Vector3.Zero;
                    }
                    else if (p[i] != p[i + 1])
                    {
                        d = p[i + 1] - p[i];
                        var m = ((p[i + 1] + p[i]) * 0.5f) - eye;
                        // d x m in the original's camera space (Y down) is m x d in the world's axes.
                        side = Normalize87(Numerics.Vector3.Cross(m, d));
                        previousAlpha = alpha;
                        d = Normalize87(d);
                        if (align)
                        {
                            // 1 - c^8 by the original's chain of complements.
                            var c = Math.Abs(Numerics.Vector3.Dot(Normalize87(m), d));
                            var a = 1.0 - (1.0 - c);
                            var c2 = 1.0 - (1.0 - (a * a));
                            var c4 = 1.0 - (1.0 - (c2 * c2));
                            alpha = (float)(1.0 - (c4 * c4));
                        }
                        else
                        {
                            alpha = 0.99000001f;
                            side = new Numerics.Vector3(
                                (float)(((previous.X - side.X) * 0.99000001f) + side.X),
                                (float)(((previous.Y - side.Y) * 0.99000001f) + side.Y),
                                (float)(((previous.Z - side.Z) * 0.99000001f) + side.Z));
                        }
                    }
                    else
                    {
                        duplicate = true;
                        side = Numerics.Vector3.Zero;
                    }

                    i++;
                    if (d != Numerics.Vector3.Zero || end)
                    {
                        break;
                    }
                }
            }
            else
            {
                duplicate = false;
                emit = i - 1;
            }

            Numerics.Vector3 s;
            if (newStrip)
            {
                s = end ? Numerics.Vector3.Zero : side;
                newStrip = end;
                stripFirst = _vertexCount;
            }
            else if (end)
            {
                s = previous;
                newStrip = true;
            }
            else
            {
                s = (previous + side) * 0.5f;
            }

            if (s != Numerics.Vector3.Zero)
            {
                var point = points[emit];
                var half = point.Width / Math.Sqrt((s.X * (double)s.X) + (s.Z * (double)s.Z) + (s.Y * (double)s.Y)) * 0.5;
                var offset = new Numerics.Vector3((float)(s.X * half), (float)(s.Y * half), (float)(s.Z * half));
                var color = point.Color;
                if (align)
                {
                    var a = Math.Min(alpha, previousAlpha);
                    color = (point.Color & 0xFFFFFF) + ((uint)X87.Truncate((point.Color >> 24) * (double)a) << 24);
                }

                var v = (flags & StripFlags.PointV) != 0 ? emit : point.V;
                var at = Reserve(2);
                Vertex(p[emit] - offset, new Numerics.Vector2(0, v), color, -View.Forward);
                Vertex(p[emit] + offset, new Numerics.Vector2(1, v), color, -View.Forward);

                // The strip's triangles in the order a D3D strip gives them.
                if (_vertexCount - stripFirst >= 4)
                {
                    Triangle(at - 2, at - 1, at);
                    Triangle(at, at - 1, at + 1);
                    drawn = true;
                }
            }

            if (i >= n)
            {
                return drawn;
            }
        }
    }

    /// <summary>
    /// Sprites of one size at model-space points (GameClasses.dll 1016F160 without its axes argument,
    /// the ParticleSystem presets' output): each point taken to the original's camera space, then a
    /// quad of side <paramref name="size"/>/2 around it — or with <paramref name="triangles"/> one
    /// triangle of legs <paramref name="size"/> from the same corner — in the plane of the screen, its
    /// corner at (x − size/4, y − size/4); the point's colour on every corner. More than 512 points, or
    /// none, draw nothing.
    /// </summary>
    public bool PointSprites(ReadOnlySpan<PointSprite> points, in Numerics.Matrix4x4 matrix, float size, bool triangles)
    {
        if (points.Length is <= 0 or > MaxSprites)
        {
            return false;
        }

        var half = size * 0.5f;
        var quarter = half * 0.5f;
        var normal = -View.Forward;
        foreach (var point in points)
        {
            var at = View.ToCamera(Numerics.Vector3.Transform(point.Position, matrix));
            var corner = new Numerics.Vector3(at.X - quarter, at.Y - quarter, at.Z);
            if (triangles)
            {
                var full = half + half;
                var first = Reserve(3);
                Vertex(View.FromCamera(corner), Numerics.Vector2.Zero, point.Color, normal);
                Vertex(View.FromCamera(corner + new Numerics.Vector3(full, 0, 0)), new Numerics.Vector2(2, 0), point.Color, normal);
                Vertex(View.FromCamera(corner + new Numerics.Vector3(0, full, 0)), new Numerics.Vector2(0, 2), point.Color, normal);
                Triangle(first, first + 1, first + 2);
            }
            else
            {
                var first = Reserve(4);
                Vertex(View.FromCamera(corner), Numerics.Vector2.Zero, point.Color, normal);
                Vertex(View.FromCamera(corner + new Numerics.Vector3(half, 0, 0)), Numerics.Vector2.UnitX, point.Color, normal);
                Vertex(View.FromCamera(corner + new Numerics.Vector3(half, half, 0)), Numerics.Vector2.One, point.Color, normal);
                Vertex(View.FromCamera(corner + new Numerics.Vector3(0, half, 0)), Numerics.Vector2.UnitY, point.Color, normal);
                Triangle(first, first + 1, first + 3);
                Triangle(first + 3, first + 1, first + 2);
            }
        }

        return true;
    }

    /// <summary>
    /// Sine and cosine of an angle in radians as 10170550 reads them: the angle in 16-bit steps of a
    /// turn (truncated), the high byte picks an entry of the MFloat sine table, the low byte blends to
    /// the next; the cosine is the entry a quarter turn on.
    /// </summary>
    public static (float Sin, float Cos) SineTable(double angle)
    {
        var index = (int)(angle * AngleToIndex);
        var high = (ushort)index >> 8;
        var low = (byte)index * 0.00390625f;
        var table = MFloatRandom.Sine;
        var sin = ((table[(byte)(high + 1)] - table[high]) * low) + table[high];
        var cosBase = table[(byte)(high + 64)];
        var cos = ((table[(byte)(high + 65)] - cosBase) * low) + cosBase;
        return (sin, cos);
    }

    // 10170550 with axes, its steps from the centre: u = sin·Y + cos·Z, v = cos·Y − sin·Z of the
    // plane's axes; the axes' lengths are the size.
    private static void PlaneCorners(Span<Numerics.Vector3> corners, bool triangles, Numerics.Vector3 u, Numerics.Vector3 v)
    {
        if (triangles)
        {
            corners[0] = (u * 0.125f) - (v * 0.125f);
            corners[1] = corners[0] + (v * 0.5f);
            corners[2] = corners[1] - (u * 0.5f) - (v * 0.5f);
            return;
        }

        corners[0] = (u * 0.25f) - (v * 0.25f);
        corners[1] = corners[0] + (v * 0.5f);
        corners[2] = corners[1] - (u * 0.5f);
        corners[3] = corners[2] - (v * 0.5f);
    }

    // 100161C0: the length of z*z + y*y + x*x in the x87's double, each component times its inverse; zero stays zero.
    internal static Numerics.Vector3 Normalize87(Numerics.Vector3 v)
    {
        var length = Math.Sqrt((v.Z * (double)v.Z) + (v.Y * (double)v.Y) + (v.X * (double)v.X));
        if (length == 0)
        {
            return Numerics.Vector3.Zero;
        }

        var inverse = 1.0 / length;
        return new Numerics.Vector3((float)(v.X * inverse), (float)(v.Y * inverse), (float)(v.Z * inverse));
    }

    private static Numerics.Vector3 Normalize(Numerics.Vector3 v)
    {
        var length = v.Length();
        return length == 0 ? Numerics.Vector3.Zero : v / length;
    }

    private static void Grow<T>(ref T[] array, int count)
    {
        if (count > array.Length)
        {
            Array.Resize(ref array, Math.Max(count, array.Length * 2));
        }
    }

    private static Vector3 X(Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    // 0xAARRGGBB to the vertex colour.
    private static Color Argb(uint argb) => new((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
}
