Shader "Game/Studio/TallyGlowHalo"
{
    Properties
    {
        [HDR] _BaseColor ("Halo Color", Color) = (2.6, 0.14, 0.08, 1.0)
        _FalloffPower ("Radial Falloff Power", Range(1.5, 10.0)) = 4.6
        _CoreBoost ("Center Core Boost", Range(0.0, 3.0)) = 0.85
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+2"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "TallyGlowHalo"
            Blend One One
            Cull Back
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _FalloffPower;
                half _CoreBoost;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 viewDir = normalize(_WorldSpaceCameraPos - input.positionWS);
                float ndotv = saturate(dot(normalize(input.normalWS), viewDir));
                float smoothEdge = smoothstep(0.02, 1.0, ndotv);
                float halo = pow(smoothEdge, _FalloffPower);
                float core = pow(smoothEdge, _FalloffPower * 2.6) * _CoreBoost;
                float alpha = (halo + core) * _BaseColor.a;
                return half4(_BaseColor.rgb * alpha, saturate(alpha));
            }
            ENDHLSL
        }
    }

    Fallback Off
}
