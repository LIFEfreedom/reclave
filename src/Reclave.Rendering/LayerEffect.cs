using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>
/// Position, normal, texel position (s, t in texels of the surface's reference texture), lightmap
/// UV (normalized in its page) and colour: the input of Content/Layer.fx.
/// </summary>
public readonly record struct LayerVertex : IVertexType
{
    public const int Size = 72;

    public static readonly VertexDeclaration VertexDeclaration = new(
        new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
        new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
        new VertexElement(24, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
        new VertexElement(32, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1),
        new VertexElement(40, VertexElementFormat.Color, VertexElementUsage.Color, 0),
        new VertexElement(44, VertexElementFormat.Color, VertexElementUsage.TextureCoordinate, 2),
        new VertexElement(48, VertexElementFormat.Vector3, VertexElementUsage.Tangent, 0),
        new VertexElement(60, VertexElementFormat.Vector3, VertexElementUsage.Binormal, 0));

    public readonly Vector3 Position;
    public readonly Vector3 Normal;
    public readonly Vector2 Texel;
    public readonly Vector2 Lightmap;
    public readonly Color Color;
    public readonly Color Specular;
    public readonly Vector3 Tangent;
    public readonly Vector3 Binormal;

    public LayerVertex(Vector3 position, Vector3 normal, Vector2 texel, Vector2 lightmap, Color color, Color? specular = null,
        Vector3 tangent = default, Vector3 binormal = default)
    {
        Position = position;
        Normal = normal;
        Texel = texel;
        Lightmap = lightmap;
        Color = color;
        Specular = specular ?? color;
        Tangent = tangent;
        Binormal = binormal;
    }

    VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;
}

/// <summary>How a texture unit gets and combines its texture.</summary>
public enum MaterialCoordinates { Texel, Environment2, Reflection }
public enum MaterialProgram { Layers, BumpEnvironment, Fresnel }
public readonly record struct TextureUnit(Texture2D Texture, Matrix Matrix, bool Generated, bool Decal,
    TextureCube? Cube = null, MaterialCoordinates Coordinates = MaterialCoordinates.Texel);

/// <summary>Typed access to the parameters of Content/Layer.fx.</summary>
public sealed class LayerEffect(Effect effect)
{
    private readonly EffectParameter _worldViewProjection = effect.Parameters["WorldViewProjection"];
    private readonly EffectParameter _eyePosition = effect.Parameters["EyePosition"];
    private readonly EffectParameter _reflectionTransform = effect.Parameters["ReflectionTransform"];
    private readonly EffectParameter _program = effect.Parameters["MaterialProgram"];
    private readonly EffectParameter _programParameters = effect.Parameters["ProgramParameters"];
    private readonly EffectParameter _normalization = effect.Parameters["NormalizationCube"];
    private readonly EffectParameter _cube0 = effect.Parameters["Cube0"];
    private readonly EffectParameter _cube1 = effect.Parameters["Cube1"];
    private readonly EffectParameter _cubeEnabled0 = effect.Parameters["CubeEnabled0"];
    private readonly EffectParameter _cubeEnabled1 = effect.Parameters["CubeEnabled1"];
    private readonly EffectParameter _matrix0 = effect.Parameters["TextureMatrix0"];
    private readonly EffectParameter _source0 = effect.Parameters["TextureSource0"];
    private readonly EffectParameter _environment0 = effect.Parameters["Environment0"];
    private readonly EffectParameter _texture0 = effect.Parameters["Texture0"];
    private readonly EffectParameter _matrix1 = effect.Parameters["TextureMatrix1"];
    private readonly EffectParameter _source1 = effect.Parameters["TextureSource1"];
    private readonly EffectParameter _environment1 = effect.Parameters["Environment1"];
    private readonly EffectParameter _texture1 = effect.Parameters["Texture1"];
    private readonly EffectParameter _unit1Enabled = effect.Parameters["Unit1Enabled"];
    private readonly EffectParameter _layerColor = effect.Parameters["LayerColor"];
    private readonly EffectParameter _lightmapEnabled = effect.Parameters["LightmapEnabled"];
    private readonly EffectParameter _lightmap = effect.Parameters["Lightmap"];
    private readonly EffectParameter _alphaReference = effect.Parameters["AlphaReference"];
    private readonly EffectParameter _alphaFunction = effect.Parameters["AlphaFunction"];
    private readonly EffectParameter _fogStart = effect.Parameters["FogStart"];
    private readonly EffectParameter _fogEnd = effect.Parameters["FogEnd"];
    private readonly EffectParameter _fogMaximum = effect.Parameters["FogMaximum"];
    private readonly EffectParameter _fogColor = effect.Parameters["FogColor"];
    private readonly EffectParameter _lightMode = effect.Parameters["LightMode"];
    private readonly EffectParameter _specular = effect.Parameters["SpecularColor"];
    private readonly EffectParameter _lightCount = effect.Parameters["LightCount"];
    private readonly EffectParameter _modelLightColor = effect.Parameters["ModelLightColor"];
    private readonly EffectParameter _modelLightDirection = effect.Parameters["ModelLightDirection"];
    private readonly EffectParameter _dynamicLightEnabled = effect.Parameters["DynamicLightEnabled"];
    private readonly EffectParameter _lightPositions = effect.Parameters["LightPositions"];
    private readonly EffectParameter _lightColors = effect.Parameters["LightColors"];
    private readonly EffectParameter _meshPosition0 = effect.Parameters["MeshLightPosition0"];
    private readonly EffectParameter _meshPosition1 = effect.Parameters["MeshLightPosition1"];
    private readonly EffectParameter _meshColor0 = effect.Parameters["MeshLightColor0"];
    private readonly EffectParameter _meshColor1 = effect.Parameters["MeshLightColor1"];
    // Lights 2…7 of the vertex pipeline (LightMode 3); 0 and 1 share the mesh-light slots.
    private readonly EffectParameter[] _vertexPositions = [.. Enumerable.Range(2, 6).Select(i => effect.Parameters[$"MeshLightPosition{i}"])];
    private readonly EffectParameter[] _vertexColors = [.. Enumerable.Range(2, 6).Select(i => effect.Parameters[$"MeshLightColor{i}"])];
    private readonly Vector4[] _positions = new Vector4[DynamicLights.Capacity];
    private readonly Vector4[] _colors = new Vector4[DynamicLights.Capacity];

    public int LightingMode { set => _lightMode.SetValue((float)value); }
    public bool DynamicLightEnabled { set => _dynamicLightEnabled.SetValue(value ? 1f : 0f); }
    public void SetModelLight(in Reclave.Formats.Worlds.BspLightSample light, Matrix inverse)
    {
        _modelLightColor.SetValue(new Vector3(light.Color.X, light.Color.Y, light.Color.Z));
        var direction = Vector3.TransformNormal(new Vector3(light.Direction.X, light.Direction.Y, light.Direction.Z), inverse);
        _modelLightDirection.SetValue(new Vector4(direction, light.Intensity));
    }
    public bool SpecularColor { set => _specular.SetValue(value ? 1f : 0f); }

    /// <summary>Позиции в пространстве вершин текущей модели, радиусы остаются мировыми.</summary>
    public void SetLights(ReadOnlySpan<FlickerLight> lights, Matrix inverse)
    {
        for (var i = 0; i < lights.Length; i++)
        {
            var light = lights[i];
            var p = light.Position;
            _positions[i] = new Vector4(Vector3.Transform(new Vector3(p.X, p.Y, p.Z), inverse), 1 / light.Radius);
            var c = light.Color;
            _colors[i] = new Vector4(c.X, c.Y, c.Z, 0);
        }
        _lightCount.SetValue((float)lights.Length);
        _lightPositions.SetValue(_positions);
        _lightColors.SetValue(_colors);
        _meshPosition0.SetValue(_positions[0]);
        _meshPosition1.SetValue(_positions[1]);
        _meshColor0.SetValue(_colors[0]);
        _meshColor1.SetValue(_colors[1]);
    }

    /// <summary>
    /// The vertex pipeline's lights of a BSP model drawn without lightmaps (<see cref="BspVertexLighting"/>,
    /// LightMode 3): point positions and parallel vectors into the vertices' space, the kind in w of the colour.
    /// </summary>
    public void SetVertexLights(ReadOnlySpan<VertexLight> lights, Matrix inverse)
    {
        Span<Vector4> positions = stackalloc Vector4[BspVertexLighting.DeviceLights];
        Span<Vector4> colors = stackalloc Vector4[BspVertexLighting.DeviceLights];
        var count = Math.Min(lights.Length, BspVertexLighting.DeviceLights);
        for (var i = 0; i < count; i++)
        {
            var light = lights[i];
            var vector = new Vector3(light.Vector.X, light.Vector.Y, light.Vector.Z);
            positions[i] = light.Kind == VertexLightKind.Point
                ? new Vector4(Vector3.Transform(vector, inverse), light.InverseRange)
                : new Vector4(Vector3.TransformNormal(vector, inverse), 0);
            colors[i] = new Vector4(light.Color.X, light.Color.Y, light.Color.Z, (float)light.Kind);
        }

        _lightCount.SetValue((float)count);
        _meshPosition0.SetValue(positions[0]);
        _meshPosition1.SetValue(positions[1]);
        _meshColor0.SetValue(colors[0]);
        _meshColor1.SetValue(colors[1]);
        for (var i = 0; i < _vertexPositions.Length; i++)
        {
            _vertexPositions[i].SetValue(positions[i + 2]);
            _vertexColors[i].SetValue(colors[i + 2]);
        }
    }

    public Matrix WorldViewProjection
    {
        set => _worldViewProjection.SetValue(value);
    }

    public Vector3 EyePosition
    {
        set => _eyePosition.SetValue(value);
    }

    public Matrix ReflectionTransform { set => _reflectionTransform.SetValue(value); }

    public void SetProgram(MaterialProgram program, Vector2 parameters, TextureCube? normalization)
    {
        _program.SetValue((float)program);
        _programParameters.SetValue(parameters);
        _normalization.SetValue(normalization);
        effect.GraphicsDevice.SamplerStates[6] = SamplerState.LinearClamp;
    }

    public Vector4 LayerColor
    {
        set => _layerColor.SetValue(value);
    }

    /// <summary>Порог alpha-test в диапазоне 0..1; ноль остаётся действующим порогом.</summary>
    public float AlphaReference
    {
        set => _alphaReference.SetValue(value);
    }

    public Reclave.Formats.Surfaces.CompareFunction AlphaFunction
    {
        set => _alphaFunction.SetValue((float)value);
    }

    public void SetUnits(TextureUnit unit0, TextureUnit? unit1)
    {
        // Прямые GUI/sky-проходы тоже используют SetUnits и не должны наследовать NV20 мира.
        _program.SetValue(0f);
        AlphaFunction = Reclave.Formats.Surfaces.CompareFunction.Always;
        _normalization.SetValue((TextureCube?)null);
        _texture0.SetValue(unit0.Texture);
        if (unit0.Texture.Tag is SamplerState sampler0) { effect.GraphicsDevice.SamplerStates[0] = sampler0; }
        _matrix0.SetValue(unit0.Matrix);
        _source0.SetValue(unit0.Coordinates != MaterialCoordinates.Texel ? (float)unit0.Coordinates : unit0.Generated ? 1f : 0f);
        _cubeEnabled0.SetValue(unit0.Cube is not null ? 1f : 0f);
        _cube0.SetValue(unit0.Cube);
        effect.GraphicsDevice.SamplerStates[4] = SamplerState.LinearClamp;
        _environment0.SetValue(unit0.Decal ? 1f : 0f);
        _unit1Enabled.SetValue(unit1 is null ? 0f : 1f);
        if (unit1 is { } second)
        {
            _texture1.SetValue(second.Texture);
            if (second.Texture.Tag is SamplerState sampler1) { effect.GraphicsDevice.SamplerStates[1] = sampler1; }
            _matrix1.SetValue(second.Matrix);
            _source1.SetValue(second.Coordinates != MaterialCoordinates.Texel ? (float)second.Coordinates : second.Generated ? 1f : 0f);
            _cubeEnabled1.SetValue(second.Cube is not null ? 1f : 0f);
            _cube1.SetValue(second.Cube);
            effect.GraphicsDevice.SamplerStates[5] = SamplerState.LinearClamp;
            _environment1.SetValue(second.Decal ? 1f : 0f);
        }
        else
        {
            _texture1.SetValue((Texture2D?)null);
            _cube1.SetValue((TextureCube?)null);
            _cubeEnabled1.SetValue(0f);
        }
    }

    /// <summary>Null draws the pass unlit and lets go of the page before (review V9, R9-5: a page
    /// freed with its level stayed bound to the effect).</summary>
    public void SetLightmap(Texture2D? page)
    {
        _lightmapEnabled.SetValue(page is null ? 0f : 1f);
        _lightmap.SetValue(page);
    }

    public void SetFog(float start, float end, float maximum, Vector3 color)
    {
        _fogStart.SetValue(start);
        _fogEnd.SetValue(end);
        _fogMaximum.SetValue(maximum);
        _fogColor.SetValue(color);
    }

    public void Apply() => effect.CurrentTechnique.Passes[0].Apply();
}
