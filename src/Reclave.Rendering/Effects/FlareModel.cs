using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;
using Microsoft.Xna.Framework.Graphics;
using Xna = Microsoft.Xna.Framework;

namespace Reclave.Rendering;

/// <summary>MXR100720F0: экранный блик с проверкой глубины; не мировой Sprite.</summary>
public sealed class FlareModel : ProceduralModel
{
    private IProceduralMaterials? _materials;
    private SurfaceMaterial? _material;
    public string Texture { get; private set; } = "EFFECTS_FLARE01";
    public override float BoundRadius(in ModelAnimation animation) => 32;

    protected override void OnCreate(string parameters)
    {
        var comma = parameters.IndexOf(',', StringComparison.Ordinal);
        var texture = comma < 0 ? parameters : parameters[..comma];
        if (texture.Length > 0) { Texture = texture; }
        AddTexture(Texture);
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Texture(Texture, RasterMode.AlphaAdd);
        }
        if (_material is not null) { frame.Flares.Add(new FlareRequest(_material, matrix.Translation, animation, frame.Geometry.Tint.W)); }
    }

    // MXR100E1830: исходная ширина в координатах экрана, затухание по глубине и дальности.
    internal static bool Project(Vector3 position, in ModelAnimation animation, in FrameView view, in Viewport viewport, out FlareQuad quad)
    {
        quad = default;
        var camera = view.WorldToCamera(position);
        var depth = -camera.Z;
        var near = view.Projection.M43 / view.Projection.M33;
        if (!float.IsFinite(depth) || depth < near || depth > view.Far) { return false; }
        var inverseRange = animation.Anim1 == 0 ? 0 : (float)(1d / animation.Anim1);
        var fade = (float)(1 - (depth * (double)inverseRange));
        if (fade < 0 || !double.IsFinite(fade)) { return false; }
        var clip = Xna.Vector4.Transform(new Xna.Vector4(camera.X, camera.Y, camera.Z, 1), view.Projection);
        if (clip.W == 0 || !float.IsFinite(clip.W)) { return false; }
        var relative = new Xna.Vector2(clip.X / clip.W * viewport.Width * .5f, -clip.Y / clip.W * viewport.Height * .5f);
        var center = new Xna.Vector2(viewport.X + (viewport.Width / 2), viewport.Y + (viewport.Height / 2)) + relative;
        var half = animation.Anim0 * (viewport.Width / 1280f);
        // MXR100E1830: float-результат, затем FISTP в обычном режиме nearest/even.
        var color = (animation.Colors0 & 0xFFFFFF) | ((uint)unchecked((int)MathF.Round((animation.Colors0 >> 24) * fade)) << 24);
        quad = new FlareQuad(center, relative, half, depth, (int)animation.Colors1, color);
        return true;
    }

    internal static uint OccludedColor(uint color, int visible, int samples)
    {
        // MXR100E13D0 сохраняет долю и произведение в float перед FISTP.
        var fraction = (float)(visible / (double)samples);
        return (color & 0xFFFFFF) | ((uint)MathF.Round((color >> 24) * fraction) << 24);
    }
}

internal readonly record struct FlareRequest(SurfaceMaterial Material, Vector3 Position, ModelAnimation Animation, float Alpha);
internal readonly record struct FlareQuad(Xna.Vector2 Center, Xna.Vector2 Relative, float HalfSize, float Depth, float DepthOffset, uint Color);
