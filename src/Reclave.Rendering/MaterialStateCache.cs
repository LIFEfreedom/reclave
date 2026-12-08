using Reclave.Formats.Surfaces;
using Microsoft.Xna.Framework.Graphics;
using CompareFunction = Reclave.Formats.Surfaces.CompareFunction;
using XnaCompare = Microsoft.Xna.Framework.Graphics.CompareFunction;
using GfxBlend = Microsoft.Xna.Framework.Graphics.Blend;

namespace Reclave.Rendering;

/// <summary>
/// Состояния проходов, общие для материалов одного рендерера, один экземпляр на устройство:
/// создание устройства не требует, но первое использование привязывает их к нему (R8: статические
/// кэши бросали исключение на втором устройстве). Освобождается вместе с рендерером.
/// </summary>
public sealed class MaterialStateCache : IDisposable
{
    private readonly Dictionary<(RasterMode, ColorWriteChannels), BlendState> _maskedBlends = [];
    private readonly Dictionary<int, DepthStencilState> _depthStates = [];

    // Raster modes as (source, destination) factors, RndrGL 10012E10 / RndrD3D8 10025340.
    // BlendState.Opaque — общий экземпляр MonoGame, здесь не освобождается.
    private readonly BlendState[] _blends =
    [
        BlendState.Opaque,
        Factors(Blend.SourceAlpha, Blend.InverseSourceAlpha),
        Factors(Blend.Zero, Blend.InverseSourceColor),
        Factors(Blend.DestinationColor, Blend.Zero),
        Factors(Blend.One, Blend.One),
        Factors(Blend.SourceAlpha, Blend.One),
        Factors(Blend.DestinationColor, Blend.InverseSourceAlpha),
        Factors(Blend.DestinationColor, Blend.SourceColor),
        Factors(Blend.DestinationColor, Blend.One),
        Factors(Blend.One, Blend.SourceAlpha),
        Factors(Blend.One, Blend.InverseSourceAlpha),
        Factors(Blend.DestinationAlpha, Blend.InverseDestinationAlpha),
    ];

    private bool _disposed;

    public BlendState GetBlendState(SurfaceLayer layer, RasterMode? overrideMode = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mode = overrideMode ?? layer.RasterMode;
        var source = _blends[(int)mode < _blends.Length ? (int)mode : 0];
        var channels = ColorWriteChannels.All;
        if ((layer.Flags & LayerFlags.NoColorWrite) != 0) channels &= ColorWriteChannels.Alpha;
        if ((layer.Flags & LayerFlags.NoAlphaWrite) != 0) channels &= ~ColorWriteChannels.Alpha;
        if (channels == ColorWriteChannels.All) return source;
        var key = (mode, channels);
        lock (_maskedBlends)
        {
            if (_maskedBlends.TryGetValue(key, out var state)) return state;
            state = new BlendState
            {
                ColorSourceBlend = source.ColorSourceBlend, ColorDestinationBlend = source.ColorDestinationBlend,
                AlphaSourceBlend = source.AlphaSourceBlend, AlphaDestinationBlend = source.AlphaDestinationBlend,
                ColorBlendFunction = source.ColorBlendFunction, AlphaBlendFunction = source.AlphaBlendFunction,
                ColorWriteChannels = channels,
            };
            _maskedBlends.Add(key, state);
            return state;
        }
    }

    public DepthStencilState DepthState(SurfaceLayer layer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var function = layer.DepthFunction switch
        {
            CompareFunction.Never => XnaCompare.Never,
            CompareFunction.Less => XnaCompare.Less,
            CompareFunction.Equal => XnaCompare.Equal,
            CompareFunction.Greater => XnaCompare.Greater,
            CompareFunction.NotEqual => XnaCompare.NotEqual,
            CompareFunction.GreaterEqual => XnaCompare.GreaterEqual,
            CompareFunction.Always => XnaCompare.Always,
            _ => XnaCompare.LessEqual,
        };
        var write = (layer.Flags & LayerFlags.NoZWrite) == 0;
        var key = ((int)function * 2) + (write ? 1 : 0);
        lock (_depthStates)
        {
            if (!_depthStates.TryGetValue(key, out var state))
            {
                state = new DepthStencilState { DepthBufferEnable = true, DepthBufferFunction = function, DepthBufferWriteEnable = write };
                _depthStates[key] = state;
            }

            return state;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var state in _blends)
        {
            if (!ReferenceEquals(state, BlendState.Opaque)) state.Dispose();
        }

        foreach (var state in _maskedBlends.Values) state.Dispose();
        _maskedBlends.Clear();
        foreach (var state in _depthStates.Values) state.Dispose();
        _depthStates.Clear();
    }

    private static BlendState Factors(Blend source, Blend destination)
    {
        static GfxBlend Alpha(GfxBlend blend) => blend switch
        {
            GfxBlend.SourceColor => GfxBlend.SourceAlpha,
            GfxBlend.InverseSourceColor => GfxBlend.InverseSourceAlpha,
            GfxBlend.DestinationColor => GfxBlend.DestinationAlpha,
            GfxBlend.InverseDestinationColor => GfxBlend.InverseDestinationAlpha,
            _ => blend,
        };

        return new BlendState
        {
            ColorSourceBlend = source,
            ColorDestinationBlend = destination,
            AlphaSourceBlend = Alpha(source),
            AlphaDestinationBlend = Alpha(destination),
        };
    }
}
