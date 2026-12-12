using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>
/// Гамма и overbright итогового кадра по RndrD3D8 100259B0, включая GUI и видео: таблица устройства с
/// усилением <c>vid_overbright</c> на все каналы (analysis/engine/client.md §LIGHTINGMODE и FOG_DISABLE).
/// </summary>
public sealed class DisplayColorCorrection : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly Effect _effect;
    private readonly SpriteBatch _sprites;
    private readonly Texture2D _ramp;
    private RenderTarget2D? _frame;
    // The samples the frame was asked for: MonoGame rounds what it gets, so the frame's own count may differ.
    private int _frameSamples = -1;
    private RenderTargetBinding[] _previous = [];
    private Viewport _viewport;
    private float _exponent = float.NaN;
    private float _scale = float.NaN;
    private int? _windowSamples;
    private Point _windowSize;

    public DisplayColorCorrection(GraphicsDevice device, Effect effect)
    {
        _device = device;
        _effect = effect.Clone();
        _effect.CurrentTechnique = _effect.Techniques["DisplayGamma"];
        _sprites = new SpriteBatch(device);
        _ramp = new Texture2D(device, 256, 1);
        TextureBindings.Invalidate(device);
        _effect.Parameters["DisplayRamp"].SetValue(_ramp);
    }

    /// <summary>
    /// Исходная 16-битная таблица устройства: <c>min(65 280, (255·(i/255)^γ·scale + 0)·256)</c> с одним
    /// усилением <paramref name="scale"/> на все каналы (глобальная переменная 1 рендера, её ставит
    /// <c>vid_overbright</c>) и нулевым сдвигом.
    /// </summary>
    public static ushort[] GammaRamp(float exponent, float scale = 1)
    {
        if (!float.IsFinite(exponent) || exponent <= 0) { throw new ArgumentOutOfRangeException(nameof(exponent)); }
        if (!float.IsFinite(scale) || scale <= 0) { throw new ArgumentOutOfRangeException(nameof(scale)); }
        var ramp = new ushort[256];
        for (var i = 0; i < ramp.Length; i++)
        {
            // fistp пишет 64 бита, так что большое значение не переполняется до зажима.
            var value = ((Math.Pow(i * (double)0.0039215689f, exponent) * 255.0 * scale) + 0) * 256.0;
            ramp[i] = (ushort)Math.Clamp((long)value, 0, 65280);
        }
        return ramp;
    }

    /// <summary>
    /// Тексели таблицы, которую читает DisplayPS: старший байт 16-битного значения в RGB, альфа 255.
    /// Канал i кадра становится <c>GammaRamp[i] &gt;&gt; 8</c>; единичная таблица — тождество.
    /// </summary>
    public static Color[] RampTexels(float exponent, float scale = 1) =>
        [.. GammaRamp(exponent, scale).Select(value => new Color(value >> 8, value >> 8, value >> 8, 255))];

    /// <summary>
    /// Начинает кадр с коррекцией: гамма <paramref name="exponent"/> и overbright <paramref name="scale"/>.
    /// Единичные гамма и усиление рисуются напрямую. Своя цель кадра берёт столько выборок, сколько у
    /// прежней цели на деле: у окна — по GL (<see cref="WindowFramebuffer"/>), а не по
    /// <c>PresentationParameters</c>, которые могут обещать выборки окну без них — такая цель была и
    /// дорогой (0,4–1,2 мс), и сглаживала кадр, которого окно не сглаживает. Игра MSAA не просит (ReviewV9 R9-1).
    /// </summary>
    public bool Begin(float exponent, float scale = 1)
    {
        if (exponent == 1 && scale == 1) { return false; }
        if (_exponent != exponent || _scale != scale)
        {
            _ramp.SetData(RampTexels(exponent, scale));
            _exponent = exponent;
            _scale = scale;
        }
        // ReviewV4 #242: the previous targets are copied into the kept array, not a new one a frame.
        if (_previous.Length != _device.RenderTargetCount) { _previous = new RenderTargetBinding[_device.RenderTargetCount]; }
        _device.GetRenderTargets(_previous);
        var samples = _previous.Length > 0 && _previous[0].RenderTarget is RenderTarget2D previous
            ? previous.MultiSampleCount : WindowSamples();
        _viewport = _device.Viewport;
        if (NeedsNewFrame(_frame is null, _frame?.Width ?? 0, _frame?.Height ?? 0, _frameSamples, _viewport.Width, _viewport.Height, samples))
        {
            _frame?.Dispose();
            _frameSamples = samples;
            _frame = new RenderTarget2D(_device, _viewport.Width, _viewport.Height, false,
                SurfaceFormat.Color, DepthFormat.Depth24Stencil8, samples, RenderTargetUsage.DiscardContents);
            TextureBindings.Invalidate(_device);
        }
        _device.SetRenderTarget(_frame);
        return true;
    }

    // ReviewV9 R9-4: the frame's count was compared with the window's GL_SAMPLES as it came; a driver whose
    // count MonoGame rounds (3, 6) made a new frame every frame. The count asked for is compared instead.
    internal static bool NeedsNewFrame(bool missing, int width, int height, int askedSamples, int viewportWidth, int viewportHeight, int samples) =>
        missing || width != viewportWidth || height != viewportHeight || askedSamples != samples;

    // Asked again when the back buffer changes size (a new mode may bring a new window framebuffer).
    private int WindowSamples()
    {
        var parameters = _device.PresentationParameters;
        var size = new Point(parameters.BackBufferWidth, parameters.BackBufferHeight);
        if (_windowSamples is null || size != _windowSize)
        {
            _windowSamples = WindowFramebuffer.Samples() ?? parameters.MultiSampleCount;
            _windowSize = size;
        }
        return _windowSamples.Value;
    }

    /// <summary>Переносит весь кадр в прежнюю цель, сохраняя альфу.</summary>
    public void End()
    {
        _device.SetRenderTargets(_previous);
        _device.Viewport = _viewport;
        _effect.Parameters["DisplayProjection"].SetValue(Matrix.CreateOrthographicOffCenter(0, _viewport.Width, _viewport.Height, 0, 0, 1));
        _sprites.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, _effect);
        _sprites.Draw(_frame!, new Rectangle(0, 0, _viewport.Width, _viewport.Height), Color.White);
        _sprites.End();
    }

    public void Dispose()
    {
        _frame?.Dispose();
        _ramp.Dispose();
        _sprites.Dispose();
        _effect.Dispose();
    }
}
