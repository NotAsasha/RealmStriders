Shader "Skybox/Field Late Dusk"
{
    Properties
    {
        _ZenithColor ("Zenith Color", Color) = (0.07, 0.08, 0.13, 1)
        _MidSkyColor ("Mid Sky Color", Color) = (0.28, 0.19, 0.15, 1)
        _HorizonColor ("Horizon Ambient Color", Color) = (0.58, 0.34, 0.19, 1)
        _SunsetGlowColor ("Sunset Horizon Glow", Color) = (1.00, 0.62, 0.28, 1)
        _GroundColor ("Below Horizon Color", Color) = (0.05, 0.04, 0.04, 1)
        _SunDir ("Sunset Direction", Vector) = (-0.72, 0.06, 0.69, 0)
        _HorizonExponent ("Horizon Spread", Range(0.5, 6.0)) = 2.4
        _SunsetSpread ("Sunset Glow Width", Range(0.5, 6.0)) = 1.6
        _SunsetIntensity ("Sunset Glow Intensity", Range(0, 2.5)) = 1.15
        _CloudColor ("Cloud Silhouette Color", Color) = (0.11, 0.08, 0.08, 1)
        _CloudRimColor ("Cloud Lit Rim Color", Color) = (0.95, 0.56, 0.25, 1)
        _CloudCoverage ("Cloud Coverage", Range(0, 1)) = 0.54
        _CloudOpacity ("Cloud Contrast", Range(0, 1)) = 0.88
        _CloudSpeed ("Cloud Drift Speed", Range(0, 0.08)) = 0.008
        _StarIntensity ("Faint Dusk Stars", Range(0, 2)) = 0.35
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "FieldLateDuskSky"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _MidSkyColor;
                half4 _HorizonColor;
                half4 _SunsetGlowColor;
                half4 _GroundColor;
                float4 _SunDir;
                float _HorizonExponent;
                float _SunsetSpread;
                float _SunsetIntensity;
                half4 _CloudColor;
                half4 _CloudRimColor;
                float _CloudCoverage;
                float _CloudOpacity;
                float _CloudSpeed;
                float _StarIntensity;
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
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.23);
                return frac(p.x * p.y);
            }

            float Noise2D(float2 p)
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

            float FbmClouds(float2 p)
            {
                float v = 0.0;
                float a = 0.52;
                float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
                for (int i = 0; i < 4; i++)
                {
                    v += a * Noise2D(p);
                    p = mul(rot, p) * 2.08 + float2(11.3, 5.7);
                    a *= 0.48;
                }
                return v;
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
                float3 sunDir = normalize(_SunDir.xyz);
                float y = dir.y;
                float upT = saturate(y);

                // Warm twilight sky gradient from glowing horizon to dusky twilight zenith
                half3 sky = lerp(_HorizonColor.rgb, _MidSkyColor.rgb, smoothstep(0.0, 0.28, upT));
                sky = lerp(sky, _ZenithColor.rgb, pow(smoothstep(0.06, 0.92, upT), 1.0 / max(_HorizonExponent * 0.45, 0.25)));

                // Concentrated warm golden-apricot afterglow low on the sunset horizon
                float sunDot = saturate(dot(normalize(float3(dir.x, 0.0, dir.z)), normalize(float3(sunDir.x, 0.0, sunDir.z))) * 0.5 + 0.5);
                float horizonBand = exp(-max(y, 0.0) * 5.2);
                float wideGlow = pow(sunDot, _SunsetSpread) * horizonBand * _SunsetIntensity;
                float coreGlow = pow(saturate(dot(dir, sunDir)), 6.0) * exp(-max(y, 0.0) * 3.0) * (_SunsetIntensity * 0.55);
                sky += _SunsetGlowColor.rgb * (wideGlow + coreGlow);

                // Faint emerging dusk stars high near the zenith
                if (y > 0.18 && _StarIntensity > 0.001)
                {
                    float3 starCell = floor(dir * 260.0);
                    float rnd = Hash31(starCell);
                    float starMask = step(0.9965, rnd) * smoothstep(0.18, 0.58, y);
                    float twinkle = 0.75 + 0.25 * sin(_Time.y * 1.4 + rnd * 60.0);
                    sky += half3(0.95, 0.90, 0.85) * (starMask * twinkle * _StarIntensity);
                }

                // Dramatic dark silhouetted dusk clouds with crisp sculpted edges & warm sunset-lit undersides
                if (y > 0.004 && _CloudOpacity > 0.001)
                {
                    float2 cloudUV = dir.xz / (y + 0.16);
                    float2 drift = float2(_Time.y * _CloudSpeed, _Time.y * _CloudSpeed * 0.42);
                    float warp = Noise2D(cloudUV * 0.48 + drift * 0.5);
                    float n = FbmClouds(cloudUV * 0.62 + drift + warp * 0.42);

                    float threshold = lerp(0.70, 0.36, _CloudCoverage);
                    float cloudDensity = smoothstep(threshold, threshold + 0.14, n);
                    float horizonFade = smoothstep(0.01, 0.10, y);
                    cloudDensity *= horizonFade;

                    // Warm glowing rim along cloud edges facing the sunset afterglow
                    float rimBand = smoothstep(threshold - 0.02, threshold + 0.06, n) * (1.0 - smoothstep(threshold + 0.06, threshold + 0.16, n));
                    float rimStrength = rimBand * pow(sunDot, 1.2) * (0.40 + 0.60 * exp(-y * 3.0));

                    half3 cloudCol = _CloudColor.rgb + _CloudRimColor.rgb * (rimStrength * 0.95);
                    cloudCol = lerp(cloudCol, _HorizonColor.rgb * 0.45, exp(-y * 16.0) * 0.35);
                    sky = lerp(sky, cloudCol, cloudDensity * _CloudOpacity);
                }

                // Below horizon softly settles into dark ground haze
                float downT = smoothstep(0.01, -0.14, y);
                sky = lerp(sky, _GroundColor.rgb, downT);

                return half4(sky, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
