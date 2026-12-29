Shader "Game/Studio/HazardDropTape"
{
    Properties
    {
        _YellowColor ("Caution Yellow", Color) = (0.74, 0.54, 0.08, 1.0)
        _BlackColor ("Caution Dark", Color) = (0.045, 0.045, 0.05, 1.0)
        _StripeDensity ("Stripe Frequency", Range(4.0, 40.0)) = 16.0
        _WearAmount ("Scuff & Concrete Wear", Range(0.0, 1.0)) = 0.42
        _Opacity ("Tape Opacity", Range(0.1, 1.0)) = 0.86
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-10"
            "RenderType" = "Transparent"
        }

        Pass
        {
            Name "HazardDropTape"
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Back
            ZWrite Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _YellowColor;
                half4 _BlackColor;
                half _StripeDensity;
                half _WearAmount;
                half _Opacity;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
            };

            float Hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash12(i);
                float b = Hash12(i + float2(1.0, 0.0));
                float c = Hash12(i + float2(0.0, 1.0));
                float d = Hash12(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // Diagonal industrial caution chevrons with clean thin dark outer trim lines
                float borderMask = step(0.08, input.uv.y) * step(input.uv.y, 0.92);
                float diag = frac(input.uv.x * _StripeDensity + input.uv.y * 1.15);
                float stripe = smoothstep(0.47, 0.53, diag);
                half3 baseRgb = lerp(_BlackColor.rgb, _YellowColor.rgb, stripe * borderMask);

                // World-space concrete scuffs & worn tape edges
                float n1 = ValueNoise(input.positionWS.xz * 3.8);
                float n2 = ValueNoise(input.positionWS.xz * 14.5 + 7.3);
                float wear = n1 * 0.65 + n2 * 0.35;
                float scuffAlpha = smoothstep(_WearAmount * 0.55, _WearAmount * 0.55 + 0.32, wear);

                float edgeFade = smoothstep(0.0, 0.04, input.uv.y) * smoothstep(1.0, 0.96, input.uv.y)
                               * smoothstep(0.0, 0.02, input.uv.x) * smoothstep(1.0, 0.98, input.uv.x);

                // Sample scene ambient/probe lighting so tape sits naturally inside dark corridors!
                half3 ambient = SampleSH(float3(0.0, 1.0, 0.0));
                // Include realtime nearby lights (e.g. player flashlight/lantern, ON AIR red alarm lights!)
                half3 lightSum = ambient + half3(0.06, 0.06, 0.07);
                uint lightCount = GetAdditionalLightsCount();
                for (uint li = 0u; li < lightCount; li++)
                {
                    Light addLight = GetAdditionalLight(li, input.positionWS);
                    float ndotl = saturate(dot(float3(0.0, 1.0, 0.0), addLight.direction));
                    lightSum += addLight.color * (addLight.distanceAttenuation * ndotl * 0.65);
                }

                half3 litRgb = baseRgb * lightSum;
                float alpha = _Opacity * scuffAlpha * edgeFade;
                return half4(litRgb, alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
