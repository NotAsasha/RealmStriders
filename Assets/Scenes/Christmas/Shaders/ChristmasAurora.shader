Shader "Christmas/Aurora Ribbon"
{
    Properties
    {
        [HDR] _BottomColor ("Lower Curtain (Emerald)", Color) = (0.16, 1.15, 0.78, 1)
        [HDR] _MidColor ("Mid Curtain (Arctic Cyan)", Color) = (0.14, 0.72, 1.05, 1)
        [HDR] _TopColor ("Upper Fringe (Polar Violet)", Color) = (0.42, 0.22, 0.95, 1)
        _Intensity ("Intensity", Range(0, 3)) = 0.95
        _Speed ("Drift Speed", Range(0, 2)) = 0.22
        _CurtainFreq ("Curtain Fold Frequency", Range(1, 20)) = 7.5
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+50" "RenderType"="Transparent" }

        Pass
        {
            Name "AuroraRibbon"
            Blend One One
            Cull Off
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BottomColor;
                half4 _MidColor;
                half4 _TopColor;
                float _Intensity;
                float _Speed;
                float _CurtainFreq;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 pos = input.positionOS;
                float t = _Time.y * _Speed;
                // Gentle waving displacement in sky space
                float wave = sin(input.uv.x * 9.42 + t * 1.4) * 5.0 + cos(input.uv.x * 16.0 - t * 0.9) * 2.5;
                pos.z += wave * (0.35 + 0.65 * input.uv.y);

                output.positionCS = TransformObjectToHClip(pos);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float u = input.uv.x;
                float v = input.uv.y;
                float t = _Time.y * _Speed;

                // Soft end taper and vertical curtain profile (ethereal lower rim fading gently upward)
                float endFade = smoothstep(0.0, 0.18, u) * smoothstep(1.0, 0.82, u);
                float botEdge = smoothstep(0.0, 0.28, v);
                float topFade = pow(saturate(1.0 - v), 1.85);

                // Shimmering vertical aurora rays
                float ray1 = 0.5 + 0.5 * sin(u * _CurtainFreq * 6.28318 + t * 1.3 + sin(u * 13.0 - t * 0.7) * 1.6);
                float ray2 = 0.5 + 0.5 * sin(u * _CurtainFreq * 11.5 - t * 1.9 + v * 2.2);
                float rays = pow(saturate(ray1 * 0.65 + ray2 * 0.35), 1.7);

                // Subtle flickering sheet bands
                float sheet = 0.35 + 0.65 * rays;
                float mask = endFade * botEdge * topFade * sheet;

                half3 col = lerp(_BottomColor.rgb, _MidColor.rgb, smoothstep(0.08, 0.52, v));
                col = lerp(col, _TopColor.rgb, smoothstep(0.48, 0.95, v));

                return half4(col * (mask * _Intensity), 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
