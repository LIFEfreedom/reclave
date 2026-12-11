using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Numerics = System.Numerics;

namespace Reclave.Rendering;

/// <summary>
/// Ремейк: подсветка заслонённых моделей (союзник за стеной, <see cref="SceneSettings.AllyHighlight"/>).
/// В оригинале её нет. Подсвеченные модели и все персонажи (скиннинг) рисуются после остальной
/// непрозрачной геометрии: сначала силуэт подсвеченных ровным цветом там, где глубина кадра ближе
/// модели (тест Greater, без записи глубины), затем все отложенные модели обычным проходом, который
/// закрывает силуэт везде, где модель видна, — так зелёным остаются только части, заслонённые миром
/// и предметами; тела других персонажей и самого союзника силуэт не вызывают.
/// </summary>
public sealed partial class SceneRenderer
{
    private readonly List<Instance> _highlighted = [];
    private Vector4 _highlight;
    private BasicEffect? _highlightEffect;
    private DepthStencilState? _behindWorld;

    /// <inheritdoc cref="Engine.Client.IRenderSink.HighlightsOccluded"/>
    public bool HighlightsOccluded => _settings.AllyHighlight;

    /// <inheritdoc cref="Engine.Client.IRenderSink.SetOccludedHighlight"/>
    public void SetOccludedHighlight(Numerics.Vector4 color) => _highlight = new Vector4(color.X, color.Y, color.Z, color.W);

    /// <summary>Подсветка, с которой добавляется модель: выключенная настройка её снимает.</summary>
    private Vector4 CurrentHighlight => _settings.AllyHighlight && _highlight.W > 0 ? _highlight : Vector4.Zero;

    /// <summary>
    /// Прозрачная поверхность с постоянным приоритетом (вода, спрайт, след на стене) смешивается с тем, что
    /// под ней, и потому ждёт отложенные тела: нарисованная раньше, она не закрывает их погружённую
    /// часть (ReviewV10 R-1). Без отложенных тел порядок кадра от этого не меняется.
    /// </summary>
    private static bool WaitsForBodies(in GeometryBatch batch) => batch.Material is { Transparent: true };

    /// <summary>
    /// Силуэты отложенных подсвеченных моделей, затем обычные непрозрачные проходы всех отложенных —
    /// и подсвеченных, и прочих персонажей, чьи тела союзника не заслоняют.
    /// </summary>
    private void DrawHighlighted(in DepthFog fog, in GeometryView view)
    {
        if (_highlighted.Count == 0) { return; }
        var any = false;
        foreach (var instance in _highlighted) { any |= instance.Highlight.W > 0; }
        if (any) { DrawSilhouettes(); }
        foreach (var instance in _highlighted) { DrawOpaque(instance, fog, identity: false, view); }
        _highlighted.Clear();
    }

    private void DrawSilhouettes()
    {
        var effect = _highlightEffect ??= new BasicEffect(_device) { LightingEnabled = false, TextureEnabled = false, VertexColorEnabled = false };
        effect.View = _view.View;
        effect.Projection = _view.Projection;
        _device.BlendState = BlendState.AlphaBlend;
        _device.DepthStencilState = _behindWorld ??= new DepthStencilState
        {
            DepthBufferEnable = true, DepthBufferWriteEnable = false, DepthBufferFunction = CompareFunction.Greater,
            // Каждая точка силуэта красится один раз: части тела перекрывают друг друга, и полупрозрачный
            // цвет ложился на них дважды и трижды (ReviewV10 R-5). Цель без трафарета рисует как прежде.
            StencilEnable = true, StencilFunction = CompareFunction.NotEqual, ReferenceStencil = 1, StencilPass = StencilOperation.Replace,
        };
        _device.RasterizerState = RasterizerState.CullCounterClockwise;
        foreach (var instance in _highlighted)
        {
            if (instance.Highlight.W <= 0) { continue; }
            effect.World = instance.World;
            effect.DiffuseColor = new Vector3(instance.Highlight.X, instance.Highlight.Y, instance.Highlight.Z);
            effect.Alpha = instance.Highlight.W;
            // ReviewV4 R4-5: an index loop — foreach over IReadOnlyList boxes the enumerator.
            for (var b = 0; b < instance.Batches.Count; b++)
            {
                var batch = instance.Batches[b];
                if ((instance.SurfaceOverride ?? batch.Material).IsSky) { continue; }
                effect.CurrentTechnique.Passes[0].Apply();
                _device.SetVertexBuffer(batch.Vertices);
                _device.Indices = batch.Indices;
                if (batch.Indices is not null) { _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, batch.BaseVertex, 0, batch.Triangles); }
                else { _device.DrawPrimitives(PrimitiveType.TriangleList, batch.BaseVertex, batch.Triangles); }
            }
        }

        TextureBindings.Invalidate(_device);
    }
}
