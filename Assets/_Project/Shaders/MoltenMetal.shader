// Cartoon molten metal (Castle Forge level, ART-16). Opaque and self-lit: dark cooling crust plates that drift with
// the flow, glowing cracks between them, a hot core that pulses. World space (no UVs needed): the metal flows along
// _FlowDirection (x, z). Bright values go over 1 so the Bloom of the level's volume makes it glow.
Shader "OverSmithed/MoltenMetal"
{
    Properties
    {
        _HotColor ("Hot color (cracks)", Color) = (1.0, 0.78, 0.28, 1)
        _MidColor ("Glow color", Color) = (1.0, 0.36, 0.06, 1)
        _CrustColor ("Crust color", Color) = (0.32, 0.07, 0.03, 1)
        _Intensity ("Glow intensity", Float) = 2.2
        _CellSize ("Crust plate size (m)", Float) = 0.55
        _CrackWidth ("Crack width", Range(0.01, 0.5)) = 0.16
        _CrustAmount ("Crust amount", Range(0, 1)) = 0.55
        _FlowDirection ("Flow direction (x, z)", Vector) = (0, 0, -1, 0)
        _FlowSpeed ("Flow speed (m/s)", Float) = 0.35
        _PulseSpeed ("Pulse speed", Float) = 1.3
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _HotColor;
            half4 _MidColor;
            half4 _CrustColor;
            float _Intensity;
            float _CellSize;
            float _CrackWidth;
            float _CrustAmount;
            float4 _FlowDirection;
            float _FlowSpeed;
            float _PulseSpeed;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float fogFactor : TEXCOORD1;
            };

            float2 Hash2(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return frac(sin(p) * 43758.5453);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash2(i).x;
                float b = Hash2(i + float2(1, 0)).x;
                float c = Hash2(i + float2(0, 1)).x;
                float d = Hash2(i + float2(1, 1)).x;
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // x = distance to the nearest cell edge, y = random value of the cell.
            float2 Cells(float2 p, float time)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                float best = 8.0;
                float second = 8.0;
                float id = 0.0;
                for (int y = -1; y <= 1; y++)
                {
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 offset = float2(x, y);
                        float2 h = Hash2(cell + offset);
                        float2 center = offset + 0.5 + 0.35 * sin(time * 0.6 + 6.2831 * h);
                        float d = length(center - f);
                        if (d < best)
                        {
                            second = best;
                            best = d;
                            id = h.x;
                        }
                        else if (d < second)
                        {
                            second = d;
                        }
                    }
                }
                return float2(second - best, id);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float time = _Time.y;
                float2 flow = normalize(_FlowDirection.xz + 1e-5) * _FlowSpeed * time;
                float2 p = input.positionWS.xz - flow;
                // A slow wobble so the plates do not slide like a texture.
                p += float2(Noise(p * 0.7 + time * 0.15), Noise(p * 0.7 - time * 0.12)) * 0.35;

                float2 cells = Cells(p / _CellSize, time);
                float crack = 1.0 - smoothstep(0.0, _CrackWidth, cells.x);
                // Most plates are a dark cooling crust; the others stay liquid and glow.
                float plate = step(1.0 - _CrustAmount, frac(cells.y * 7.13));
                float crustMask = plate * smoothstep(_CrackWidth, _CrackWidth + 0.1, cells.x);

                float pulse = 0.85 + 0.15 * sin(time * _PulseSpeed + Noise(p * 0.5) * 6.0);
                float heat = Noise(p * 1.7 + time * 0.2);

                half3 glow = lerp(_MidColor.rgb, _HotColor.rgb, heat * 0.7) * _Intensity * pulse;
                // The crust is warmer near its edges and has faint warm spots.
                float edge = 1.0 - smoothstep(_CrackWidth + 0.02, _CrackWidth + 0.22, cells.x);
                half3 crust = lerp(_CrustColor.rgb, _MidColor.rgb * 0.9, edge * 0.55 + heat * 0.12);
                half3 color = lerp(glow, crust, crustMask);
                color = lerp(color, _HotColor.rgb * _Intensity * 1.25, crack);

                color = MixFog(color, input.fogFactor);
                return half4(color, 1);
            }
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

            float4 DepthVert(float4 positionOS : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(positionOS.xyz);
            }

            half DepthFrag() : SV_Target
            {
                return 0;
            }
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

            struct NormalsVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            NormalsVaryings NormalsVert(float4 positionOS : POSITION, float3 normalOS : NORMAL)
            {
                NormalsVaryings output;
                output.positionCS = TransformObjectToHClip(positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(normalOS);
                return output;
            }

            half4 NormalsFrag(NormalsVaryings input) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(input.normalWS), 0);
            }
            ENDHLSL
        }
    }
}
