using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Engine.Client;
using Reclave.Formats.Worlds;
using Numerics = System.Numerics;

namespace Reclave.Rendering;

public sealed partial class SceneRenderer
{
    private readonly List<CharacterShadow> _characterShadows = [];
    // MXR1007F2F0: восемь карт128²; игрок обновляется каждый кадр, NPC — через один.
    internal const int ShadowMapCount = 8;
    internal const int ShadowMapSize = 128;
    private readonly ShadowSlot?[] _shadowSlots = new ShadowSlot?[ShadowMapCount];
    private BasicEffect? _shadowEffect;

    public (int Requests, int Silhouettes, int Updates, int Vertices, double Milliseconds) ShadowDecalGeometry { get; private set; }

    public void AddCharacterShadow(in CharacterShadow shadow) => _characterShadows.Add(shadow);

    internal static (float Silhouette, float Drop) ShadowWeights(int mode, bool player, bool cutscene, float distance)
    {
        var silhouette = mode > 0 && (player || cutscene || mode > 1)
            ? player ? 1 : Math.Clamp((1000 - distance) * 0.01f, 0, 1) : 0;
        return (silhouette, Math.Clamp((1400 - distance) * 0.01f, 0, 1) * (1 - silhouette));
    }

    /// <summary>GC1015BB40: Z=normalize(normalize(lightDirection)+(0,0,.1)); X из исходного мирового UnitX.</summary>
    internal static Numerics.Matrix4x4 ShadowPlacement(Numerics.Vector3 center, Numerics.Vector3 direction)
    {
        var z = DynamicGeometry.Normalize87(DynamicGeometry.Normalize87(direction) + new Numerics.Vector3(0, 0, 0.1f));
        var y = -DynamicGeometry.Normalize87(Numerics.Vector3.Cross(Numerics.Vector3.UnitX, z));
        // Р15: строго параллельное направление не должно давать NaN.
        if (y.LengthSquared() < 0.5f) { y = -DynamicGeometry.Normalize87(Numerics.Vector3.Cross(Numerics.Vector3.UnitY, z)); }
        var x = Numerics.Vector3.Cross(y, z);
        return new Numerics.Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, center.X, center.Y, center.Z, 1);
    }

    // MXR1007E360: расстояние использует полный угол1°, проекция — FOV1°.
    internal static float ShadowCaptureDistance => (float)(64 / Math.Tan(1 * (double)0.0055555557f * Math.PI));

    private RenderTargetBinding[] _shadowTargets = [];

    private void DrawCharacterShadows()
    {
        if (_world is null || !_settings.Wallmarks || BspFileOf(_world.Resources.WorldFile) is not { World.Models: [var model, ..] }) { return; }
        var started = Stopwatch.GetTimestamp();
        var drawn = 0; var updated = 0; var vertices = 0;
        // ReviewV4 R4-5: one render-target save/restore for all shadows — GetRenderTargets
        // allocates an array per call, and CaptureShadow runs once per shadow per frame.
        // ReviewV4 #242: into an array kept for it - GetRenderTargets() is a new one each frame.
        if (_shadowTargets.Length != _device.RenderTargetCount) { _shadowTargets = new RenderTargetBinding[_device.RenderTargetCount]; }
        _device.GetRenderTargets(_shadowTargets);
        var previousTargets = _shadowTargets;
        // ReviewV5 #264 (R5-5): switching targets resets Viewport and ScissorRectangle
        // to the full target, so the previous ones come back after the targets, not before.
        var viewport = _device.Viewport;
        var scissor = _device.ScissorRectangle;
        try
        {
        foreach (var shadow in _characterShadows)
        {
            var p = shadow.Placement.Translation;
            var distance = Numerics.Vector3.Distance(p, new Numerics.Vector3(_view.Eye.X, _view.Eye.Y, _view.Eye.Z));
            var weights = ShadowWeights(_settings.CharacterShadows, shadow.Player, shadow.Cutscene, distance);
            if (weights.Silhouette > 0.001f && model.ShadowLight is { } light && _library.Surface("S_SHADOWDECAL") is { } source)
            {
                // ReviewV2 №151: поиск вручную — были замыкание и итератор на тень за кадр.
                ShadowSlot? slot = null;
                foreach (var candidate in _shadowSlots)
                {
                    if (candidate?.Instance == shadow.Instance) { slot = candidate; break; }
                }
                if (slot is null)
                {
                    for (var index = 0; index < _shadowSlots.Length; index++)
                    {
                        var candidate = _shadowSlots[index];
                        if (candidate is not null && _frame - candidate.Used <= 1) { continue; }
                        slot = _shadowSlots[index] ??= new ShadowSlot(new RenderTarget2D(_device, ShadowMapSize, ShadowMapSize, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents));
                        slot.Target.Tag = SamplerState.LinearClamp;
                        slot.Instance = shadow.Instance; slot.Updated = int.MinValue;
                        slot.Material ??= new SurfaceMaterial(source.Surface, _textures, _white, _states, _settings, slot.Target);
                        break;
                    }
                }
                if (slot is not null)
                {
                    slot.Used = _frame;
                    var placement = ShadowPlacement(shadow.Center, light.Direction(shadow.Center));
                    if (slot.Updated == int.MinValue || _frame - slot.Updated >= (shadow.Player ? 1 : 2))
                    { CaptureShadow(slot.Target, shadow, placement); slot.Updated = _frame; updated++; }
                    slot.Mark.Update(model, placement, 1 - shadow.Alpha * weights.Silhouette, slot.Material);
                    var before = _geometry.VertexCount;
                    slot.Mark.Marks.Emit(_geometry);
                    _geometry.End();
                    vertices += _geometry.VertexCount - before;
                    drawn++;
                }
            }
            if (weights.Drop > 0.001f)
            {
                // AddDropShadow сам применяет спад1300…1400: сюда передаётся только остаток силуэта.
                AddDropShadow(p, shadow.Alpha * (1 - weights.Silhouette));
            }
        }
        }
        finally
        {
            _device.SetRenderTargets(previousTargets);
            _device.Viewport = viewport;
            _device.ScissorRectangle = scissor;
        }
        ShadowDecalGeometry = (_characterShadows.Count, drawn, updated, vertices, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private void CaptureShadow(RenderTarget2D target, in CharacterShadow shadow, in Numerics.Matrix4x4 placement)
    {
        // The render targets, viewport and scissor are saved and restored once around
        // all shadows (DrawCharacterShadows, targets first); only the pixel states stay local.
        var blend = _device.BlendState; var depth = _device.DepthStencilState; var rasterizer = _device.RasterizerState;
        try
        {
            _device.SetRenderTarget(target);
            // LightmapBlend = dest*(1-source): чёрный фон и белый силуэт.
            _device.Clear(Color.Black);
            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.Default;
            _device.RasterizerState = RasterizerState.CullNone;
            var effect = _shadowEffect ??= new BasicEffect(_device) { LightingEnabled = false, TextureEnabled = false, VertexColorEnabled = false, DiffuseColor = Vector3.One };
            var m = Xna(placement);
            var distance = ShadowCaptureDistance;
            effect.View = Matrix.CreateLookAt(m.Translation + m.Backward * distance, m.Translation, -m.Up);
            effect.Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(1), 1, 1, 100000);
            Span<int> models = stackalloc int[3] { shadow.Model0, shadow.Model1, shadow.Model2 };
            for (var i = 0; i < models.Length; i++)
            {
                if (models[i] == 0) { continue; }
                IReadOnlyList<MeshBatch>? batches = null;
                effect.World = Matrix.Identity;
                if (shadow.Skinned && _skinned.TryGetValue((shadow.Instance + i, models[i]), out var skinned) && skinned.Frame == _frame)
                { batches = skinned.Mesh.Batches; }
                else if (!shadow.Skinned && Xmd(_world!.Resources.NameOf(models[i]), ModelLevel(_world.Resources.NameOf(models[i]), shadow.Placement.Translation)) is { } mesh)
                { batches = mesh.Batches; effect.World = Xna(shadow.Placement); }
                if (batches is null) { continue; }
                // ReviewV4 R4-5: an index loop — foreach over IReadOnlyList boxes the enumerator.
                for (var b = 0; b < batches.Count; b++)
                {
                    var batch = batches[b];
                    effect.CurrentTechnique.Passes[0].Apply();
                    _device.SetVertexBuffer(batch.Vertices);
                    _device.Indices = batch.Indices;
                    if (batch.Indices is not null) { _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, batch.BaseVertex, 0, batch.Triangles); }
                    else { _device.DrawPrimitives(PrimitiveType.TriangleList, batch.BaseVertex, batch.Triangles); }
                }
            }
        }
        finally
        {
            _device.BlendState = blend; _device.DepthStencilState = depth; _device.RasterizerState = rasterizer;
            TextureBindings.Invalidate(_device);
        }
    }

    /// <summary>
    /// ReviewV4 #242 (#151 rest), ReviewV6 #287: a slot's silhouette mark (S_SHADOWDECAL, size
    /// and tolerance 64, flags 2, the strength in the time) and what it was projected with. A
    /// character standing still under a static light keeps its projection; a move or a change
    /// of strength projects it anew. The slot's material never changes, the world model only
    /// with the world, which drops the slots.
    /// </summary>
    internal sealed class ShadowMark
    {
        private Numerics.Matrix4x4 _placement;
        private float _strength;
        private bool _projected;

        public Wallmarks Marks { get; } = new();

        /// <summary>Whether the mark was projected anew.</summary>
        public bool Update(BspModel model, in Numerics.Matrix4x4 placement, float strength, SurfaceMaterial? material)
        {
            if (_projected && _placement == placement && _strength == strength) { return false; }
            Marks.Clear();
            Marks.Add(model, new WallmarkRequest("S_SHADOWDECAL", placement, 64, 64, 2, strength), material);
            (_placement, _strength, _projected) = (placement, strength, true);
            return true;
        }
    }

    private sealed class ShadowSlot(RenderTarget2D target)
    {
        public RenderTarget2D Target { get; } = target;
        public SurfaceMaterial? Material;
        public ShadowMark Mark { get; } = new();
        public int Instance;
        public int Used;
        public int Updated;
    }
}
