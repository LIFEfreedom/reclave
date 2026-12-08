using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>
/// Draws <see cref="FogVolumeGeometry"/> over the opaque frame (analysis/engine/fog-volumes.md): each
/// vertex's colour times the fog table (SPECIAL_FOGTABLE, read at the vertex's coordinate, filtered and
/// clamped), alpha from the table; blended by alpha or, for addfog media, added. Neither pass writes
/// depth or is culled; the faces' pass draws over the faces themselves (the original compares depth
/// for equality), the portals' pass in front of what is behind them. Depth fog stays off for both, as
/// the original pushes it out of reach for them (CXR_FogState 1003D490).
/// </summary>
public sealed class FogVolumeRenderer : IDisposable
{
    private readonly BasicEffect _effect;
    private readonly BlendState _blend = new()
    {
        ColorSourceBlend = Blend.SourceAlpha, ColorDestinationBlend = Blend.InverseSourceAlpha,
        AlphaSourceBlend = Blend.SourceAlpha, AlphaDestinationBlend = Blend.InverseSourceAlpha,
    };

    private readonly BlendState _add = new()
    {
        ColorSourceBlend = Blend.SourceAlpha, ColorDestinationBlend = Blend.One,
        AlphaSourceBlend = Blend.SourceAlpha, AlphaDestinationBlend = Blend.One,
    };

    private readonly DepthStencilState _depth = new() { DepthBufferEnable = true, DepthBufferWriteEnable = false, DepthBufferFunction = CompareFunction.LessEqual };

    // The faces' pass redraws faces the world mesh already drew, from its own vertices: a nudge toward the
    // eye keeps rounding from losing pixels of the equal depth.
    private readonly RasterizerState _faces = new() { CullMode = CullMode.None, DepthBias = -0.000001f, SlopeScaleDepthBias = -1 };
    private VertexPositionColorTexture[] _vertices = new VertexPositionColorTexture[1024];
    private int[] _indices = new int[3072];

    public FogVolumeRenderer(GraphicsDevice device)
    {
        _effect = new BasicEffect(device)
        {
            LightingEnabled = false,
            VertexColorEnabled = true,
            TextureEnabled = true,
            FogEnabled = false,
            World = Matrix.Identity,
        };
    }

    public void Draw(GraphicsDevice device, FogVolumeGeometry geometry, Texture2D table, in Matrix view, in Matrix projection)
    {
        if (geometry.IsEmpty)
        {
            return;
        }

        var count = geometry.Vertices.Count;
        if (_vertices.Length < count)
        {
            _vertices = new VertexPositionColorTexture[Math.Max(count, _vertices.Length * 2)];
        }

        for (var i = 0; i < count; i++)
        {
            var vertex = geometry.Vertices[i];
            var color = vertex.Color;
            _vertices[i] = new VertexPositionColorTexture(
                new Vector3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z),
                new Color((byte)(color >> 16), (byte)(color >> 8), (byte)color, (byte)(color >> 24)),
                new Vector2(vertex.TableCoordinate, 0.5f));
        }

        var blend = device.BlendState;
        var depth = device.DepthStencilState;
        var rasterizer = device.RasterizerState;
        var sampler = device.SamplerStates[0];
        _effect.View = view;
        _effect.Projection = projection;
        _effect.Texture = table;
        device.DepthStencilState = _depth;
        foreach (var pass in (ReadOnlySpan<FogPass>)[FogPass.Faces, FogPass.AddedFaces, FogPass.Portals, FogPass.AddedPortals])
        {
            var indices = geometry.Indices(pass);
            if (indices.Count == 0)
            {
                continue;
            }

            if (_indices.Length < indices.Count)
            {
                _indices = new int[Math.Max(indices.Count, _indices.Length * 2)];
            }

            indices.CopyTo(_indices);
            device.BlendState = pass is FogPass.AddedFaces or FogPass.AddedPortals ? _add : _blend;
            device.RasterizerState = pass is FogPass.Faces or FogPass.AddedFaces ? _faces : RasterizerState.CullNone;
            _effect.CurrentTechnique.Passes[0].Apply();
            device.SamplerStates[0] = SamplerState.LinearClamp;
            device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _vertices, 0, count, _indices, 0, indices.Count / 3);
        }

        device.BlendState = blend;
        device.DepthStencilState = depth;
        device.RasterizerState = rasterizer;
        device.SamplerStates[0] = sampler;
    }

    public void Dispose()
    {
        _effect.Dispose();
        _blend.Dispose();
        _add.Dispose();
        _depth.Dispose();
        _faces.Dispose();
    }
}
