using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>Блики приоритетом9999 после сцены: сетка глубины, затем AlphaAdd без Z-test.</summary>
internal sealed class FlareRenderer(GraphicsDevice device) : IDisposable
{
    private readonly SpriteBatch _sprites = new(device);
    private OpenGlDepth? _depth;
    private RenderTargetBinding[] _targets = [];

    /// <summary>Куда уходят коды чужих ошибок GL и своя ошибка чтения глубины, по разу.</summary>
    public Action<string>? Log { get; set; }

    public int Draw(IReadOnlyList<FlareRequest> requests, in FrameView view)
    {
        var drawn = 0;
        var viewport = device.Viewport;
        // Into the kept array, not a new one a frame.
        if (_targets.Length != device.RenderTargetCount) { _targets = new RenderTargetBinding[device.RenderTargetCount]; }
        device.GetRenderTargets(_targets);
        var targets = _targets;
        var targetHeight = targets.Length > 0 && targets[0].RenderTarget is RenderTarget2D target
            ? target.Height : device.PresentationParameters.BackBufferHeight;
        // ReviewV4 R4-5: an index loop — foreach over IReadOnlyList boxes the enumerator.
        for (var i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            if (!FlareModel.Project(request.Position, request.Animation, view, viewport, out var quad)) { continue; }
            _depth ??= new OpenGlDepth();
            _depth.Log = Log;
            // MXR10071D70: исходное число проб3;100E13D0 сдвигает Y на две половины сетки.
            const int samples = 3;
            var x = viewport.X + (viewport.Width / 2) + (int)(quad.Relative.X - 1);
            var y = viewport.Y + (viewport.Height / 2) + (int)(quad.Relative.Y - 2);
            var visible = _depth.Visible(x, y, samples, viewport, targetHeight, targets.Length > 0,
                view.Projection, quad.Depth - quad.DepthOffset);
            if (visible == 0) { continue; }
            var argb = FlareModel.OccludedColor(quad.Color, visible, samples * samples);
            var color = new Color((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb,
                (byte)((argb >> 24) * request.Alpha));
            var texture = request.Material.Passes(request.Animation.Time0, Vector2.One)[0].Unit0.Texture;
            var size = 2 * quad.HalfSize;
            var position = quad.Center - new Vector2(quad.HalfSize) - new Vector2(viewport.X, viewport.Y);
            var blend = device.BlendState;
            var depth = device.DepthStencilState;
            var rasterizer = device.RasterizerState;
            var sampler = device.SamplerStates[0];
            try
            {
                _sprites.Begin(SpriteSortMode.Immediate, BlendState.Additive, SamplerState.LinearClamp,
                    DepthStencilState.None, RasterizerState.CullNone);
                _sprites.Draw(texture, position, null, color, 0, Vector2.Zero,
                    new Vector2(size / texture.Width, size / texture.Height), SpriteEffects.None, 0);
                _sprites.End();
            }
            finally
            {
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = rasterizer;
                device.SamplerStates[0] = sampler;
            }
            drawn++;
        }
        return drawn;
    }

    public void Dispose()
    {
        _depth?.Dispose();
        _sprites.Dispose();
    }
}
