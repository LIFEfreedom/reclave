using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Fonts;
using Reclave.Formats.Images;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Models;
using Reclave.Formats.Animations;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Num = System.Numerics;

namespace Reclave.Rendering;

/// <summary>Те же проходы SurfaceMaterial рисуют HUD; шрифты загружаются из установки.</summary>
public sealed class OverlayRenderer : IOverlaySink, IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly LayerRenderer _layers;
    private readonly TextureCache _textures;
    private readonly ResourceManager _files;
    private readonly Func<string, ModelMesh?> _model;
    // "XMD:" + name of the GUI's models, made once a name (review V9, R9-3): a new string every frame.
    private readonly PrefixedNames _xmd = new("XMD:");
    private readonly SurfaceLibrary _surfaces;
    private readonly MaterialStateCache _states;
    private readonly SceneSettings? _settings;
    private readonly SpriteBatch _sprites;
    private Num.Vector4? _overlayClip;
    private bool _quadVisible = true;
    private readonly Dictionary<string, (XfcFont Font, Texture2D Texture)> _fonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture2D> _videoFrames = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextLayoutCache _layouts = new();
    private readonly LayerVertex[] _quad = new LayerVertex[6];
    private readonly RasterizerState _clip = new() { CullMode = CullMode.None, ScissorTestEnable = true };
    private readonly BlendState _depthOnly = new() { ColorWriteChannels = ColorWriteChannels.None };
    private readonly DepthStencilState _resetDepth = new() { DepthBufferFunction = Microsoft.Xna.Framework.Graphics.CompareFunction.Always };
    private readonly BlendState _alphaOnly = new() { ColorWriteChannels = ColorWriteChannels.Alpha };
    private readonly DepthStencilState _overBodies = new()
    { DepthBufferWriteEnable = false, DepthBufferFunction = Microsoft.Xna.Framework.Graphics.CompareFunction.Greater };
    private (string Name, SkinnedModel Model, SkinnedInstance Instance, SkeletonPose Pose)? _guiSkin;

    public OverlayRenderer(GraphicsDevice device, LayerRenderer layers, TextureCache textures, SurfaceLibrary surfaces, MaterialStateCache states, ResourceManager files, Func<string, ModelMesh?> model, SceneSettings? settings = null)
    {
        _device = device; _layers = layers; _textures = textures; _surfaces = surfaces; _states = states; _files = files; _model = model;
        _settings = settings;
        _sprites = new SpriteBatch(device);
    }

    public float HudScale => Math.Clamp(640f / _device.Viewport.Width, 0.5f, 1);
    public Action<string, MaterialPass>? PassTrace { get; set; }
    public float AspectRatio => (float)_device.Viewport.Width / _device.Viewport.Height;

    public Num.Vector2 SurfaceSize(string name)
    {
        if (_videoFrames.TryGetValue(name, out var video)) { return new Num.Vector2(video.Width, video.Height); }
        var material = Material(name);
        return material is null ? new Num.Vector2(64, 64) : new Num.Vector2(material.ReferenceSize.X, material.ReferenceSize.Y);
    }

    // GUI-контекст оригинала принимает и материалы XSU, и обычные текстуры XTC.
    private SurfaceMaterial? Material(string name) => _surfaces.Surface(name)
        ?? _surfaces.Texture(name, RasterMode.AlphaBlend);

    public void Begin()
    {
        _overlayClip = null;
        _layers.SetTransform(Matrix.CreateOrthographicOffCenter(0, 640, 480, 0, 0, 1), Vector3.Zero);
        _layers.Effect.SetLightmap(null);
        _layers.Effect.LightingMode = 0;
        // ReviewV2 №149: поле переживает сцену (SetLights выставляет 0/1/2 на экземпляр); оверлеям свет не нужен.
        _layers.LightingMode = 0;
        _layers.Effect.SpecularColor = false;
        _layers.Effect.SetFog(0, 1, 0, Vector3.Zero);
        _device.DepthStencilState = DepthStencilState.None;
        _device.RasterizerState = RasterizerState.CullNone;
        _device.SamplerStates[0] = _device.SamplerStates[1] = SamplerState.LinearClamp;
    }

    public void Rectangle(Num.Vector4 rectangle, uint color) =>
        Plain(_layers.White, rectangle, new Num.Vector4(0, 0, 1, 1), Vector(RectangleColor(rectangle, color)));

    // Альфа подсветки 15…28 (GW10015BF0) задана точно: усиление контраста сделало бы из неё серую плашку.
    public void AdditiveRectangle(Num.Vector4 rectangle, uint color) =>
        Plain(_layers.White, rectangle, new Num.Vector4(0, 0, 1, 1), Vector(color), BlendState.Additive);

    public void Clip(Num.Vector4? rectangle)
    {
        _overlayClip = rectangle;
        if (rectangle is not { } bounds) { _device.RasterizerState = RasterizerState.CullNone; return; }
        var viewport = _device.Viewport;
        var left = (int)MathF.Floor(bounds.X * viewport.Width / 640);
        var top = (int)MathF.Floor(bounds.Y * viewport.Height / 480);
        var right = (int)MathF.Ceiling((bounds.X + bounds.Z) * viewport.Width / 640);
        var bottom = (int)MathF.Ceiling((bounds.Y + bounds.W) * viewport.Height / 480);
        _device.ScissorRectangle = Microsoft.Xna.Framework.Rectangle.Intersect(viewport.Bounds,
            new Rectangle(viewport.X + left, viewport.Y + top, Math.Max(0, right - left), Math.Max(0, bottom - top)));
        _device.RasterizerState = _clip;
    }

    public void Surface(string name, Num.Vector4 rectangle, uint color, float time, float fill = 1)
    {
        if (_videoFrames.TryGetValue(name, out var frame))
        {
            fill = Math.Clamp(fill, 0, 1); rectangle.Z *= fill;
            Image(frame, rectangle, color, new Num.Vector4(0, 0, frame.Width * fill, frame.Height));
            return;
        }
        var material = Material(name);
        if (material is null || fill <= 0) { return; }
        fill = Math.Clamp(fill, 0, 1);
        rectangle.Z *= fill;
        Vertices(rectangle, new Num.Vector4(0, 0, fill, 1));
        DrawSurface(material, color, time);
    }

    /// <summary>Текстура принадлежит вызывающему плееру; null снимает подмену до Dispose.</summary>
    public void SetVideoFrame(string name, Texture2D? frame)
    {
        if (frame is null) { _videoFrames.Remove(name); }
        else { _videoFrames[name] = frame; }
    }

    public void Image(string name, Num.Vector4 rectangle, uint color, Num.Vector4? source = null)
    {
        if (rectangle.Z <= 0 || rectangle.W <= 0 || (_videoFrames.GetValueOrDefault(name) ?? _textures.Get(name)) is not { } texture) { return; }
        Image(texture, rectangle, color, source);
    }

    /// <summary>
    /// Альфа 1 везде, где в цели есть тело (записана глубина). Блестящие поверхности держат в альфе цели
    /// маску блеска, и слой со сценой, положенный на видео, без этого просвечивает (ReviewV10 R-2).
    /// Пустой фон и то, что глубины не пишет (свечения, появляющийся герой), сохраняют свою альфу.
    /// </summary>
    public void CoverBodies()
    {
        Begin();
        _device.DepthStencilState = _overBodies; _device.BlendState = _alphaOnly;
        _layers.Effect.SetUnits(new TextureUnit(_layers.White, Matrix.Identity, false, false), null);
        _layers.Effect.LayerColor = Vector4.One; _layers.Effect.AlphaReference = 0;
        Vertices(new Num.Vector4(0, 0, 640, 480), new Num.Vector4(0, 0, 1, 1), depth: -1);
        Draw();
        _device.DepthStencilState = DepthStencilState.None; _device.BlendState = BlendState.NonPremultiplied;
    }

    public void AdditiveSurface(string name, Num.Vector4 rectangle, uint color, float time)
    {
        if ((_videoFrames.GetValueOrDefault(name) ?? _textures.Get(name)) is { } texture)
        { Image(texture, rectangle, color, null, BlendState.Additive); }
    }

    public void AdditiveImage(string name, Num.Vector4 rectangle, uint color, Num.Vector4? source = null)
    {
        if ((_videoFrames.GetValueOrDefault(name) ?? _textures.Get(name)) is { } texture)
        { Image(texture, rectangle, color, source, BlendState.Additive); }
    }

    /// <summary>Кадр видео, загруженный хостом в Texture2D; тот же виртуальный клип и состояния GUI.</summary>
    public void Image(Texture2D texture, Num.Vector4 rectangle, uint color, Num.Vector4? source = null, BlendState? imageBlend = null)
    {
        if (rectangle.Z <= 0 || rectangle.W <= 0) { return; }
        var rasterizer = _device.RasterizerState;
        var blend = _device.BlendState;
        var depth = _device.DepthStencilState;
        var viewport = _device.Viewport;
        var pixels = source is { } s ? new Num.Vector4(s.X, s.Y, s.X + s.Z, s.Y + s.W) : new Num.Vector4(0, 0, texture.Width, texture.Height);
        if (!ClipQuad(ref rectangle, ref pixels, _overlayClip)) { return; }
        var crop = new Rectangle((int)pixels.X, (int)pixels.Y, (int)(pixels.Z - pixels.X), (int)(pixels.W - pixels.Y));
        _sprites.Begin(SpriteSortMode.Immediate, imageBlend ?? BlendState.NonPremultiplied, SamplerState.LinearClamp,
            DepthStencilState.None, rasterizer, transformMatrix: Matrix.CreateScale(viewport.Width / 640f, viewport.Height / 480f, 1));
        _sprites.Draw(texture, new Rectangle((int)rectangle.X, (int)rectangle.Y, (int)rectangle.Z, (int)rectangle.W), crop, new Color(ColorVector(color)));
        _sprites.End();
        _device.RasterizerState = rasterizer; _device.BlendState = blend; _device.DepthStencilState = depth;
    }

    internal void Billboard(string name, Vector3 position, float radius, float time, in FrameView view)
    {
        var material = Material(name);
        if (material is null || radius <= 0) { return; }
        _quadVisible = true;
        var axes = Matrix.Invert(view.View);
        var right = axes.Right * radius;
        var up = axes.Up * radius;
        LayerVertex Vertex(Vector3 point, Vector2 uv) => new(point, axes.Backward, uv, Vector2.Zero, Color.White);
        _quad[0] = Vertex(position - right + up, Vector2.Zero);
        _quad[1] = Vertex(position + right + up, Vector2.UnitX);
        _quad[2] = Vertex(position + right - up, Vector2.One);
        _quad[3] = _quad[0]; _quad[4] = _quad[2];
        _quad[5] = Vertex(position - right - up, Vector2.UnitY);
        _layers.SetTransform(view.View * view.Projection, view.Eye);
        _layers.Effect.SetLightmap(null);
        _layers.Effect.SetFog(0, 1, 0, Vector3.Zero);
        _device.DepthStencilState = DepthStencilState.None;
        _device.RasterizerState = RasterizerState.CullNone;
        _device.SamplerStates[0] = _device.SamplerStates[1] = SamplerState.LinearClamp;
        DrawSurface(material, 0xFFFFFFFF, time, overlay: false);
    }

    public void Model(string name, Num.Vector4 rectangle, float time)
    {
        if (rectangle.Z <= 0 || rectangle.W <= 0 || _model(_xmd.Get(name)) is not { Bounds.Radius: > 0 } mesh) { return; }
        if (_files.GetXmd(_xmd.Get(name)) is not { } source) { return; }
        RenderModel(mesh.Batches, source.Levels[0].BoundsMin, source.Levels[0].BoundsMax, rectangle, time, time);
    }

    public void Model(string name, Num.Vector4 rectangle, float time, string animation, int sequence, float animationTime, string itemType = "")
    {
        if (rectangle.Z <= 0 || rectangle.W <= 0) { return; }
        var model = _files.GetXmd(_xmd.Get(name));
        var set = _files.GetAnimationSet(animation);
        if (model?.Skeleton is not { } skeleton || set is null || sequence < 0 || sequence >= set.Sequences.Count)
        {
            if (model is not null && _model(_xmd.Get(name)) is { } rigid)
            { RenderModel(rigid.Batches, model.Levels[0].BoundsMin, model.Levels[0].BoundsMax, rectangle, time, animationTime, itemType); }
            return;
        }
        if (_guiSkin is not { } cached || cached.Name != name)
        {
            if (_guiSkin is { } previous) { previous.Instance.Dispose(); previous.Model.Dispose(); }
            var skin = SkinnedModel.Build(_device, model, _textures, _layers.White, _states, _settings);
            cached = (name, skin, skin.CreateInstance(_device), new SkeletonPose(skeleton));
            _guiSkin = cached;
        }
        if (!cached.Model.Fits(skeleton.Nodes.Count))
        {
            if (_model(_xmd.Get(name)) is { } rigid)
            { RenderModel(rigid.Batches, model.Levels[0].BoundsMin, model.Levels[0].BoundsMax, rectangle, time, animationTime, itemType); }
            return;
        }
        // Локальная деформация; исходный GW10024AC3 центрирует модель отдельной матрицей рисования.
        // Узлы оружия без move track не принимают перенос через EvalAnim.
        cached.Pose.Evaluate([new AnimationLayer(set.Sequences[sequence], animationTime)], Num.Matrix4x4.Identity);
        cached.Instance.Skin(cached.Pose.Matrices, Color.White);
        cached.Instance.Upload();
        var bounds = GuiModelView.PoseBounds(model.Levels[0], cached.Pose.Matrices);
        RenderModel(cached.Instance.Batches, bounds.Min, bounds.Max, rectangle, time, animationTime, itemType, animated: true);
    }

    private void RenderModel(IReadOnlyList<MeshBatch> batches, Num.Vector3 min, Num.Vector3 max, Num.Vector4 rectangle, float time,
        float modelTime, string itemType = "", bool animated = false)
    {
        if (rectangle.Z <= 0 || rectangle.W <= 0 || max == min) { return; }
        var viewport = _device.Viewport;
        var width = (int)MathF.Ceiling(rectangle.Z * viewport.Width / 640);
        var height = (int)MathF.Ceiling(rectangle.W * viewport.Height / 480);
        var lightmapsOnly = _layers.LightmapsOnly;
        try
        {
            _device.Viewport = new Viewport(viewport.X + (int)(rectangle.X * viewport.Width / 640),
                viewport.Y + (int)(rectangle.Y * viewport.Height / 480), width, height);
            // Сбрасываем глубину только в области модели, сохраняя уже нарисованный цвет HUD и мира.
            _device.DepthStencilState = _resetDepth; _device.BlendState = _depthOnly;
            _device.RasterizerState = RasterizerState.CullNone;
            _layers.SetTransform(Matrix.CreateOrthographicOffCenter(0, 640, 480, 0, 0, 1), Vector3.Zero);
            _layers.Effect.SetUnits(new TextureUnit(_layers.White, Matrix.Identity, false, false), null);
            _layers.Effect.LayerColor = Vector4.One; _layers.Effect.AlphaReference = 0;
            Vertices(new Num.Vector4(0, 0, 640, 480), new Num.Vector4(0, 0, 1, 1), depth: -1);
            Draw();
            var modelView = GuiModelView.Create(min, max, width, height, modelTime, itemType, animated);
            _layers.SetTransform(modelView.World * modelView.View * modelView.Projection,
                Vector3.Transform(modelView.Eye, Matrix.Invert(modelView.World)), modelView.World);
            _layers.SetSamplers(); _layers.LightmapsOnly = false;
            // ReviewV2 №149: модели GUI явно без света — иначе мигают чужим светом последнего экземпляра сцены.
            _layers.LightingMode = 0;
            foreach (var batch in batches) { _layers.DrawMaterial(batch, time, null, default, Vector4.One); }
        }
        finally
        {
            _device.Viewport = viewport; _layers.LightmapsOnly = lightmapsOnly;
            Begin();
        }
    }

    private void DrawSurface(SurfaceMaterial material, uint color, float time, bool overlay = true)
    {
        foreach (var pass in material.Passes(time, Vector2.One))
        {
            var fades = pass.ReplacesColor && (color >> 24) < 255 && pass.Program != MaterialProgram.Fresnel;
            _device.BlendState = fades ? pass.FadeBlend ?? BlendState.NonPremultiplied : pass.Blend;
            _layers.Effect.SetUnits(pass.Unit0, pass.Unit1);
            _layers.Effect.SetProgram(pass.Program, pass.ProgramParameters, pass.Normalization);
            // SetUnits ставит адресацию мира из Texture.Tag; GUI использует собственный sampler.
            if (overlay) { _device.SamplerStates[0] = _device.SamplerStates[1] = SamplerState.LinearClamp; }
            _layers.Effect.LayerColor = pass.Color * ColorVector(color);
            _layers.Effect.AlphaReference = pass.AlphaReference;
            _layers.Effect.AlphaFunction = pass.AlphaFunction;
            // ReviewV2 №149: прицел и спрайты HUD рисуются без света сцены (прошлый LightMode 2 умножает на чужой ModelLightColor).
            _layers.Effect.LightingMode = 0;
            Draw();
            PassTrace?.Invoke(material.Name, pass);
        }
    }

    private (XfcFont Font, Texture2D Texture)? Font(string font)
    {
        if (!_fonts.TryGetValue(font, out var cached))
        {
            if (_files.FindFile($"Fonts/{font}.xfc") is not { } path) { return null; }
            var data = XfcFont.Open(path);
            var mip = data.Mips[0];
            var texture = new Texture2D(_device, mip.Width, mip.Height);
            texture.SetData(ImageDecoder.ToRgba(mip));
            TextureBindings.Invalidate(_device);
            cached = (data, texture); _fonts[font] = cached;
        }
        return cached;
    }

    public float TextHeight(string font, string text, float size, float width = 600) =>
        Font(font) is { } cached ? _layouts.Get(cached.Font, text, size, width).Height : size;

    public int TextLines(string font, string text, float size, float width = 600) =>
        Font(font) is { } cached ? _layouts.Get(cached.Font, text, size, width).Lines.Count : 1;

    public float TextWidth(string font, string text, float size, float width = 600) =>
        Font(font) is { } cached ? _layouts.Get(cached.Font, text, size, width).Width : size * 0.6f * text.Length;

    public void Text(string font, string text, Num.Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true)
    {
        if (Font(font) is not { } cached) { return; }
        var layout = _layouts.Get(cached.Font, text, size, width);
        var oldRasterizer = _device.RasterizerState;
        var oldScissor = _device.ScissorRectangle;
        var oldClip = _overlayClip;
        var viewport = _device.Viewport;
        var left = position.X - (centered ? width * 0.5f : 0);
        var bounds = new Rectangle(viewport.X + (int)(left * viewport.Width / 640), viewport.Y,
            (int)Math.Ceiling(width * viewport.Width / 640), viewport.Height);
        var clip = oldRasterizer.ScissorTestEnable ? oldScissor : viewport.Bounds;
        _device.ScissorRectangle = Microsoft.Xna.Framework.Rectangle.Intersect(bounds, clip);
        _device.RasterizerState = _clip;
        var virtualClip = new Num.Vector4(left, 0, width, 480);
        _overlayClip = oldClip is { } parent ? Intersection(virtualClip, parent) : virtualClip;
        var oldBlend = _device.BlendState; var oldDepth = _device.DepthStencilState;
        _sprites.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, SamplerState.LinearClamp, DepthStencilState.None, _clip,
            transformMatrix: Matrix.CreateScale(viewport.Width / 640f, viewport.Height / 480f, 1));
        try
        {
            var glyphs = layout.Glyphs;
            for (var g = 0; g < glyphs.Count; g++)
            {
                var placed = glyphs[g];
                var glyph = placed.Glyph;
                var tint = TextLayoutCache.Tint(placed.Color, color);
                var at = position + placed.Position - new Num.Vector2(centered ? layout.Lines[placed.Line] * 0.5f : 0, 0);
                var rectangle = new Num.Vector4(at.X, at.Y, glyph.Size.X * placed.Scale, glyph.Size.Y * placed.Scale);
                if (outline)
                {
                    for (var y = -1; y <= 1; y++)
                    {
                        for (var x = -1; x <= 1; x++)
                        {
                            if (x == 0 && y == 0) { continue; }
                            DrawGlyph(rectangle + new Num.Vector4(x, y, 0, 0), glyph.Uv, tint & 0xFF000000);
                        }
                    }
                }
                DrawGlyph(rectangle, glyph.Uv, tint);
            }
        }
        finally
        {
            _sprites.End();
            _device.RasterizerState = oldRasterizer; _device.ScissorRectangle = oldScissor; _overlayClip = oldClip;
            _device.BlendState = oldBlend; _device.DepthStencilState = oldDepth;
        }

        void DrawGlyph(Num.Vector4 rectangle, Num.Vector4 uv, uint tint)
        {
            if (!ClipQuad(ref rectangle, ref uv, _overlayClip)) { return; }
            var texture = cached.Texture;
            var source = new Rectangle((int)MathF.Round(uv.X * texture.Width), (int)MathF.Round(uv.Y * texture.Height),
                (int)MathF.Round((uv.Z - uv.X) * texture.Width), (int)MathF.Round((uv.W - uv.Y) * texture.Height));
            if (source.Width <= 0 || source.Height <= 0) { return; }
            _sprites.Draw(texture, new Vector2(rectangle.X, rectangle.Y), source, new Color(ColorVector(tint)), 0, Vector2.Zero,
                new Vector2(rectangle.Z / source.Width, rectangle.W / source.Height), SpriteEffects.None, 0);
        }
    }

    /// <summary>Освобождает модель GUI старой карты; шрифты и кадры видео принадлежат интерфейсу.</summary>
    public void UnloadWorld()
    {
        if (_guiSkin is { } skin) { skin.Instance.Dispose(); skin.Model.Dispose(); _guiSkin = null; }
    }

    public void Dispose()
    {
        UnloadWorld();
        foreach (var (_, texture) in _fonts.Values) { texture.Dispose(); }
        _fonts.Clear();
        _clip.Dispose();
        _sprites.Dispose();
        _depthOnly.Dispose(); _resetDepth.Dispose(); _alphaOnly.Dispose(); _overBodies.Dispose();
    }

    private void Plain(Texture2D texture, Num.Vector4 rectangle, Num.Vector4 uv, Vector4 color, BlendState? blend = null)
    {
        Vertices(rectangle, uv);
        _device.BlendState = blend ?? BlendState.NonPremultiplied;
        // ReviewV2 №149: прямоугольники HUD тоже без света сцены.
        _layers.Effect.LightingMode = 0;
        _layers.Effect.SetUnits(new TextureUnit(texture, Matrix.Identity, false, false), null);
        _device.SamplerStates[0] = SamplerState.LinearClamp;
        _layers.Effect.LayerColor = color;
        _layers.Effect.AlphaReference = 0;
        Draw();
    }

    private void Vertices(Num.Vector4 rectangle, Num.Vector4 uv, float depth = 0)
    {
        _quadVisible = ClipQuad(ref rectangle, ref uv, _overlayClip);
        if (!_quadVisible) { return; }
        LayerVertex Vertex(float x, float y, float u, float v) => new(new Vector3(x, y, depth), Vector3.UnitZ, new Vector2(u, v), Vector2.Zero, Color.White);
        _quad[0] = Vertex(rectangle.X, rectangle.Y, uv.X, uv.Y);
        _quad[1] = Vertex(rectangle.X + rectangle.Z, rectangle.Y, uv.Z, uv.Y);
        _quad[2] = Vertex(rectangle.X + rectangle.Z, rectangle.Y + rectangle.W, uv.Z, uv.W);
        _quad[3] = _quad[0]; _quad[4] = _quad[2];
        _quad[5] = Vertex(rectangle.X, rectangle.Y + rectangle.W, uv.X, uv.W);
    }
    private void Draw()
    {
        if (!_quadVisible) { return; }
        // EffectPass.Apply устанавливает собственные состояния sampler/rasterizer.
        var sampler0 = _device.SamplerStates[0]; var sampler1 = _device.SamplerStates[1];
        var rasterizer = _device.RasterizerState; var blend = _device.BlendState; var depth = _device.DepthStencilState;
        _layers.Effect.Apply();
        _device.SamplerStates[0] = sampler0; _device.SamplerStates[1] = sampler1;
        _device.RasterizerState = rasterizer; _device.BlendState = blend; _device.DepthStencilState = depth;
        _device.DrawUserPrimitives(PrimitiveType.TriangleList, _quad, 0, 2);
    }

    internal static bool ClipQuad(ref Num.Vector4 rectangle, ref Num.Vector4 uv, Num.Vector4? bounds)
    {
        if (rectangle.Z <= 0 || rectangle.W <= 0) { return false; }
        if (bounds is not { } clip) { return true; }
        var cropped = Intersection(rectangle, clip);
        if (cropped.Z <= 0 || cropped.W <= 0) { return false; }
        var size = new Num.Vector2(uv.Z - uv.X, uv.W - uv.Y);
        uv = new Num.Vector4(uv.X + (cropped.X - rectangle.X) / rectangle.Z * size.X,
            uv.Y + (cropped.Y - rectangle.Y) / rectangle.W * size.Y,
            uv.X + (cropped.X + cropped.Z - rectangle.X) / rectangle.Z * size.X,
            uv.Y + (cropped.Y + cropped.W - rectangle.Y) / rectangle.W * size.Y);
        rectangle = cropped;
        return true;
    }

    private static Num.Vector4 Intersection(Num.Vector4 a, Num.Vector4 b)
    {
        var x = Math.Max(a.X, b.X); var y = Math.Max(a.Y, b.Y);
        return new Num.Vector4(x, y, Math.Max(0, Math.Min(a.X + a.Z, b.X + b.Z) - x), Math.Max(0, Math.Min(a.Y + a.W, b.Y + b.W) - y));
    }
    // Весь UI на 50% контрастнее: RGB растягивается от среднего серого, альфа — в 1,5 раза плотнее.
    internal static uint BoostContrast(uint color)
    {
        var alpha = (color >> 24) & 255;
        alpha = Math.Min(255, alpha + alpha / 2);
        return (alpha << 24) | (Channel((color >> 16) & 255) << 16) | (Channel((color >> 8) & 255) << 8) | Channel(color & 255);

        static uint Channel(uint value) => (uint)Math.Clamp((int)MathF.Round(127.5f + (value - 127.5f) * 1.5f), 0, 255);
    }

    // Прямоугольник на весь экран — не элемент UI, а затемнение, фейд или фон. Их альфа точная:
    // фейд идёт в такт со звуком (GW10026260), а 0xC0 паузы не должен стать непрозрачным.
    internal static uint RectangleColor(Num.Vector4 rectangle, uint color) =>
        rectangle.X <= 0 && rectangle.Y <= 0 && rectangle.X + rectangle.Z >= 640 && rectangle.Y + rectangle.W >= 480
            ? color : BoostContrast(color);

    private static Vector4 ColorVector(uint color) => Vector(BoostContrast(color));

    private static Vector4 Vector(uint color) =>
        new(((color >> 16) & 255) / 255f, ((color >> 8) & 255) / 255f, (color & 255) / 255f, (color >> 24) / 255f);
}
