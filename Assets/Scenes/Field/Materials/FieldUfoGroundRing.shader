Shader "Game/Field/UfoGroundRing"
{
    Properties
    {
        [HDR] _BaseColor ("Ring Color", Color) = (0.20, 1.8, 1.45, 0.75)
        _RingRadius ("Outer Ring Radius", Range(0.2, 0.49)) = 0.44
        _RingThickness ("Outer Ring Thickness", Range(0.005, 0.12)) = 0.032
        _TickCount ("Perimeter Segment Count", Range(4.0, 32.0)) = 12.0
        _InnerFill ("Inner Search Pool Fill", Range(0.0, 0.6)) = 0.18
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+5"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "FieldUfoGroundRing"
            Blend One One
            Cull Off
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _RingRadius;
                half _RingThickness;
                half _TickCount;
                half _InnerFill;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.uv - 0.5;
                float r = length(p);
                if (r > 0.5) discard;

                float angle = atan2(p.y, p.x);
                float seg = step(0.28, frac(angle * (_TickCount / 6.2831853)));

                // Sharp segmented outer kill-perimeter ring + crisp inner ring
                float outerBand = smoothstep(_RingThickness, _RingThickness * 0.25, abs(r - _RingRadius));
                float innerBand = smoothstep(_RingThickness * 0.6, _RingThickness * 0.15, abs(r - (_RingRadius * 0.62))) * 0.45;
                float outerRing = outerBand * (0.35 + 0.65 * seg);

                // Soft glowing searchlight pool inside the footprint
                float pool = (1.0 - smoothstep(0.0, _RingRadius, r)) * _InnerFill;

                // Clean circular edge dissolve
                float edgeMask = 1.0 - smoothstep(_RingRadius + _RingThickness, 0.5, r);

                float alpha = saturate((outerRing + innerBand + pool) * edgeMask * _BaseColor.a);
                return half4(_BaseColor.rgb * alpha, alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
