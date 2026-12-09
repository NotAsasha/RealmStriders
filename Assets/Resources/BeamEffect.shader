Shader "ProjectPortal/Beam Effect"
{
    Properties
    {
        [HDR] _MainColor("Main Color", Color) = (0.15, 0.85, 1.0, 1.0)
        [HDR] _CoreColor("Core Color", Color) = (0.85, 0.98, 1.0, 1.0)
        _ScrollSpeed("Scroll Speed", Float) = 4.0
        _NoiseScale("Noise Scale", Float) = 8.0
        _CoreWidth("Core Width", Range(0.05, 0.6)) = 0.22
        _PulseIntensity("Pulse Intensity", Range(0.0, 2.0)) = 0.6
        _Stability("Stability", Range(0.0, 1.0)) = 1.0
        _Alpha("Alpha", Range(0.0, 1.0)) = 1.0
        _ElectricMode("Electric Mode", Range(0.0, 1.0)) = 0.0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Off

        Pass
        {
            Name "BeamEffect"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _MainColor;
                half4 _CoreColor;
                float _ScrollSpeed;
                float _NoiseScale;
                half _CoreWidth;
                half _PulseIntensity;
                half _Stability;
                half _Alpha;
                half _ElectricMode;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float t = _Time.y;
                float u = input.uv.x;
                float vCentered = abs(input.uv.y * 2.0 - 1.0);

                // Soft taper at both beam endpoints so ribbons blend into nozzle and target.
                half endFade = saturate(smoothstep(0.0, 0.06, u) * smoothstep(1.0, 0.92, u));

                // Flowing energy streaks along beam length.
                float n1 = ValueNoise(float2(u * _NoiseScale - t * _ScrollSpeed, input.uv.y * 3.0));
                float n2 = ValueNoise(float2(u * _NoiseScale * 2.1 - t * _ScrollSpeed * 1.65, input.uv.y * 5.0 + 3.7));
                float flow = lerp(n1, n2, 0.45);

                // Instability creates erratic flicker when capturing a strong, unweakened monster.
                float instability = 1.0 - _Stability;
                float flicker = 1.0 - instability * 0.48 * step(0.55, Hash21(float2(floor(t * 24.0), floor(u * 10.0))));

                // Energy pulse bands travelling along the beam.
                float pulseWave = pow(saturate(0.5 + 0.5 * sin(u * 18.0 - t * _ScrollSpeed * 3.2)), 3.0);
                float pulseBoost = 1.0 + pulseWave * _PulseIntensity;

                // Electric mode sharpens the core and adds rapid high-frequency crackle.
                float electricCrackle = lerp(1.0, 0.72 + 0.55 * Hash21(float2(floor(t * 42.0), floor(u * 26.0))), _ElectricMode);
                float coreRadius = lerp(_CoreWidth, _CoreWidth * 0.65, _ElectricMode);

                half edgeMask = saturate(1.0h - vCentered);
                half glow = pow(edgeMask, lerp(1.65h, 2.2h, _ElectricMode)) * (0.65h + 0.55h * (half)flow);
                half core = smoothstep(coreRadius + 0.16h, coreRadius * 0.25h, vCentered);

                half3 mainCol = _MainColor.rgb * input.color.rgb;
                half3 coreCol = _CoreColor.rgb * lerp(half3(1.0h, 1.0h, 1.0h), input.color.rgb, 0.35h);

                half3 finalRgb = (mainCol * glow * (half)pulseBoost + coreCol * core * 1.45h) * (half)(flicker * electricCrackle);
                half finalAlpha = saturate((glow + core) * endFade * _Alpha * input.color.a * (half)flicker);

                return half4(finalRgb, finalAlpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
