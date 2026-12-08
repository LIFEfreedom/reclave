using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>
/// Linear depth fog from <see cref="Near"/> to <see cref="Far"/> in <see cref="Color"/>, at most
/// <see cref="Maximum"/> (CXR_FogState, MXR.dll 1003D230): the density clamped to [0, 1]; the engine
/// has no fog when the near distance is 100 000 or more.
/// </summary>
public readonly record struct DepthFog(bool Enabled, float Near, float Far, float Maximum, Vector3 Color)
{
    public static DepthFog From(float near, float far, uint argb, float density)
    {
        var color = new Vector3(((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f);
        return new DepthFog(near < 100_000 && far > near, near, far, Math.Clamp(density, 0, 1), color);
    }
}

/// <summary>
/// A range of the frame's dynamic geometry on the device: indices from <see cref="StartIndex"/>,
/// relative to <see cref="BaseVertex"/>, make <see cref="Primitives"/> primitives.
/// </summary>
public readonly record struct DynamicDraw(VertexBuffer Vertices, IndexBuffer Indices, PrimitiveType Primitive, int BaseVertex, int StartIndex, int Primitives, float DepthBias = 0);

/// <summary>
/// Draws mesh batches with the layer shader pass by pass, the way the original drew a surface
/// (MXR.dll 100DCF30): render states of each pass, lightmap for lit layers, the depth fog.
/// </summary>
public sealed class LayerRenderer(GraphicsDevice device, LayerEffect effect, Texture2D white)
{
    private readonly Dictionary<float, RasterizerState> _biased = [];
    private DynamicVertexBuffer? _waveBuffer;
    private LayerVertex[] _waveVertices = [];

    /// <summary>Освобождает временную геометрию вместе с ресурсами карты.</summary>
    public void ReleaseWaveGeometry()
    {
        _waveBuffer?.Dispose(); _waveBuffer = null; _waveVertices = [];
    }

    private DynamicVertexBuffer Deform(ReadOnlySpan<SurfaceWave> waves, ReadOnlySpan<LayerVertex> source)
    {
        if (_waveVertices.Length < source.Length)
        {
            _waveBuffer?.Dispose();
            _waveVertices = new LayerVertex[Math.Max(source.Length, 1024)];
            _waveBuffer = new DynamicVertexBuffer(device, LayerVertex.VertexDeclaration, _waveVertices.Length, BufferUsage.WriteOnly);
        }
        source.CopyTo(_waveVertices);
        foreach (var wave in waves)
        for (var i = 0; i < source.Length; i++) _waveVertices[i] = wave.Apply(_waveVertices[i]);
        _waveBuffer!.SetData(_waveVertices, 0, source.Length, SetDataOptions.Discard);
        return _waveBuffer;
    }

    public LayerEffect Effect => effect;

    public Texture2D White => white;

    /// <summary>Draw lit surfaces white, to look at the lightmaps alone.</summary>
    public bool LightmapsOnly { get; set; }
    public int LightingMode { get; set; }

    /// <summary>Vertices to clip space, and the eye in the vertices' space (for generated environment coordinates).</summary>
    public void SetTransform(Matrix worldViewProjection, Vector3 eye, Matrix? world = null)
    {
        effect.WorldViewProjection = worldViewProjection;
        effect.EyePosition = eye;
        effect.ReflectionTransform = world ?? Matrix.Identity;
    }

    /// <summary>Sampler states of the layer shader: two texture units and the lightmap.</summary>
    public void SetSamplers()
    {
        device.SamplerStates[0] = SamplerState.AnisotropicWrap;
        device.SamplerStates[1] = SamplerState.AnisotropicWrap;
        device.SamplerStates[2] = SamplerState.LinearClamp;
    }

    /// <summary>
    /// The passes of the batch's surface at <paramref name="time"/> seconds, tinted by
    /// <paramref name="tint"/>; a tint's alpha below 1 fades an opaque pass over what is behind (a
    /// body about to go, GameClasses.dll 1015BB40).
    /// </summary>
    public void DrawMaterial(MeshBatch batch, float time, Texture2D? lightmap, in DepthFog fog, Vector4 tint, SurfaceMaterial? surfaceOverride = null) =>
        DrawMaterial(batch, SurfaceClock.Of(time), lightmap, fog, tint, surfaceOverride);

    /// <summary>The same by a model's animation state: each surface takes its time and sequence by CONTROLLER.</summary>
    public void DrawMaterial(MeshBatch batch, in SurfaceClock clock, Texture2D? lightmap, in DepthFog fog, Vector4 tint, SurfaceMaterial? surfaceOverride = null)
    {
        var material = surfaceOverride ?? batch.Material;
        device.RasterizerState = material.NoCull ? RasterizerState.CullNone : RasterizerState.CullCounterClockwise;
        foreach (var pass in material.Passes(clock, batch.TexelScale))
        {
            ApplyPass(pass, lightmap, fog, tint);
            var dynamicLight = (material.Surface.Flags & SurfaceFlags.NoDynamicLight) == 0;
            effect.LightingMode = pass.Lighting && (LightingMode >= 2 || dynamicLight) ? LightingMode : 0;
            effect.DynamicLightEnabled = dynamicLight;
            DrawBatch(batch, pass.Waves.Span);
        }
    }

    /// <summary>
    /// The passes of <paramref name="material"/> over a range of the frame's dynamic geometry
    /// (<see cref="DynamicDraw"/>): unlit, texel coordinates are UVs, both sides unless the surface
    /// culls.
    /// </summary>
    public void DrawDynamic(SurfaceMaterial material, float time, in DepthFog fog, Vector4 tint, in DynamicDraw draw, ReadOnlySpan<LayerVertex> source)
    {
        var cull = material.NoCull || draw.Primitive == PrimitiveType.LineList || draw.DepthBias != 0 ? CullMode.None : CullMode.CullCounterClockwiseFace;
        device.RasterizerState = draw.DepthBias == 0
            ? cull == CullMode.None ? RasterizerState.CullNone : RasterizerState.CullCounterClockwise
            : Biased(draw.DepthBias);
        device.SetVertexBuffer(draw.Vertices);
        device.Indices = draw.Indices;
        foreach (var pass in material.Passes(time, Vector2.One))
        {
            ApplyPass(pass, null, fog, tint);
            effect.LightingMode = 0;
            effect.Apply();
            device.SetVertexBuffer(!pass.Waves.IsEmpty ? Deform(pass.Waves.Span, source) : draw.Vertices);
            device.DrawIndexedPrimitives(draw.Primitive, !pass.Waves.IsEmpty ? 0 : draw.BaseVertex, draw.StartIndex, draw.Primitives);
        }
    }

    // Both sides with a constant depth offset (a wallmark's surface polygon offset), one state per offset.
    private RasterizerState Biased(float bias)
    {
        if (!_biased.TryGetValue(bias, out var state))
        {
            state = new RasterizerState { CullMode = CullMode.None, DepthBias = bias };
            _biased[bias] = state;
        }

        return state;
    }

    /// <summary>Освобождает состояния растра устройства.</summary>
    public void Dispose()
    {
        foreach (var state in _biased.Values) { state.Dispose(); }
        _biased.Clear();
        ReleaseWaveGeometry();
    }

    private void ApplyPass(in MaterialPass pass, Texture2D? lightmap, in DepthFog fog, Vector4 tint)
    {
        var fades = tint.W < 1 && pass.ReplacesColor && pass.Program != MaterialProgram.Fresnel;
        device.BlendState = fades ? pass.FadeBlend ?? BlendState.NonPremultiplied : pass.Blend;
        device.DepthStencilState = fades ? DepthStencilState.DepthRead : pass.Depth;
        if (LightmapsOnly && pass.Lighting)
        {
            effect.SetUnits(pass.Unit0 with { Texture = white, Cube = null, Generated = false, Coordinates = MaterialCoordinates.Texel }, null);
        }
        else
        {
            effect.SetUnits(pass.Unit0, pass.Unit1);
        }

        effect.SetLightmap(pass.Lighting ? lightmap : null);
        effect.SetProgram(LightmapsOnly && pass.Lighting ? MaterialProgram.Layers : pass.Program, pass.ProgramParameters, pass.Normalization);
        effect.LayerColor = pass.Color * tint;
        effect.SpecularColor = pass.Specular;
        effect.AlphaReference = pass.AlphaReference;
        effect.AlphaFunction = pass.AlphaFunction;
        effect.SetFog(fog.Near, fog.Far, fog.Enabled && pass.Fog ? fog.Maximum : 0, pass.BlackFog ? Vector3.Zero : fog.Color);
    }

    public void DrawBatch(MeshBatch batch, ReadOnlySpan<SurfaceWave> waves = default)
    {
        effect.Apply();
        device.SetVertexBuffer(!waves.IsEmpty ? Deform(waves, batch.Source ?? throw new InvalidOperationException("Wave requires source vertices.")) : batch.Vertices);
        // A deformed copy holds the batch's own vertices from 0; the batch's buffer may hold others
        // before them (a skinned model's clusters share one).
        var baseVertex = waves.IsEmpty ? batch.BaseVertex : 0;
        if (batch.Indices is { } indices)
        {
            device.Indices = indices;
            device.DrawIndexedPrimitives(PrimitiveType.TriangleList, baseVertex, 0, batch.Triangles);
        }
        else
        {
            device.DrawPrimitives(PrimitiveType.TriangleList, baseVertex, batch.Triangles);
        }
    }
}
