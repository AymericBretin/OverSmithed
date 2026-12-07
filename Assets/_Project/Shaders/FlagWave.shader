// Cloth of a flag waving in the wind (world map "level done" flag, polish #157). Matte like the rest of the game.
// The mesh lies in its object space with the pole side at x = 0 and the free end at x = _Length (FlagClothMesh):
// the wave travels from the pole to the free end and grows with the distance from the pole, so the pole edge stays
// still. Each flag gets its own phase from its world position. The cloth mesh is a thin closed slab (front, back
// and edge faces): every vertex moves the same way, so the thickness stays; front / back faces get the bent normal,
// edge faces keep theirs. A trim band runs along the top, bottom and free edges (UV 0..1 over the cloth).
Shader "OverSmithed/FlagWave"
{
    Properties
    {
        _BaseColor ("Cloth", Color) = (0.96, 0.74, 0.2, 1)
        _TrimColor ("Trim", Color) = (0.78, 0.35, 0.16, 1)
        _TrimWidth ("Trim width (UV)", Range(0, 0.3)) = 0.1
        _Length ("Cloth length (m, object space)", Float) = 1
        _Amplitude ("Wave height (m at the free end)", Float) = 0.12
        _WaveLength ("Wave length (m)", Float) = 0.9
        _Speed ("Wave speed", Float) = 4.5
        _Droop ("Droop at the free end (m)", Float) = 0.04
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull Back

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _TrimColor;
            half _TrimWidth;
            float _Length;
            float _Amplitude;
            float _WaveLength;
            float _Speed;
            float _Droop;
        CBUFFER_END

        // Bends the cloth (object space) and gives the bent normal (front / back faces; edge faces keep theirs).
        void Wave(inout float3 positionOS, float3 meshNormal, out float3 normalOS)
        {
            float3 origin = TransformObjectToWorld(float3(0, 0, 0));
            float phase = dot(origin, float3(1.7, 0.0, 2.3));
            float x = max(positionOS.x, 0.0);
            float w = saturate(x / max(_Length, 0.001));
            float k = 6.2831853 / max(_WaveLength, 0.01);
            float t = _Time.y * _Speed + phase;
            // Main wave + a smaller faster one, so it never looks like a plain sine.
            float a = x * k - t;
            float b = x * k * 1.9 - t * 1.6 + positionOS.y * 2.0;
            float z = (sin(a) + 0.3 * sin(b)) * _Amplitude * w;
            float dzdx = (cos(a) * k + 0.3 * cos(b) * k * 1.9) * _Amplitude * w
                         + (sin(a) + 0.3 * sin(b)) * _Amplitude / max(_Length, 0.001);
            positionOS.z += z;
            positionOS.y -= _Droop * w * w;
            positionOS.x -= abs(z) * 0.15; // the cloth gets a bit shorter where it bends
            float3 bent = normalize(float3(-dzdx, 0, 1));
            normalOS = abs(meshNormal.z) > 0.5 ? bent * sign(meshNormal.z) : meshNormal;
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float fogFactor : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 position = input.positionOS.xyz;
                float3 normal;
                Wave(position, input.normalOS, normal);
                VertexPositionInputs p = GetVertexPositionInputs(position);
                output.positionCS = p.positionCS;
                output.positionWS = p.positionWS;
                output.normalWS = TransformObjectToWorldNormal(normal);
                output.uv = input.uv;
                output.fogFactor = ComputeFogFactor(p.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalWS);
                float edge = min(min(input.uv.y, 1.0 - input.uv.y), 1.0 - input.uv.x);
                half3 albedo = edge < _TrimWidth ? _TrimColor.rgb : _BaseColor.rgb;

                // Matte light: sun (with shadows) + ambient. Thin cloth: a little light comes through from behind.
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light sun = GetMainLight(shadowCoord);
                float ndl = dot(n, sun.direction);
                half3 direct = sun.color * (saturate(ndl) + saturate(-ndl) * 0.35) * sun.shadowAttenuation;
                half3 color = albedo * (SampleSH(n) + direct);
                color = MixFog(color, input.fogFactor);
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            float4 ShadowVert(float4 positionOS : POSITION, float3 meshNormal : NORMAL) : SV_POSITION
            {
                float3 position = positionOS.xyz;
                float3 normal;
                Wave(position, meshNormal, normal);
                float3 positionWS = TransformObjectToWorld(position);
                float3 normalWS = TransformObjectToWorldNormal(normal);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDirection = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirection = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirection));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return positionCS;
            }

            half4 ShadowFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            float4 DepthVert(float4 positionOS : POSITION, float3 meshNormal : NORMAL) : SV_POSITION
            {
                float3 position = positionOS.xyz;
                float3 normal;
                Wave(position, meshNormal, normal);
                return TransformObjectToHClip(position);
            }

            half DepthFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex NormalsVert
            #pragma fragment NormalsFrag

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            Varyings NormalsVert(float4 positionOS : POSITION, float3 meshNormal : NORMAL)
            {
                Varyings output;
                float3 position = positionOS.xyz;
                float3 normal;
                Wave(position, meshNormal, normal);
                output.positionCS = TransformObjectToHClip(position);
                output.normalWS = TransformObjectToWorldNormal(normal);
                return output;
            }

            half4 NormalsFrag(Varyings input) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }
}
