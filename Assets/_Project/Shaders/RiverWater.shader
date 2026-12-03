// Cartoon river water (Forest level, ART-14). Put it on a ribbon mesh: UV x = across the river (0..1),
// UV y = along the flow (meters; the texture flows toward +y). UV2 x = foam amount (0..1, waterfalls).
// Transparent: the color comes from the water depth (camera depth texture), with white foam where the water
// touches rocks and banks, light streaks that flow, and a few sparkles. Matte: no reflection, no shine.
Shader "OverSmithed/RiverWater"
{
    Properties
    {
        _ShallowColor ("Shallow color", Color) = (0.36, 0.78, 0.74, 0.55)
        _DeepColor ("Deep color", Color) = (0.07, 0.36, 0.45, 0.95)
        _DepthRange ("Depth for the deep color (m)", Float) = 0.9
        _FoamColor ("Foam color", Color) = (0.93, 0.98, 0.97, 1)
        _FoamDistance ("Foam along edges (m)", Float) = 0.22
        _FlowSpeed ("Flow speed (UV/s)", Float) = 0.9
        _StreakScale ("Streak size", Vector) = (5, 0.7, 0, 0)
        _StreakAmount ("Streaks", Range(0, 1)) = 0.35
        _SparkleAmount ("Sparkles", Range(0, 1)) = 0.6
        _Refraction ("Refraction", Range(0, 0.05)) = 0.012
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                float _DepthRange;
                half4 _FoamColor;
                float _FoamDistance;
                float _FlowSpeed;
                float4 _StreakScale;
                float _StreakAmount;
                float _SparkleAmount;
                float _Refraction;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float foam : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                float3 normalWS : TEXCOORD3;
                float4 screenPos : TEXCOORD4;
                float fogFactor : TEXCOORD5;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.foam = input.uv2.x;
                output.screenPos = ComputeScreenPos(positions.positionCS);
                output.fogFactor = ComputeFogFactor(positions.positionCS.z);
                return output;
            }

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash(i);
                float b = Hash(i + float2(1, 0));
                float c = Hash(i + float2(0, 1));
                float d = Hash(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float t = _Time.y * _FlowSpeed;
                float2 uv = input.uv;

                // Two noise layers flowing at different speeds: streaks and wobble.
                float2 flowA = float2(uv.x * _StreakScale.x, uv.y * _StreakScale.y - t);
                float2 flowB = float2(uv.x * _StreakScale.x * 1.7 + 3.1, uv.y * _StreakScale.y * 1.6 - t * 1.35);
                float n1 = Noise(flowA);
                float n2 = Noise(flowB);
                float wobble = (n1 + n2) - 1.0;

                // Depth of water under this pixel, from the camera depth texture.
                float2 screenUV = input.screenPos.xy / input.screenPos.w;
                float surfaceEye = input.screenPos.w;
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float viewDepth = max(0.0, sceneEye - surfaceEye);
                float3 viewDir = normalize(GetCameraPositionWS() - input.positionWS);
                float waterDepth = viewDepth * saturate(abs(viewDir.y) + 0.15);

                // Refraction: only bend toward pixels that are really under the water.
                float2 bentUV = screenUV + float2(wobble, wobble * 0.6) * _Refraction * saturate(waterDepth * 3.0);
                float bentEye = LinearEyeDepth(SampleSceneDepth(bentUV), _ZBufferParams);
                if (bentEye < surfaceEye)
                {
                    bentUV = screenUV;
                }
                half3 below = SampleSceneColor(bentUV);

                float deep = saturate(waterDepth / _DepthRange);
                deep = 1.0 - (1.0 - deep) * (1.0 - deep);
                half4 water = lerp(_ShallowColor, _DeepColor, deep);

                // Light (matte): sun with shadows + ambient.
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light sun = GetMainLight(shadowCoord);
                float3 normal = normalize(input.normalWS);
                half lit = saturate(dot(normal, sun.direction)) * sun.shadowAttenuation;
                half3 light = SampleSH(normal) + sun.color * lit * 0.8;

                half3 color = lerp(below, water.rgb * light, water.a);

                // Streaks that flow with the water.
                float streak = smoothstep(0.62, 0.78, n1 * 0.65 + n2 * 0.45);
                color = lerp(color, _FoamColor.rgb * light, streak * _StreakAmount);

                // Foam where the water touches something (banks, rocks, items) and on waterfalls.
                float edge = 1.0 - saturate(waterDepth / max(_FoamDistance, 0.001));
                // Only on flat water: a waterfall has little water under it, but must not turn all white.
                float flat = saturate(normal.y * 3.0 - 2.0);
                float edgeFoam = smoothstep(0.35, 0.55, edge + (n2 - 0.5) * 0.5) * flat;
                float fallFoam = smoothstep(0.42, 0.72, input.foam * (0.35 + n1 * 1.3));
                float foam = saturate(edgeFoam + fallFoam);
                color = lerp(color, _FoamColor.rgb * max(light, 0.85), foam);

                // Sparkles: small bright dots that flow and blink.
                float2 cell = float2(uv.x * 9.0, uv.y * 3.0 - t * 0.8);
                float2 id = floor(cell);
                float rnd = Hash(id);
                float2 local = frac(cell) - 0.5 - (float2(Hash(id + 7.1), Hash(id + 3.3)) - 0.5) * 0.6;
                float blink = saturate(sin(_Time.y * 3.0 + rnd * 40.0));
                float sparkle = step(0.86, rnd) * smoothstep(0.09, 0.0, length(local * float2(1.0, 2.2))) * blink;
                color += sparkle * _SparkleAmount * sun.shadowAttenuation;

                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
