// One render pass of a surface, the way the original fixed-function renderer (MXR.dll 100DCF30)
// drew it: up to two texture units combined by their texture environment (unit 0 = the pass's
// last layer, unit 1 = the grouped layer before it), the layer colour, the lightmap multiplied in
// for lit layers, alpha test, and linear depth fog. Blending, depth test and depth writes are
// render states set by the viewer.
#if OPENGL
    #define VS_SHADERMODEL vs_3_0
    #define PS_SHADERMODEL ps_3_0
#else
    #define VS_SHADERMODEL vs_4_0_level_9_3
    #define PS_SHADERMODEL ps_4_0_level_9_3
#endif

float4x4 WorldViewProjection;

// Where the camera is, in the space of the vertices (for generated environment coordinates).
float3 EyePosition;
float4x4 ReflectionTransform;
float MaterialProgram = 0;
float2 ProgramParameters;
float CubeEnabled0 = 0;
float CubeEnabled1 = 0;

// Per unit: uv' = [u v 0 1] x TextureMatrix (row vectors, like the engine's operators), where
// (u, v) is the vertex texel position (texture source 0) or generated from the reflection vector
// (source 1, the engine's GenEnv2). Environment 0 = modulate, 1 = decal.
float4x4 TextureMatrix0;
float TextureSource0 = 0;
float Environment0 = 0;

float4x4 TextureMatrix1;
float TextureSource1 = 0;
float Environment1 = 0;
float Unit1Enabled = 0;

float4 LayerColor = float4(1, 1, 1, 1);
float LightmapEnabled = 0;
float LightMode = 0;
float LightCount = 0;
float DynamicLightEnabled = 1;
float3 ModelLightColor;
float4 ModelLightDirection;
float SpecularColor = 0;
float4 LightPositions[32];
float4 LightColors[32];
// MGCB/OpenGL неверно упаковывает массивы VS рядом с матрицей: два источника заданы отдельно.
float4 MeshLightPosition0;
float4 MeshLightPosition1;
float4 MeshLightColor0;
float4 MeshLightColor1;
// LightMode 3 (BSP без лайтмапов, MXR1006B690 → RndrD3D8 vp.xrg): до восьми источников конвейера,
// 0 и 1 — в слотах выше; вид источника — в w цвета (0 точечный, 2 параллельный, 3 рассеянный).
float4 MeshLightPosition2;
float4 MeshLightPosition3;
float4 MeshLightPosition4;
float4 MeshLightPosition5;
float4 MeshLightPosition6;
float4 MeshLightPosition7;
float4 MeshLightColor2;
float4 MeshLightColor3;
float4 MeshLightColor4;
float4 MeshLightColor5;
float4 MeshLightColor6;
float4 MeshLightColor7;

// Нормализованный байтовый порог; тест отключает AlphaFunction=Always, а не нулевой порог.
float AlphaReference = 0;
float AlphaFunction = 8;

float FogStart = 0;
float FogEnd = 1;
float FogMaximum = 0;
float3 FogColor = float3(0, 0, 0);

texture Texture0;
sampler2D Sampler0 : register(s0) = sampler_state { Texture = <Texture0>; };

texture Texture1;
sampler2D Sampler1 : register(s1) = sampler_state { Texture = <Texture1>; };

texture Lightmap;
sampler2D LightmapSampler : register(s2) = sampler_state { Texture = <Lightmap>; };

textureCUBE Cube0;
samplerCUBE CubeSampler0 : register(s4) = sampler_state { Texture = <Cube0>; };
textureCUBE Cube1;
samplerCUBE CubeSampler1 : register(s5) = sampler_state { Texture = <Cube1>; };
textureCUBE NormalizationCube;
samplerCUBE NormalizationSampler : register(s6) = sampler_state { Texture = <NormalizationCube>; };

struct VertexInput
{
    float4 Position : POSITION0;
    float3 Normal : NORMAL0;
    float2 Texel : TEXCOORD0;
    float2 Lightmap : TEXCOORD1;
    float4 Color : COLOR0;
    float4 Specular : TEXCOORD2;
    float3 Tangent : TANGENT0;
    float3 Binormal : BINORMAL0;
};

struct VertexOutput
{
    float4 Position : POSITION0;
    float3 Uv0 : TEXCOORD0;
    float3 Uv1 : TEXCOORD1;
    float2 Lightmap : TEXCOORD2;
    float4 Color : COLOR0;
    float Fog : TEXCOORD3;
    float3 WorldPosition : TEXCOORD4;
    float4 Normal : TEXCOORD5;
    float4 Tangent : TEXCOORD6;
    float4 Binormal : TEXCOORD7;
    // LightMode 3: свет вершинного конвейера, который пиксельный шейдер умножает после слоёв.
    float3 Light : COLOR1;
};

// MXR.dll 100E4B70: a sphere-like map from the reflected view vector.
float2 GenEnv2(float3 position, float3 normal)
{
    float3 r = normalize(reflect(position - EyePosition, normal));
    float a = (r.x + r.y) * 0.70710678;
    float b = r.z;
    float d = (1 - abs((r.x - r.y) * 0.70710678)) * 0.5;
    if (abs(a) <= abs(b))
    {
        return float2(0.5 + d * a / max(abs(b), 0.0001), 0.5 - sign(b) * d);
    }

    return float2(0.5 + sign(a) * d, 0.5 - d * b / max(abs(a), 0.0001));
}

float3 UnitUv(float3 position, float3 normal, float2 texel, float2 generated, float source, float4x4 m)
{
    if (source > 1.5 && source < 2.5)
    {
        float3 r = reflect(position - EyePosition, normal);
        r = mul(float4(r, 0), ReflectionTransform).xyz;
        return mul(float4(r, 1), m).xyz;
    }
    float2 uv = source > 0.5 ? generated : texel;
    return mul(float4(uv, 0, 1), m).xyz;
}

float3 MeshLight(float3 position, float3 normal, float4 source, float3 color)
{
    float3 delta = source.xyz - position;
    float distance = length(delta);
    return color * max(0, dot(normal, delta / max(distance, 0.000001)))
        * max(0, 1 - distance * source.w);
}

// vp.xrg: точечный c·max(0, N·L̂·max(0, 1 − d/r)), параллельный c·(N·D) без своего зажима, рассеянный c.
float3 PipelineLight(float3 position, float3 normal, float4 source, float4 color, float index)
{
    if (index >= LightCount) return float3(0, 0, 0);
    if (color.w < 0.5)
    {
        if (DynamicLightEnabled < 0.5) return float3(0, 0, 0);
        float3 delta = source.xyz - position;
        float distance = length(delta);
        return color.rgb * max(0, dot(normal, delta / max(distance, 0.000001)) * max(0, 1 - distance * source.w));
    }
    if (color.w < 2.5) return color.rgb * dot(normal, source.xyz);
    return color.rgb;
}

VertexOutput LayerVS(VertexInput input)
{
    VertexOutput output;
    output.Position = mul(input.Position, WorldViewProjection);
    float2 generated = GenEnv2(input.Position.xyz, input.Normal);
    output.Uv0 = UnitUv(input.Position.xyz, input.Normal, input.Texel, generated, TextureSource0, TextureMatrix0);
    output.Uv1 = UnitUv(input.Position.xyz, input.Normal, input.Texel, generated, TextureSource1, TextureMatrix1);
    output.Lightmap = input.Lightmap;
    output.Color = (SpecularColor > 0.5 ? input.Specular : input.Color) * LayerColor;
    output.WorldPosition = input.Position.xyz;
    float3 eye = EyePosition - input.Position.xyz;
    output.Normal = float4(input.Normal, dot(input.Normal, eye));
    output.Tangent = float4(input.Tangent, dot(input.Tangent, eye));
    output.Binormal = float4(input.Binormal, dot(input.Binormal, eye));
    output.Light = float3(1, 1, 1);
    if (LightMode > 2.5)
    {
        float3 p = input.Position.xyz;
        float3 n = input.Normal;
        float3 lighting = PipelineLight(p, n, MeshLightPosition0, MeshLightColor0, 0)
            + PipelineLight(p, n, MeshLightPosition1, MeshLightColor1, 1)
            + PipelineLight(p, n, MeshLightPosition2, MeshLightColor2, 2)
            + PipelineLight(p, n, MeshLightPosition3, MeshLightColor3, 3)
            + PipelineLight(p, n, MeshLightPosition4, MeshLightColor4, 4)
            + PipelineLight(p, n, MeshLightPosition5, MeshLightColor5, 5)
            + PipelineLight(p, n, MeshLightPosition6, MeshLightColor6, 6)
            + PipelineLight(p, n, MeshLightPosition7, MeshLightColor7, 7);
        // Ремейк (отступление 49): в оригинале свет — цвет вершины, и слой decal поверх (створка
        // выбитой двери Iellon_Dungeon) его стирает; здесь свет умножается после слоёв, как лайтмап.
        output.Color.rgb = input.Color.rgb * LayerColor.rgb;
        output.Light = saturate(lighting);
    }
    else if (LightMode > 1.5)
    {
        // MXR100DB510/100E6500: type4 = Color * max(0, N.dot(D) + intensity) * 512.
        float3 lighting = ModelLightColor * max(0, dot(input.Normal, ModelLightDirection.xyz) + ModelLightDirection.w) * (512.0 / 255.0);
        if (DynamicLightEnabled > 0.5 && LightCount > 0.5) lighting += MeshLight(input.Position.xyz, input.Normal, MeshLightPosition0, MeshLightColor0.rgb) * (256.0 / 255.0);
        if (DynamicLightEnabled > 0.5 && LightCount > 1.5) lighting += MeshLight(input.Position.xyz, input.Normal, MeshLightPosition1, MeshLightColor1.rgb) * (256.0 / 255.0);
        output.Color.rgb = input.Color.rgb * saturate(lighting) * LayerColor.rgb;
    }
    output.Fog = saturate((output.Position.w - FogStart) / max(FogEnd - FogStart, 0.001)) * FogMaximum;
    return output;
}

float4 Combine(float4 previous, float4 texel, float environment)
{
    if (environment > 0.5)
    {
        // Decal: the texture over the previous colour by the texture's alpha; alpha stays.
        return float4(lerp(previous.rgb, texel.rgb, texel.a), previous.a);
    }

    return previous * texel;
}

float4 LayerPS(VertexOutput input) : COLOR0
{
    float4 texel0 = CubeEnabled0 > 0.5 ? texCUBE(CubeSampler0, input.Uv0) : tex2D(Sampler0, input.Uv0.xy);
    float4 color = Combine(input.Color, texel0, Environment0);
    if (MaterialProgram > 0.5)
    {
        float3 tangent = input.Tangent.xyz;
        float3 binormal = input.Binormal.xyz;
        bool hasTangents = dot(tangent, tangent) >= 0.000001 && dot(binormal, binormal) >= 0.000001;
        // Для плоских BSP/XMD касательные следуют исходным координатам текстуры.
        if (!hasTangents)
        {
            float3 px = ddx(input.WorldPosition), py = ddy(input.WorldPosition);
            float2 tx = ddx(input.Uv0.xy), ty = ddy(input.Uv0.xy);
            float determinant = tx.x * ty.y - tx.y * ty.x;
            float signD = determinant < 0 ? -1 : 1;
            tangent = normalize((py * tx.x - px * ty.x) * signD);
            binormal = normalize((px * ty.y - py * tx.y) * signD);
        }
        float3 bump = texel0.rgb * 2 - 1;
        float3 eye = EyePosition - input.WorldPosition;
        if (MaterialProgram < 1.5)
        {
            // MXR1002C440/vp.xrg: столбцы normal, binormal, tangent; сила затрагивает последние два.
            float3 n = input.Normal.xyz * bump.x + (binormal * bump.y + tangent * bump.z) * ProgramParameters.x;
            float3 r = 2 * dot(n, eye) / max(dot(n, n), 0.000000000001) * n - eye;
            r = mul(float4(r, 0), ReflectionTransform).xyz;
            color = float4(texCUBE(CubeSampler1, r).rgb * input.Color.rgb, input.Color.a);
        }
        else
        {
            // Fresnel.pp: исходная 32x32 normalization cube сохраняет точность и перестановку BGR.
            float3 ray = hasTangents ? float3(input.Tangent.w, input.Binormal.w, input.Normal.w)
                : float3(dot(tangent, eye), dot(binormal, eye), dot(input.Normal.xyz, eye));
            float3 normalized = texCUBE(NormalizationSampler, ray).rgb - 0.5;
            float value = dot(bump, normalized);
            color = float4(value, value, value, saturate(1 - 2 * (value * ProgramParameters.x + ProgramParameters.y)));
        }
    }
    else if (Unit1Enabled > 0.5)
    {
        float4 texel1 = CubeEnabled1 > 0.5 ? texCUBE(CubeSampler1, input.Uv1) : tex2D(Sampler1, input.Uv1.xy);
        color = Combine(color, texel1, Environment1);
    }

    // CRC/D3D8: 1..8 = Never, Less, Equal, LessEqual, Greater, NotEqual, GreaterEqual, Always.
    // Нулевой/неизвестный код переводится backend-ом в LessEqual (10025510).
    bool alphaPass = AlphaFunction == 8 ||
        (AlphaFunction == 1 ? false :
        AlphaFunction == 2 ? color.a < AlphaReference :
        AlphaFunction == 3 ? color.a == AlphaReference :
        AlphaFunction == 5 ? color.a > AlphaReference :
        AlphaFunction == 6 ? color.a != AlphaReference :
        AlphaFunction == 7 ? color.a >= AlphaReference : color.a <= AlphaReference);
    clip(alphaPass ? 1 : -1);
    if (LightMode > 0.5 && LightMode < 1.5)
    {
        float3 lighting = LightmapEnabled > 0.5 ? tex2D(LightmapSampler, input.Lightmap).rgb : float3(1, 1, 1);
        float3 normal = normalize(input.Normal.xyz);
        for (int i = 0; i < 32; i++)
        {
            if (i >= LightCount) break;
            float3 delta = LightPositions[i].xyz - input.WorldPosition;
            float squared = dot(delta, delta);
            float scaled = squared * LightPositions[i].w * LightPositions[i].w;
            if (scaled >= 1) continue;
            float cosine = max(0, dot(normal, delta / sqrt(max(squared, 0.000000000001))));
            lighting += saturate(2 * cosine * exp(-5.75 * scaled) * LightColors[i].rgb);
        }
        color.rgb *= saturate(lighting);
    }
    else if (LightmapEnabled > 0.5)
    {
        color.rgb *= tex2D(LightmapSampler, input.Lightmap).rgb;
    }

    // LightMode 3 (отступление 49): свет после слоёв. Fresnel цвет вершины не берёт — и свет тоже.
    if (LightMode > 2.5 && MaterialProgram < 1.5)
    {
        color.rgb *= input.Light;
    }

    color.rgb = lerp(color.rgb, FogColor, input.Fog);
    return color;
}

technique Layer
{
    pass P0
    {
        VertexShader = compile VS_SHADERMODEL LayerVS();
        PixelShader = compile PS_SHADERMODEL LayerPS();
    }
};

// RndrD3D8 100259B0: таблица гаммы применяется после всех проходов кадра.
float4x4 DisplayProjection;
texture DisplayRamp;
sampler2D DisplayRampSampler : register(s3) = sampler_state
{
    Texture = <DisplayRamp>;
    MinFilter = Point;
    MagFilter = Point;
    MipFilter = Point;
    AddressU = Clamp;
    AddressV = Clamp;
};

struct DisplayVertex
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 Uv : TEXCOORD0;
};

DisplayVertex DisplayVS(DisplayVertex input)
{
    input.Position = mul(input.Position, DisplayProjection);
    return input;
}

float4 DisplayPS(DisplayVertex input) : COLOR0
{
    float4 color = tex2D(Sampler0, input.Uv);
    float3 index = (floor(saturate(color.rgb) * 255 + 0.5) + 0.5) / 256;
    return float4(tex2D(DisplayRampSampler, float2(index.r, 0.5)).r,
        tex2D(DisplayRampSampler, float2(index.g, 0.5)).r,
        tex2D(DisplayRampSampler, float2(index.b, 0.5)).r, color.a);
}

technique DisplayGamma
{
    pass P0
    {
        VertexShader = compile VS_SHADERMODEL DisplayVS();
        PixelShader = compile PS_SHADERMODEL DisplayPS();
    }
};
