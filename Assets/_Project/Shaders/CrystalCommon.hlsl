// Shared vertex code of OverSmithed/Crystal (include after Core.hlsl, Lighting.hlsl and the material CBUFFER).
#ifndef OVERSMITHED_CRYSTAL_COMMON
#define OVERSMITHED_CRYSTAL_COMMON

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    half3 normalWS : TEXCOORD1;
    float heightOS : TEXCOORD2;
    half fogFactor : TEXCOORD3;
};

Varyings Vert(Attributes input)
{
    Varyings output;
    VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
    output.positionCS = p.positionCS;
    output.positionWS = p.positionWS;
    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
    output.heightOS = input.positionOS.y;
    output.fogFactor = ComputeFogFactor(p.positionCS.z);
    return output;
}

// Slow breathing of the glow; each crystal (world position) has its own phase.
half Pulse(float3 positionWS)
{
    float phase = dot(floor(positionWS * 0.5), float3(1.7, 3.1, 2.3));
    return 1 + sin(_Time.y * _PulseSpeed + phase) * _PulseAmount;
}

#endif
