// Cartoon crystal for decor (Floating Islands): see-through, lit by the sun on each facet, a soft inner glow of its own
// colour that is stronger at the edges (fresnel) and toward the tips, with a slow pulse. No shadows cast.
// Object space Y = along the shards (base at 0, tips up), like the generated quartz meshes.
Shader "OverSmithed/Crystal"
{
    Properties
    {
        _Color ("Color", Color) = (0.62, 0.86, 0.95, 1)
        _DeepColor ("Base color (bottom)", Color) = (0.3, 0.5, 0.85, 1)
        _GlowColor ("Glow color", Color) = (0.45, 0.85, 1, 1)
        _Glow ("Glow strength", Range(0, 3)) = 0.7
        _EdgeGlow ("Edge glow", Range(0, 3)) = 1.2
        _EdgePower ("Edge sharpness", Range(0.5, 8)) = 2.5
        _Opacity ("Opacity", Range(0, 1)) = 0.72
        _TipHeight ("Height of the tips (object units)", Float) = 1
        _PulseSpeed ("Pulse speed", Float) = 1.2
        _PulseAmount ("Pulse amount", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half4 _DeepColor;
            half4 _GlowColor;
            half _Glow;
            half _EdgeGlow;
            half _EdgePower;
            half _Opacity;
            float _TipHeight;
            float _PulseSpeed;
            half _PulseAmount;
        CBUFFER_END
        ENDHLSL

        // Back faces first (the far side seen through the crystal), then front faces.
        Pass
        {
            Name "CrystalBack"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Front

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragBack
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "CrystalCommon.hlsl"

            half4 FragBack(Varyings input) : SV_Target
            {
                half height = saturate(input.heightOS / max(_TipHeight, 0.01));
                half3 color = lerp(_DeepColor.rgb, _Color.rgb, height) * 0.55 + _GlowColor.rgb * _Glow * 0.5 * Pulse(input.positionWS);
                color = MixFog(color, input.fogFactor);
                return half4(color, _Opacity * 0.6);
            }
            ENDHLSL
        }

        Pass
        {
            Name "CrystalFront"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragFront
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "CrystalCommon.hlsl"

            half4 FragFront(Varyings input) : SV_Target
            {
                half3 n = normalize(input.normalWS);
                half3 v = normalize(GetWorldSpaceViewDir(input.positionWS));
                half height = saturate(input.heightOS / max(_TipHeight, 0.01));
                half3 albedo = lerp(_DeepColor.rgb, _Color.rgb, height);

                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half ndl = saturate(dot(n, sun.direction)) * 0.6 + 0.4; // soft: light passes through a crystal
                half3 lit = albedo * (sun.color * ndl * lerp(0.6, 1, sun.shadowAttenuation) + SampleSH(n));

                // Small facet highlight (the only shine allowed: crystals).
                half3 h = normalize(sun.direction + v);
                lit += sun.color * pow(saturate(dot(n, h)), 48) * 0.35;

                half fresnel = pow(1 - saturate(dot(n, v)), _EdgePower);
                half pulse = Pulse(input.positionWS);
                half3 glow = _GlowColor.rgb * (_Glow * (0.4 + 0.6 * height) + _EdgeGlow * fresnel) * pulse;

                half3 color = lit + glow;
                color = MixFog(color, input.fogFactor);
                half alpha = saturate(_Opacity + fresnel * 0.25);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
