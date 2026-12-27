Shader "Skybox/Christmas Polar Twilight"
{
    Properties
    {
        _ZenithColor ("Zenith Color", Color) = (0.18, 0.20, 0.20, 1)
        _MidSkyColor ("Mid Sky Color", Color) = (0.29, 0.31, 0.30, 1)
        _HorizonColor ("Horizon Fog Match Color", Color) = (0.40, 0.42, 0.41, 1)
        _GroundColor ("Below Horizon Color", Color) = (0.24, 0.26, 0.25, 1)
        _HorizonExponent ("Horizon Spread", Range(0.5, 6.0)) = 2.0
        _MoonDir ("Overcast Sun/Moon Direction", Vector) = (-0.65, 0.42, 0.63, 0)
        _MoonGlowColor ("Cloud Glow Color", Color) = (0.16, 0.18, 0.17, 1)
        _DiscIntensity ("Sun/Moon Disc Intensity", Range(0, 2)) = 0.0
        _StarIntensity ("Star Intensity", Range(0, 2)) = 0.0
        _CloudDarkness ("Storm Cloud Contrast", Range(0, 1)) = 0.42
        _CloudSpeed ("Storm Cloud Drift Speed", Range(0, 0.2)) = 0.025
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "ChristmasSky"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _MidSkyColor;
                half4 _HorizonColor;
                half4 _GroundColor;
                float _HorizonExponent;
                float4 _MoonDir;
                half4 _MoonGlowColor;
                float _DiscIntensity;
                float _StarIntensity;
                float _CloudDarkness;
                float _CloudSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 viewDir : TEXCOORD0;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.viewDir = input.positionOS.xyz;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.viewDir);
                float y = dir.y;

                // Oppressive overcast gradient
                float upT = saturate(y);
                half3 sky = lerp(_HorizonColor.rgb, _MidSkyColor.rgb, smoothstep(0.0, 0.30, upT));
                sky = lerp(sky, _ZenithColor.rgb, pow(upT, 1.0 / max(_HorizonExponent * 0.5, 0.25)));

                // Heavy rolling gothic storm cloud ceiling
                if (y > 0.01 && _CloudDarkness > 0.001)
                {
                    float2 cloudUV = dir.xz / (y + 0.22);
                    float2 drift = float2(_Time.y * _CloudSpeed, _Time.y * _CloudSpeed * 0.55);
                    float c1 = Noise2D(cloudUV * 1.15 + drift);
                    float c2 = Noise2D(cloudUV * 2.65 - drift * 1.6 + c1 * 0.7);
                    float c3 = Noise2D(cloudUV * 5.8 + drift * 2.4);
                    float clouds = c1 * 0.52 + c2 * 0.33 + c3 * 0.15;
                    float cloudMask = smoothstep(0.03, 0.28, y);
                    float darken = lerp(1.0 + _CloudDarkness * 0.22, 1.0 - _CloudDarkness * 0.65, smoothstep(0.28, 0.78, clouds));
                    sky *= lerp(1.0, darken, cloudMask);
                }

                // Below horizon blends into dark frozen mist
                float downT = smoothstep(0.0, -0.18, y);
                sky = lerp(sky, _GroundColor.rgb, downT);

                // Faint pale veiled sun/moon diffusion through thick overcast clouds
                float3 mDir = normalize(_MoonDir.xyz);
                float mDot = saturate(dot(dir, mDir));
                float moonDisc = smoothstep(0.9985, 0.9994, mDot);
                float moonHalo = pow(mDot, 12.0) * 0.20 + pow(mDot, 64.0) * 0.22;
                sky += _MoonGlowColor.rgb * (moonHalo + moonDisc * 1.6 * _DiscIntensity) * smoothstep(-0.02, 0.10, y);

                // Optional stars (0 during overcast day)
                float starMask = smoothstep(0.12, 0.45, y);
                if (starMask > 0.001 && _StarIntensity > 0.001)
                {
                    float3 p = dir * 240.0;
                    float3 cell = floor(p);
                    float3 local = frac(p) - 0.5;
                    float rnd = Hash31(cell);
                    if (rnd > 0.9945)
                    {
                        float3 jitter = float3(
                            frac(rnd * 17.3) - 0.5,
                            frac(rnd * 43.7) - 0.5,
                            frac(rnd * 91.1) - 0.5) * 0.45;
                        float dist = length(local - jitter);
                        float dotShape = smoothstep(0.24, 0.04, dist);
                        float twinkle = 0.65 + 0.35 * sin(_Time.y * (1.2 + rnd * 3.5) + rnd * 120.0);
                        float bright = smoothstep(0.9945, 0.9996, rnd) * dotShape * twinkle * starMask * _StarIntensity;
                        half3 starCol = lerp(half3(0.76, 0.89, 1.0), half3(1.0, 0.92, 0.78), frac(rnd * 73.0));
                        sky += starCol * bright * 1.4;
                    }
                }

                return half4(sky, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
