Shader "ProjectPortal/Capture Particles"
{
    Properties
    {
        [HDR] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        [PerRendererData] _CaptureRing("Mode (0=FineSpark/Mist, 1=AnamorphicGlint, 2=CRTLine)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "CaptureParticles"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _CaptureRing;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color * _BaseColor;
                output.uv = input.uv * 2.0 - 1.0;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.uv;
                float mode = _CaptureRing;

                // Mode 2: Anamorphic CRT Shutdown Horizontal Phosphor Line + lingering central cathode dot.
                if (mode > 1.5)
                {
                    float ax = abs(p.x);
                    float ay = abs(p.y);
                    float xEnv = saturate(1.0 - ax);
                    xEnv = xEnv * xEnv;
                    float beamThickness = lerp(0.035, 0.14, xEnv);
                    float hBeam = exp(-ay / max(beamThickness, 0.001)) * xEnv;

                    float dotDist = length(p * float2(1.0, 2.0));
                    float centerDot = exp(-dotDist * 5.4);

                    float intensity = saturate(hBeam * 1.05 + centerDot * 1.35);
                    clip(intensity - 0.025);
                    half3 hotWhite = half3(1.35h, 1.28h, 1.14h);
                    half3 col = lerp(input.color.rgb * 1.65h, hotWhite, saturate((half)(centerDot * 0.85 + hBeam * 0.45)));
                    return half4(col, saturate((half)intensity) * input.color.a);
                }

                // Mode 1: Restrained razor-thin horizontal cathode glint flash (smooth analog lens flare, zero 8-bit blocks).
                if (mode > 0.5)
                {
                    float ax = abs(p.x);
                    float ay = abs(p.y);
                    float xFade = pow(saturate(1.0 - ax), 1.8);
                    float yFade = exp(-ay * 22.0);
                    float core = exp(-length(p * float2(2.2, 3.2)) * 3.8);
                    float glow = saturate(xFade * yFade * 1.15 + core * 0.85);
                    clip(glow - 0.02);
                    half3 col = lerp(input.color.rgb * 1.5h, half3(1.25h, 1.2h, 1.1h), (half)core);
                    return half4(col, (half)glow * input.color.a);
                }

                // Mode 0: Soft organic falloff for tiny hot electrical sparks and cold containment vapor.
                float r2 = dot(p, p);
                if (r2 >= 1.0) discard;
                float falloff = 1.0 - r2;
                float soft = falloff * falloff;
                half3 col = input.color.rgb * (1.0h + (half)soft * 0.55h);
                return half4(col, input.color.a * (half)soft);
            }
            ENDHLSL
        }
    }
}
